using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using Microsoft.ML.OnnxRuntime;
using PDFtoImage;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Ocr;

// Proofing uses a small PDF crop in page space. Never replace the whole page
// or write the recognizer's best guess without the reader's confirmation.
internal sealed record ProofRegion(Rect Bounds, BitmapSource Image)
{
    public Point ToPixel(Point point) => new((point.X - Bounds.Left) * Image.PixelWidth / Bounds.Width,
        (point.Y - Bounds.Top) * Image.PixelHeight / Bounds.Height);
    public Point ToPage(Point point) => new(point.X * Bounds.Width / Image.PixelWidth + Bounds.Left,
        point.Y * Bounds.Height / Image.PixelHeight + Bounds.Top);

    private static Rect Context(TextQuad frame, PageCoordinates space)
    {
        var pad = Math.Max(4, frame.Height * 1.12);
        // Leave enough context for a missed glyph at either end of a short
        // line. The actual OCR quad and the edit mask stay unchanged.
        var end = frame.Width < 8 * frame.Height ? Math.Max(pad, 1.95 * frame.Height) : pad;
        var upright = Math.Abs(frame.Direction.X) >= Math.Abs(frame.Direction.Y);
        return Rect.Intersect(Rect.Inflate(frame.Bounds, upright ? end : pad, upright ? pad : end),space.Bounds);
    }

    internal static ProofRegion FromPicture(OcrImage picture, TextQuad frame, PageCoordinates space)
    {
        var clip = Context(frame, space);
        if (clip.IsEmpty || clip.Width < .5 || clip.Height < .5) throw new InvalidDataException();
        double scale = Math.Min(9, 2304 / Math.Max(clip.Width,clip.Height));
        int width = Math.Max(1,(int)Math.Ceiling(scale*clip.Width));
        int height = Math.Max(1,(int)Math.Ceiling(scale*clip.Height));
        var drawing = new DrawingVisual();
        using (var canvas = drawing.RenderOpen())
        {
            canvas.DrawRectangle(Brushes.White,null,new Rect(0,0,width,height));
            var transform = Matrix.Identity;
            transform.RotateAt(picture.Angle, picture.Box.Left+picture.Box.Width/2, picture.Box.Top+picture.Box.Height/2);
            transform.Translate(-clip.Left,-clip.Top);
            transform.Scale(width/clip.Width,height/clip.Height);
            canvas.PushTransform(new MatrixTransform(transform));
            canvas.DrawImage(picture.Source,picture.Box);
            canvas.Pop();
        }
        var image = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(drawing);
        image.Freeze();
        return new(clip,image);
    }

    public static Task<ProofRegion> RenderAsync(PdfDocumentInfo input, int page, PageCoordinates space,
        TextQuad initial, CancellationToken token) => PdfRenderGate.RunAsync(async () =>
    {
        var clip = Context(initial, space);
        if (clip.IsEmpty || clip.Width < .5 || clip.Height < .5) throw new InvalidDataException();
        var scale = Math.Min(9 * space.UserUnit, 2304 / Math.Max(clip.Width, clip.Height));
        var pixels = new Size(Math.Ceiling(clip.Width * scale), Math.Ceiling(clip.Height * scale));
        var settings = new PDFtoImage.RenderOptions
        {
            Bounds = new System.Drawing.RectangleF((float)clip.Left, (float)clip.Top, (float)clip.Width, (float)clip.Height),
            DpiRelativeToBounds = true,
            Width = Math.Max(1, (int)pixels.Width),
            Height = Math.Max(1, (int)pixels.Height),
            WithAnnotations = false, WithAspectRatio = false,
            BackgroundColor = SKColors.White,
            AntiAliasing = PdfAntiAliasing.All
        };
        var data = input.EngineDocument?.Content ?? await File.ReadAllBytesAsync(input.FilePath, token).ConfigureAwait(false);
        await foreach (var bitmap in Conversion.ToImagesAsync(data, [page - 1], null, settings, token).ConfigureAwait(false))
        {
            using (bitmap)
            {
                var image = (BitmapSource)await PdfImageSourceConverter.ConvertToBitmapSourceAsync(bitmap, token).ConfigureAwait(false);
                return new ProofRegion(clip, image);
            }
        }
        throw new InvalidDataException("无法显示放大区域。");
    }, token);

    internal static TextQuad Frame(PageTextRange r) =>
        new(r.Atoms[0].Quad.TopLeft, r.Atoms[^1].Quad.TopRight, r.Atoms[0].Quad.BottomLeft, r.Atoms[^1].Quad.BottomRight);

    internal static TextQuad Adjust(TextQuad initial, Vector delta, double width, double height, double angle)
    {
        var transform = Matrix.Identity;
        transform.Rotate(angle);
        var u = transform.Transform(initial.Direction) * (.5 * width);
        var v = transform.Transform(initial.BottomLeft - initial.TopLeft) * (.5 * height);
        var center = initial.Center + delta;
        return new(center - u - v, center + u - v, center - u + v, center + u + v);
    }

    internal static bool Valid(TextQuad initial, TextQuad q, Rect page)
    {
        var h = initial.Height;
        bool turn = Math.Abs(Vector.Multiply(q.Direction, initial.Direction)) < .3 * q.Width * initial.Width;
        var along = turn ? h : initial.Width;
        var across = turn ? initial.Width : h;
        return double.IsFinite(q.Width + q.Height + q.Center.X + q.Center.Y) &&
            page.Contains(q.Bounds) && h > 0 && initial.Width > 0 &&
            (q.Center - initial.Center).Length <= h * .64 &&
            q.Width >= along * .62 && q.Width <= along * 1.42 &&
            q.Height >= across * .62 && q.Height <= across * 1.42 &&
            Math.Abs(Vector.Multiply(q.Direction, q.BottomLeft - q.TopLeft)) < q.Width * q.Height * .16 &&
            Vector.CrossProduct(q.Direction, q.BottomLeft - q.TopLeft) > .01;
    }
}

internal sealed record OcrSuggestion(string Value, double Score, TextQuad Frame);

internal sealed partial class NeuralOcrEngine
{
    internal static async Task<OcrSuggestion?> ReviewAsync(ProofRegion crop, TextQuad subject, bool locate, CancellationToken token)
    {
        await Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var engine = Shared.Value;
                token.ThrowIfCancellationRequested();
                var image = new PixelSource(crop.Image);
                using var run = new RunOptions();
                using var cancel = token.Register(() => run.Terminate = true);
                try
                {
                    var seed = subject.Map(crop.ToPixel);
                    // Read the chosen direction first. Padding probes keep tiny
                    // numbers away from adjacent rules and touching captions.
                    var boxes = new List<TextQuad> { seed };
                    if (locate)
                    {
                        var area = new Rect(0, 0, image.Width, image.Height);
                        foreach (var q in engine.Detect(image, area, run, token))
                        {
                            var candidate = Vector.Multiply(seed.Direction, q.Direction) < 0 ? Reverse(q) : q;
                            if (!ProofRegion.Valid(subject, candidate.Map(crop.ToPage), crop.Bounds) ||
                                Vector.Multiply(seed.Direction, candidate.Direction) < .91 * seed.Width * candidate.Width) continue;
                            boxes.Add(candidate);
                        }
                    }
                    if (seed.Width < seed.Height * 8)
                    {
                        boxes.Add(ProofRegion.Adjust(seed, default, 1.045, 1.14, 0));
                        boxes.Add(ProofRegion.Adjust(seed, default, .985, .91, 0));
                    }
                    if (locate && seed.Width < seed.Height * 6)
                    {
                        boxes.Add(Reverse(seed));
                        if (seed.Width <= seed.Height * 1.6 && seed.Height <= seed.Width * 1.6)
                        {
                            var quarter = new TextQuad(seed.BottomLeft, seed.TopLeft, seed.BottomRight, seed.TopRight);
                            boxes.Add(quarter);
                            boxes.Add(Reverse(quarter));
                        }
                    }
                    OcrSuggestion? best = null;
                    foreach (var box in boxes.Distinct().Take(8))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!new Rect(0, 0, image.Width, image.Height).Contains(box.Bounds)) continue;
                        var result = engine.Recognize(image, box, run);
                        if (result == null || !double.IsFinite(result.Confidence) || result.Text.Length > 4096 ||
                            string.IsNullOrWhiteSpace(result.Text)) continue;
                        var frame = box.Map(crop.ToPage);
                        if (best == null || result.Confidence > best.Score + .004)
                            best = new(result.Text, result.Confidence, frame);
                    }
                    token.ThrowIfCancellationRequested();
                    return best;
                }
                catch (OnnxRuntimeException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            }, token).ConfigureAwait(false);
        }
        finally { Worker.Release(); }
    }
}
