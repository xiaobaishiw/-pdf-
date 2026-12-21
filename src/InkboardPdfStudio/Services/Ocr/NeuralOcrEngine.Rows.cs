using Microsoft.ML.OnnxRuntime;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    // Keep the same fixed input width and CTC decoder. Quantized models can
    // change their scale if unrelated crops are padded together in one tensor.
    // Independent short-row inferences share one session and keep output order.
    private readonly Lazy<InferenceSession> _shortRows;
    internal static int ReaderCount
    {
        get
        {
            var memory=GC.GetGCMemoryInfo();
            // The short session reuses fixed 320-column tensors. Reserve
            // substantial headroom for PDF rendering and the operator's UI.
            var free=memory.TotalAvailableMemoryBytes-memory.MemoryLoadBytes;
            if(memory.MemoryLoadBytes>0 && free<560L*1024*1024)return 1;
            int maximum=memory.TotalAvailableMemoryBytes switch
            {
                >0 and < 3L*1024*1024*1024=>1,
                >0 and < 6L*1024*1024*1024=>3,
                _=>6
            };
            if(memory.MemoryLoadBytes>0 && free<1024L*1024*1024)maximum=Math.Min(2,maximum);
            return Math.Clamp(Environment.ProcessorCount/2,1,maximum);
        }
    }

    private static InferenceSession ShortSession(string model)
    {
        using var settings=new SessionOptions
        {
            IntraOpNumThreads=1, InterOpNumThreads=1,
            EnableMemoryPattern=true, EnableCpuMemArena=true,
            GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        settings.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
        return new InferenceSession(model,settings);
    }

    private IReadOnlyList<TextLine> ReadCandidates(PixelSource image,IReadOnlyList<TextQuad> candidates,
        OcrRequest request,RunOptions run,IProgress<OcrProgress>? progress,CancellationToken token)
    {
        int total=candidates.Count;
        var output=new TextLine?[total];
        var completed=0;
        var notify=new object();
        void ReadOne(int i,RunOptions options,InferenceSession? fast)
        {
            token.ThrowIfCancellationRequested();
            var box=candidates[i];
            if(request.Orientation==180 || request.Orientation==270)box=Reverse(box);
            List<TextQuad>? neighbours = null;
            var bounds = box.Bounds;
            for (int j = 0; j < total; j++)
            {
                if (j == i || !bounds.IntersectsWith(candidates[j].Bounds) || box.SharedFraction(candidates[j]) <= 0) continue;
                (neighbours ??= []).Add(candidates[j]);
            }
            var line = Recognize(image, box, options, fast, neighbours);
            if (request.Orientation < 0)
            {
                var evidence = DirectionEvidence(line);
                if (evidence.Confidence < .87 || Math.Abs(box.Direction.Y) > Math.Abs(box.Direction.X))
                {
                    token.ThrowIfCancellationRequested();
                    var reverse = Recognize(image, Reverse(box), options, fast, neighbours);
                    if (reverse != null && (line == null || DirectionEvidence(reverse).Score > evidence.Score + .025))
                        line = reverse;
                }
            }
            if(line!=null && line.Confidence>=.48 && line.Atoms.Any(a=>!a.IsSpace))output[i]=line;
            lock(notify)
            {
                ++completed;
                if(completed<total)progress?.Report(new(completed,total,"识别文字"));
            }
        }
        var count=ReaderCount;
        var fastRows=Enumerable.Range(0,total).Where(i=>RowWidth(candidates[i])<=320).ToArray();
        if(total>0)progress?.Report(new(0,total,"识别文字"));
        if(count<2 || fastRows.Length<5)
        {
            for(var i=0;i<total;i++)ReadOne(i,run,null);
        }
        else
        {
            var shortSession=_shortRows.Value;
            using var fail=CancellationTokenSource.CreateLinkedTokenSource(token);
            try
            {
                Parallel.ForEach(fastRows,new ParallelOptions { MaxDegreeOfParallelism=count,CancellationToken=token },i=>
                {
                    using var options=new RunOptions();
                    using var stop=fail.Token.Register(()=>options.Terminate=true);
                    try{ReadOne(i,options,shortSession);}
                    catch{fail.Cancel();throw;}
                });
            }
            catch(AggregateException) when(token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            // The regular session uses more cores for long text, and releases
            // the larger intermediate tensors immediately after the inference.
            for(int i=0;i<total;i++)
                if(RowWidth(candidates[i])>320)ReadOne(i,run,null);
        }
        token.ThrowIfCancellationRequested();
        return output.OfType<TextLine>().ToArray();
    }
}
