using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using PDFtoImage;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed record OcrImage(string Id, BitmapSource Source, Rect Box, double Angle);
internal sealed record RecognizedImage(string Id, IReadOnlyList<TextLine> LocalLines)
{
    public IEnumerable<TextLine> Project(Rect box, double angle)
    {
        var transform = System.Windows.Media.Matrix.Identity;
        transform.Scale(box.Width, box.Height);
        transform.Translate(box.Left, box.Top);
        transform.RotateAt(angle, box.Left + box.Width / 2, box.Top + box.Height / 2);
        return LocalLines.Select(line => line.Map(transform.Transform));
    }
}

internal sealed record RecognizedPage(PageCoordinates Space, IReadOnlyList<TextLine> Lines, IReadOnlyList<RecognizedImage> Inserted,
    bool IsWholePage, int Orientation)
{
    public int Count => Lines.Count(l => !l.Excluded) + Inserted.Sum(x => x.LocalLines.Count(l => !l.Excluded));
    internal IEnumerable<TextLine> AllLines => Lines.Concat(Inserted.SelectMany(i => i.LocalLines));
    // Store coverage in unscaled page coordinates, including boxes that returned
    // no text. Two separate selections must not cover the gap between them.
    public IReadOnlyList<Rect> CoveredAreas { get; init; } = [];

    public bool Covers(Rect area) => IsWholePage ||
        CoveredAreas.Any(box => Rect.Inflate(box, .5, .5).Contains(area));
}

internal static class OcrPageReader
{
    public static async Task<RecognizedPage> ReadAsync(PdfDocumentInfo document, int pageNumber,
        PdfPageAnalysis analysis, IPageOcrEngine engine, IReadOnlyList<OcrImage> inserted, Rect? requested,
        int orientation, IProgress<OcrProgress> progress, CancellationToken token)
    {
        var space = analysis.Space;
        var regions = Regions(analysis, requested);
        var pageLines = new List<TextLine>();
        if (regions.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            if(engine is WindowsOfflineOcrService)NeuralOcrEngine.PrepareForPage();
            progress.Report(new(0, 0, "准备清晰页面"));
            var bitmap = await Rasterize(document, pageNumber, space, token).ConfigureAwait(false);
            var pixels = new Size(bitmap.PixelWidth, bitmap.PixelHeight);
            var result = await engine.ReadAsync(bitmap, new(regions.Select(r => space.ToView(r, pixels)).ToArray(), orientation),
                progress, token).ConfigureAwait(false);
            var lines = OcrLabelGaps.Refine(result.Lines,bitmap,new Rect(new Point(),pixels),token);
            foreach (var ln in lines)
            {
                var line = ln.Map(p => space.FromView(p, pixels));
                if (analysis.ProtectedAreas.Any(r => r.IntersectsWith(line.Bounds))) continue;
                if (requested is { } crop && !crop.IntersectsWith(line.Bounds)) continue;
                pageLines.Add(line);
            }
        }

        var images = new List<RecognizedImage>();
        foreach (var item in inserted)
        {
            token.ThrowIfCancellationRequested();
            if (item.Box.Width < 1 || item.Box.Height < 1) continue;
            var map = System.Windows.Media.Matrix.Identity;
            map.Scale(item.Box.Width / item.Source.PixelWidth, item.Box.Height / item.Source.PixelHeight);
            map.Translate(item.Box.X, item.Box.Y);
            map.RotateAt(item.Angle, item.Box.X + item.Box.Width / 2, item.Box.Y + item.Box.Height / 2);
            map.Invert();
            var crop = TextQuad.FromRect(requested ?? space.Bounds).Map(map.Transform).Bounds;
            var result = await engine.ReadAsync(item.Source, new([crop], orientation), progress, token).ConfigureAwait(false);
            var local = result.Lines.Select(line => new TextLine(line.Atoms.Select(a => a with
            {
                Origin = TextOrigin.InsertedImage,
                ObjectId = item.Id,
                Quad = a.Quad.Map(p => new Point(p.X / item.Source.PixelWidth, p.Y / item.Source.PixelHeight))
            }).ToArray())).ToArray();
            images.Add(new(item.Id, local));
        }
        return new(space, pageLines, images, requested is null, orientation)
        {
            CoveredAreas = requested is { } area ? [area] : []
        };
    }

    private static List<Rect> Regions(PdfPageAnalysis page, Rect? requested)
    {
        var full = page.Space.Bounds;
        if (requested.HasValue)
        {
            var rect = Rect.Intersect(full, requested.Value);
            return rect.IsEmpty ? [] : [rect];
        }
        var images = page.Images.Select(i => Rect.Intersect(i.Quad.Bounds, full))
            .Where(r => !r.IsEmpty && r.Width > 1 && r.Height > 1).ToArray();
        // Page scans often consist of rows of small JPEG strips. Reading them
        // independently cuts symbols at the seams and loses paragraph order.
        if (images.Length == 0) return page.Lines.Count == 0 ? [full] : [];
        if (images.Length > 48 || images.Sum(r => r.Width * r.Height) > full.Width * full.Height * .62)
            return [full];
        var results = new List<Rect>();
        foreach (var rect in images)
        {
            var area = rect;
            area.Inflate(2, 2);
            area.Intersect(full);
            for (var i = results.Count - 1; i >= 0; i--)
            {
                if (!results[i].IntersectsWith(area)) continue;
                area.Union(results[i]);
                results.RemoveAt(i);
            }
            results.Add(area);
        }
        return results;
    }

    internal static Task<BitmapSource> Rasterize(PdfDocumentInfo document, int pageNumber, PageCoordinates space,
        CancellationToken token) => PdfRenderGate.RunAsync(async () =>
    {
        var data = document.EngineDocument?.Content ?? await File.ReadAllBytesAsync(document.FilePath, token).ConfigureAwait(false);
        var size = space.Size;
        var scale = Math.Min(240d / 72 * space.UserUnit, 4300d / Math.Max(size.Width, size.Height));
        var settings = new RenderOptions
        {
            Width = Math.Max(1, (int)Math.Round(size.Width * scale)),
            Height = Math.Max(1, (int)Math.Round(size.Height * scale)),
            WithAspectRatio = true,
            WithAnnotations = false,
            AntiAliasing = PdfAntiAliasing.All,
            BackgroundColor = SKColors.White,
            UseTiling = true
        };
        await foreach (var bitmap in Conversion.ToImagesAsync(data, [pageNumber - 1], null, settings, token).ConfigureAwait(false))
        {
            using (bitmap) return (BitmapSource)await PdfImageSourceConverter.ConvertToBitmapSourceAsync(bitmap, token).ConfigureAwait(false);
        }
        throw new InvalidDataException("无法渲染所选 PDF 页面。");
    }, token);
}
