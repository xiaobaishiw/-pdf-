using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.IO.Image;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Navigation;
using iText.Kernel.Pdf.Xobject;
using SkiaSharp;
using Sheet = InkboardPdfStudio.Services.Documents.ReviewHandout.Sheet;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Print one practice page per selected source page. When requested,
/// generate corresponding answers and local links. Other visible page content
/// remains in the image, even when exporting only the questions.</summary>
internal sealed partial class RecallWorkbook
{
    private sealed record Layout(Sheet Source, int Entries, int Width, int Height, float Scale, bool Ruled)
    {
        internal static Layout Create(Sheet source, int entries, bool ruled)
        {
            // A4 in PDF points. Keep the full original aspect and enough room
            // for at least four writing lines, even on a tall portrait slide.
            if (ruled)
                return new(source, entries, 595, 842, Math.Min(1.5f, Math.Min(547 / source.Width, 576 / source.Height)), true);
            var scale = Math.Min(1, Math.Min(920 / source.Width, 1200 / source.Height));
            return new(source, entries, Math.Max(424, (int)Math.Ceiling(source.Width * scale)),
                (int)Math.Ceiling(source.Height * scale) + 50, scale, false);
        }
        internal Rectangle Body => new((Width - Source.Width * Scale) / 2, Ruled ? Height - 68 - Source.Height * Scale : 0,
            Source.Width * Scale, Source.Height * Scale);
        internal float[] Button => [Width - 140, Height - 40, Width - 16, Height - 10];
    }

    private sealed record Stamp(Layout Layout, int To, string Label, byte[] Paint, byte[] Image, int W, int H);

    internal static void Write(string source, string destination, HandwritingDocumentState snapshot,
        RecallSet exercises, IProgress<ReviewHandout.Progress>? progress, CancellationToken token, bool ruled = false,
        bool questionsOnly = false)
    {
        token.ThrowIfCancellationRequested();
        var numbers = exercises.Questions.Select(item => item.PageNumber).Distinct().Order().ToArray();
        if (numbers.Length == 0) throw new InvalidDataException("当前列表没有能定位的原文或图框。");
        var book = new RecallWorkbook();
        var stamps = new Stamp[questionsOnly ? numbers.Length : 2 * numbers.Length];
        ExportFile.WriteStream(source, destination, ".pdf", output =>
        {
            var background = PdfHandwritingPersistenceService.HandoutBackground(source, snapshot, numbers, token);
            var layouts = new Layout[numbers.Length];
            using (var reader = PdfReaders.Open(background.Bytes))
            using (var input = new PdfDocument(reader))
            {
                for (var i = 0; i < numbers.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var page = numbers[i];
                    layouts[i] = Layout.Create(ReviewHandout.Measure(input.GetPage(page), page), exercises.OnPage(page).Count, ruled);
                }
            }
            using var writer = new PdfWriter(output);
            writer.SetCloseStream(false);
            using var pdf = new PdfDocument(writer);
            var title = ruled ? "遮字练习 · A4 作答纸" : "遮字练习";
            pdf.GetDocumentInfo().SetTitle(questionsOnly ? title + " · 仅题页" : title);
            var outline = pdf.GetOutlines(false);
            var pages = new PdfPage[stamps.Length];
            // Create all references in reading order. Then process a pair at a
            // time; no need to hold encoded answers until the end of the book.
            for (var i = 0; i < pages.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var layout = layouts[i % numbers.Length];
                var page = pages[i] = pdf.AddNewPage(new PageSize(layout.Width, layout.Height));
                var section = i < numbers.Length ? "练习" : "核对";
                outline.AddOutline($"{section} · 原第 {layout.Source.Number} 页").AddDestination(PdfExplicitDestination.CreateFit(page));
            }
            var inks = snapshot.Pages.ToDictionary(p => p.PageNumber);
            var shapes = (snapshot.Shapes ?? []).ToLookup(p => p.PageNumber);
            for (var i = 0; i < numbers.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var layout = layouts[i];
                var n = numbers[i];
                progress?.Report(new($"正在制作遮字练习 {i + 1} / {numbers.Length} · 原第 {n} 页", i));
                var answer = Picture(background, layout.Source, inks.GetValueOrDefault(n), shapes[n], token);
                // Never add an answer object to a questions-only PDF. Deleting
                // answer pages afterwards could leave original image streams.
                PdfIndirectReference? pair = null;
                if (!questionsOnly)
                {
                    var j = i + numbers.Length;
                    pair = pages[j].GetPdfObject().GetIndirectReference();
                    stamps[j] = book.Paint(pages[j], layout, answer, pages[i].GetPdfObject().GetIndirectReference(),
                        i, numbers.Length, practice: false);
                }
                token.ThrowIfCancellationRequested();
                var question = Cover(answer, exercises.OnPage(n), n, token);
                stamps[i] = book.Paint(pages[i], layout, question, pair, i, numbers.Length, practice: true);
            }
            token.ThrowIfCancellationRequested();
            progress?.Report(new(questionsOnly ? "正在核对练习页…" : "正在核对练习页、原文和跳转…", numbers.Length));
        }, path => Verify(path, stamps, token), token, snapshot.FileRevision?.Current);
    }

    // Use precisely the same displayed background and stroke mapping as an
    // ordinary handout. Render live ink and shapes on a private, upright sheet.
    // Neither the scratch page nor an uncovered object reaches a practice page.
    private static byte[] Picture(PdfHandwritingPersistenceService.HandoutSource background, Sheet sheet,
        HandwritingPageState? ink, IEnumerable<HandwritingShapeState> shapes, CancellationToken token)
    {
        var picture = ReviewHandout.Render(background, sheet, token).GetAwaiter().GetResult();
        if (ink is not { Strokes.Count: > 0 } && !shapes.Any()) return picture;
        token.ThrowIfCancellationRequested();
        using var stream = new MemoryStream();
        using (var doc = new PdfDocument(new PdfWriter(stream)))
        {
            var page = doc.AddNewPage(new PageSize(sheet.Width, sheet.Height));
            var original = new PdfImageXObject(ImageDataFactory.Create(picture));
            new PdfCanvas(page).AddXObjectFittedIntoRectangle(original, new Rectangle(0, 0, sheet.Width, sheet.Height));
            original.Flush();
            PdfHandwritingPersistenceService.DrawHandoutObjects(page, ink, shapes, token);
        }
        token.ThrowIfCancellationRequested();
        return ReviewHandout.Render(new(stream.ToArray(), false), sheet with { Number = 1 }, token).GetAwaiter().GetResult();
    }

    private static byte[] Cover(byte[] original, IReadOnlyList<ReviewItem> items, int page, CancellationToken token)
    {
        using var bitmap = SKBitmap.Decode(original) ?? throw new InvalidDataException($"无法读取第 {page} 页画面。");
        using var paper = new SKPaint { Color = new SKColor(222, 235, 255), IsAntialias = false };
        using var rule = new SKPaint { Color = new SKColor(39, 101, 182), IsAntialias = true, Style = SKPaintStyle.Stroke };
        using (var canvas = new SKCanvas(bitmap))
        {
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                foreach (var band in item.Mask!.Bands)
                {
                    var q = band.Map(p => new(p.X * bitmap.Width, p.Y * bitmap.Height));
                    if (q.Width < 2 || q.Height < 3 || q.Center.X < 0 || q.Center.X >= bitmap.Width ||
                        q.Center.Y < 0 || q.Center.Y >= bitmap.Height)
                        throw new InvalidDataException($"原第 {page} 页有摘录过小或超出页面，请更换筛选后导出。");
                    using var polygon = new SKPath();
                    polygon.MoveTo((float)q.TopLeft.X, (float)q.TopLeft.Y);
                    polygon.LineTo((float)q.TopRight.X, (float)q.TopRight.Y);
                    polygon.LineTo((float)q.BottomRight.X, (float)q.BottomRight.Y);
                    polygon.LineTo((float)q.BottomLeft.X, (float)q.BottomLeft.Y);
                    polygon.Close();
                    canvas.DrawPath(polygon, paper);
                    var inset = (q.TopLeft - q.BottomLeft) * .07;
                    rule.StrokeWidth = (float)Math.Clamp(q.Height * .065, 1, 4);
                    canvas.DrawLine((float)(q.BottomLeft.X + inset.X), (float)(q.BottomLeft.Y + inset.Y),
                        (float)(q.BottomRight.X + inset.X), (float)(q.BottomRight.Y + inset.Y), rule);
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return ReviewHandout.Encode(bitmap, token);
    }
}
