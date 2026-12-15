using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Text;
using Microsoft.ML.OnnxRuntime;

namespace InkboardPdfStudio.Services.Ocr;

/// <summary>One lazy, CPU-only detector/recognizer shared by all tabs. No downloader or service fallback.</summary>
internal sealed partial class NeuralOcrEngine
{
    private const int MaxDetSide = 1728;
    private readonly InferenceSession _detection;
    private readonly InferenceSession _recognition;
    private readonly string[] _keys;
    private static readonly SemaphoreSlim Worker = new(1, 1);
    private static readonly Lazy<NeuralOcrEngine> Shared = new(() => new NeuralOcrEngine());

    private NeuralOcrEngine()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Models", "Ocr");
        OrtEnv.Instance().DisableTelemetryEvents();
        _keys = ["", .. File.ReadAllLines(Path.Combine(folder, "characters.keys")), " "];
        if (_keys.Length != 18710)
            throw new InvalidDataException("离线识别字典不完整，请重新安装 Inkboard。");
        using var settings = new SessionOptions
        {
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            InterOpNumThreads = 1,
            EnableMemoryPattern = false,
            EnableCpuMemArena = false,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        settings.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        _detection = new InferenceSession(Path.Combine(folder, "detect.onnx"), settings);
        try { _recognition = new InferenceSession(Path.Combine(folder, "recognize.onnx"), settings); }
        catch { _detection.Dispose(); throw; }
    }

    public static async Task<OcrPageResult> ReadAsync(BitmapSource bitmap, OcrRequest request,
        IProgress<OcrProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!bitmap.IsFrozen)
        {
            bitmap = bitmap.CloneCurrentValue();
            bitmap.Freeze();
        }

        await Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                progress?.Report(new(0, 0, Shared.IsValueCreated ? "分析图片" : "加载本地识别模型"));
                var engine = Shared.Value;
                token.ThrowIfCancellationRequested();
                var pixels = new PixelSource(bitmap);
                using var run = new RunOptions();
                using var cancel = token.Register(() => run.Terminate = true);
                try { return engine.Read(pixels, request, run, progress, token); }
                catch (OnnxRuntimeException) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }, token).ConfigureAwait(false);
        }
        finally { Worker.Release(); }
    }

    private OcrPageResult Read(PixelSource image, OcrRequest request, RunOptions run,
        IProgress<OcrProgress>? progress, CancellationToken token)
    {
        var full = new Rect(0, 0, image.Width, image.Height);
        var regions = request.Regions ?? [full];
        var candidates = new List<TextQuad>();
        var tiles = regions.Select(r => Rect.Intersect(full, r))
            .Where(r => r.Width > 5 && r.Height > 5).SelectMany(Tiles).ToArray();
        for (var i = 0; i < tiles.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(i, tiles.Length, "定位文字"));
            var region = tiles[i];
            foreach (var box in Detect(image, region, run, token))
            {
                // Tiles overlap to keep words near the edges intact. Keep the less cropped prediction.
                var index = candidates.FindIndex(other => IsSameBox(other, box));
                if (index == -1) candidates.Add(box);
                else if (candidates[index].Width < box.Width) candidates[index] = box;
            }
        }

        var lines = new List<TextLine>();
        for (var i = 0; i < candidates.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(i, candidates.Count, "识别文字"));
            var box = candidates[i];
            if (request.Orientation == 180 || request.Orientation == 270)
                box = Reverse(box);
            var line = Recognize(image, box, run);
            // A 90° image already has a vertical major axis. Only the reading
            // direction is ambiguous. Rotating the crop does not alter the page.
            if (request.Orientation < 0 && (line is null || line.Confidence < .87 ||
                Math.Abs(box.Direction.Y) > Math.Abs(box.Direction.X)))
            {
                token.ThrowIfCancellationRequested();
                var reverse = Recognize(image, Reverse(box), run);
                if (reverse is not null && (line is null || Score(reverse) > Score(line) + .025))
                    line = reverse;
            }
            if (line is not null && line.Confidence >= .48 && line.Atoms.Any(a => !a.IsSpace))
                lines.Add(line);
        }
        progress?.Report(new(candidates.Count, candidates.Count, "整理文字"));
        return new(PageTextIndex.Ordered(lines), candidates.Count);
    }

    private static double Score(TextLine line) => line.Confidence * Math.Min(1, .60 + line.Atoms.Count * .1);
    private static TextQuad Reverse(TextQuad q) => new(q.BottomRight, q.BottomLeft, q.TopRight, q.TopLeft);

    private static IEnumerable<Rect> Tiles(Rect region)
    {
        // Tall scans remain full-width. Avoid downsampling tiny text on posters.
        const double maxWidth = 4200, maxHeight = 3400, overlap = 192;
        for (var top = region.Top; top < region.Bottom; top += maxHeight - overlap)
        {
            for (var left = region.Left; left < region.Right; left += maxWidth - overlap)
            {
                yield return new Rect(left, top, Math.Min(maxWidth, region.Right - left), Math.Min(maxHeight, region.Bottom - top));
                if (left + maxWidth >= region.Right) break;
            }
            if (top + maxHeight >= region.Bottom) break;
        }
    }

    private static bool IsSameBox(TextQuad a, TextQuad b)
    {
        var x = a.Bounds;
        var y = b.Bounds;
        var intersection = Rect.Intersect(x, y);
        return !intersection.IsEmpty && intersection.Width * intersection.Height >
            .70 * Math.Min(x.Width * x.Height, y.Width * y.Height);
    }

    private static IDisposableReadOnlyCollection<OrtValue> Infer(InferenceSession session, RunOptions run,
        float[] input, int height, int width)
    {
        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1L, 3L, height, width]);
        return session.Run(run, session.InputNames, new[] { tensor }, session.OutputNames);
    }

    private sealed class PixelSource
    {
        private readonly byte[] _pixels;
        public int Width { get; }
        public int Height { get; }

        public PixelSource(BitmapSource source)
        {
            Width = source.PixelWidth;
            Height = source.PixelHeight;
            if ((long)Width * Height > 40_000_000)
                throw new InvalidDataException("图片过大，请框选需要识别的区域。");
            var bgra = source.Format == PixelFormats.Bgra32
                ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            _pixels = GC.AllocateUninitializedArray<byte>(checked(Width * Height * 4));
            bgra.CopyPixels(_pixels, Width * 4, 0);
            for (var i = 0; i < _pixels.Length; i += 4)
            {
                var a = _pixels[i + 3];
                if (a == 255) continue;
                for (var c = 0; c < 3; c++) _pixels[i + c] = (byte)(255 - (255 - _pixels[i + c]) * a / 255);
            }
        }

        public void Sample(double x, double y, out float b, out float g, out float r)
        {
            x = Math.Clamp(x - .5, 0, Width - 1);
            y = Math.Clamp(y - .5, 0, Height - 1);
            var x0 = (int)x;
            var y0 = (int)y;
            var p00 = (y0 * Width + x0) * 4;
            var p10 = p00 + (x0 + 1 < Width ? 4 : 0);
            var next = y0 + 1 < Height ? Width * 4 : 0;
            var dx = (float)(x - x0);
            var dy = (float)(y - y0);
            var a = (1 - dx) * (1 - dy);
            var c = dx * (1 - dy);
            var d = (1 - dx) * dy;
            var e = dx * dy;
            b = _pixels[p00] * a + _pixels[p10] * c + _pixels[p00 + next] * d + _pixels[p10 + next] * e;
            g = _pixels[p00 + 1] * a + _pixels[p10 + 1] * c + _pixels[p00 + next + 1] * d + _pixels[p10 + next + 1] * e;
            r = _pixels[p00 + 2] * a + _pixels[p10 + 2] * c + _pixels[p00 + next + 2] * d + _pixels[p10 + next + 2] * e;
        }
    }
}
