using System.Diagnostics;
using System.IO;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    internal static System.Windows.Media.Imaging.BitmapSource SpeedCard() =>
        MakeImage("ALPHA 111","BRAVO 222","CHARLIE 333","DELTA 444","ECHO 555","FOXTROT 666",
            "GOLF 777","HOTEL 888","INDIA 999","JULIET 100");
}

internal static class StudioSpeedTests
{
    private sealed class StopEarly(CancellationTokenSource request) : IProgress<OcrProgress>
    {
        internal bool Interrupted;
        public void Report(OcrProgress progress)
        {
            if(progress.Stage=="识别文字" && progress.Total>5 && progress.Completed==2)
            {Interrupted=true;request.Cancel();}
        }
    }

    internal static void Run()
    {
        var values=new float[18710];
        var random=new Random(204);
        foreach(var n in new[]{1,8,9,32,33,64,147,488,16000,18710})
        {
            for(int i=0;i<n;i++)values[i]=random.NextSingle()*.09f;
            values[n-1]=.36f;
            if(n>3)values[2]=values[n-1];
            TestAssert.Equal(n>3?2:n-1,NeuralOcrEngine.Winner(values.AsSpan(0,n)));
        }
        var page=StudioTextTests.SpeedCard();
        using var cancel=new CancellationTokenSource();
        var progress=new StopEarly(cancel);
        var canceled=false;
        try { _=NeuralOcrEngine.ReadAsync(page,new(),progress,cancel.Token).GetAwaiter().GetResult(); }
        catch(OperationCanceledException){ canceled=true; }
        TestAssert.True(progress.Interrupted && canceled,"Canceled recognition returned partial text");
        OcrPageResult Read()=>NeuralOcrEngine.ReadAsync(page,new(),null,default).GetAwaiter().GetResult();
        var a=Read();var b=Read();
        TestAssert.True(a.Lines.Count>=8 && a.Lines.SelectMany(l=>l.Atoms).SequenceEqual(b.Lines.SelectMany(l=>l.Atoms)),
            "Parallel recognition or cancellation changed output order");
        Console.WriteLine($"ROWS readers={NeuralOcrEngine.ReaderCount} candidates={a.DetectionCount} re-run after cancellation, same words, confidence, geometry and order OK");
        var dir=Directory.CreateTempSubdirectory("inkboard-speed-");
        try
        {
            var path=Path.Combine(dir.FullName,"document.pdf");StudioObjectTests.Make(path);
            var source=File.ReadAllBytes(path);
            var vm=new EditorViewModel();vm.OpenDocument(path);vm.EnterPdfEditing();
            void Wait(){vm.ContentPreview.GetAwaiter().GetResult();vm.ActiveEditLoad.GetAwaiter().GetResult();}
            Wait();vm.BeginAddText("Undo content");vm.PlaceText(new(140,180));
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult());Wait();
            var first=vm.Studio.Boxes.Single();
            TestAssert.True(vm.Undo());Wait();
            TestAssert.True(vm.Redo());Wait();
            TestAssert.Equal(first,vm.Studio.Boxes.Single());
            TestAssert.True(File.ReadAllBytes(path).SequenceEqual(source));
            TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b=>b.TextBox?.Text==first.Text)));
            vm.UpdateDraft("Save in place",first.Style);
            var timer=Stopwatch.StartNew();
            var proof=vm.CompareEditAsync(default).GetAwaiter().GetResult();
            long cold=timer.ElapsedMilliseconds;
            var count=vm.ChecksStarted;
            timer.Restart();
            var again=vm.CompareEditAsync(default).GetAwaiter().GetResult();
            long hot=timer.ElapsedMilliseconds;
            TestAssert.True(count==vm.ChecksStarted && ReferenceEquals(proof.After,again.After));
            TestAssert.True(vm.SaveDocumentAsync().GetAwaiter().GetResult() && count==vm.ChecksStarted &&
                !vm.HasUnsavedChanges && !proof.Apply(),"Save must commit exactly the checked draft");
            vm.FinishEditing();vm.OpenDocument(path);
            TestAssert.Equal("Save in place",vm.Studio.Boxes.Single().Text);
            Console.WriteLine($"SPEED reuse={vm.ContentReuseCount} compare={cold}ms repeat={hot}ms stale-apply rejection and direct asynchronous save OK");
        }
        finally{dir.Delete(true);}
    }
}
