using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;
using Path = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioExternalAnnotationTests
{
    private static byte[] Pixels(ImageSource source)
    {
        var image = new FormatConvertedBitmap((BitmapSource)source, PixelFormats.Bgra32, null, 0);
        var data = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(data, image.PixelWidth * 4, 0);
        return data;
    }

    private static void External(PdfDocument file, PdfPage page, bool hidden)
    {
        int bottom = hidden ? 150 : 240;
        var ink = new PdfInkAnnotation(new Rectangle(40, bottom, 140, 16),
            new PdfArray { new PdfArray(new double[]{42, bottom + 8, 178, bottom + 8}) });
        var color = hidden ? new DeviceRgb(0, 218, 0) : new DeviceRgb(233, 0, 0);
        var appearance = new PdfFormXObject(new Rectangle(0, 0, 140, 16));
        new PdfCanvas(appearance, file).SetLineWidth(8).SetStrokeColor(color).MoveTo(2, 8).LineTo(138, 8).Stroke();
        ink.SetColor(color);
        ink.SetNormalAppearance(appearance.GetPdfObject());
        if (hidden) ink.SetFlag(PdfAnnotation.NO_VIEW);
        page.AddAnnotation(ink);
    }

    private static void Create(string path)
    {
        using var pdf = new PdfDocument(new PdfWriter(path));
        for (var n = 1; n <= 3; n++)
        {
            var page = pdf.AddNewPage(new PageSize(320, 400));
            if (n == 2)
            {
                page.SetCropBox(new Rectangle(20, 30, 270, 310));
                page.SetRotation(90);
            }
            if (n != 3) External(pdf, page, false);
            External(pdf, page, true);
        }
    }

    private static void Unlabel(string path, string older)
    {
        using var pdf = new PdfDocument(new PdfReader(path), new PdfWriter(older));
        for (int n = 1; n <= pdf.GetNumberOfPages(); n++)
        {
            foreach (var a in pdf.GetPage(n).GetAnnotations().Where(a => PdfMarkupWriter.Owned(a, PdfMarkupWriter.InkPrefix)))
            {
                a.GetPdfObject().Remove(PdfMarkupWriter.Owner);
                a.GetPdfObject().Remove(PdfName.NM);
                a.GetPdfObject().Remove(new PdfName("InkboardInkSpace"));
                // Pre-tag releases wrote unlabelled strokes in the full
                // media box, even on this cropped 90 degree sheet.
                if (n == 2)
                {
                    // Media-box scale also affected pressure stroke padding.
                    a.GetPdfObject().Put(PdfName.Rect, new PdfArray(new double[] { 42.50, 53.69, 70.09, 230.19 }));
                    a.GetPdfObject().Put(PdfName.InkList, new PdfArray
                    {
                        new PdfArray(new double[] { 53.33, 64.52, 59.26, 219.35 })
                    });
                }
            }
        }
    }

    private static void CheckHandoutSource(string directory)
    {
        var path = Path.Combine(directory, "handout-ink.pdf");
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            for (var n = 1; n <= 4; n++)
            {
                var page = pdf.AddNewPage(new PageSize(320, 400));
                if (n == 2) External(pdf, page, true);
                if (n <= 2) continue;
                External(pdf, page, false);
                var line = page.GetAnnotations().Single();
                if (n == 4) line.GetPdfObject().Put(PdfMarkupWriter.Owner, PdfMarkupWriter.OwnerValue);
                else line.SetName(new PdfString(PdfMarkupWriter.InkPrefix + n));
            }
        }
        // Use an actual companion layer on pages 1 and 2. A tag on its own
        // no longer grants permission to hide the only copy of a stroke.
        var pages = new[] { 1, 2 }.Select(n => new HandwritingPageState(n,
            [new(n, EditorToolKind.Pen, Colors.Blue, 7, 1, false,
                [new(50, 45, .8), new(170, 50, .8)])], 320, 400)).ToArray();
        new PdfHandwritingPersistenceService().SaveEditableState(path, new(path, pages));
        var bytes = File.ReadAllBytes(path);
        var state = new HandwritingDocumentState(path, pages) { FileRevision = new(bytes, 4) };
        var background = PdfHandwritingPersistenceService.HandoutBackground(path, state, [1], default);
        TestAssert.True(!background.WithAnnotations && ReferenceEquals(bytes, background.Bytes));
        foreach (var n in new[] { 2, 3, 4 })
        {
            var mixed = PdfHandwritingPersistenceService.HandoutBackground(path, state, [1, n], default);
            TestAssert.True(mixed.WithAnnotations && !ReferenceEquals(bytes, mixed.Bytes));
            using var result = new PdfDocument(InkboardPdfStudio.Services.PdfReaders.Open(mixed.Bytes));
            TestAssert.True(result.GetPage(1).GetAnnotations().Count == 0 &&
                result.GetPage(n).GetAnnotations().Count == 1);
        }
        var mark = new PdfTextMark("live", 1, PdfTextMarkKind.Highlight,
            System.Windows.Media.Colors.Yellow, [40, 250, 175, 250, 40, 225, 175, 225]);
        var live = state with { TextStudio = new([mark], []) };
        var marked = PdfHandwritingPersistenceService.HandoutBackground(path, live, [1], default);
        TestAssert.True(marked.WithAnnotations && !ReferenceEquals(bytes, marked.Bytes));
        TestAssert.True(FileContent.Matches(path, bytes));
        Console.WriteLine("PASS HANDOUT fast path only for owned ink, mixed and partially labelled annotations and live marks preserved");
    }

    private static void CheckCoincident(string directory)
    {
        var writer = new PdfHandwritingPersistenceService();
        var engine = new CommercialPdfEngine();
        var marker = new PdfName("ExampleForeignInk");
        foreach (var kind in new[] { "tagged", "reverse", "legacy", "same", "ambiguous" })
        {
            var name = Path.Combine(directory, "coincident-" + kind);
            var source = name + "-background.pdf";
            var tagged = name + "-tagged.pdf";
            var mixed = name + "-original.pdf";
            var left = name + "-left.pdf";
            using (var pdf = new PdfDocument(new PdfWriter(source)))
            {
                var page = pdf.AddNewPage(new PageSize(320, 400));
                External(pdf, page, false);
                var foreign = page.GetAnnotations().Single();
                foreign.SetBorder(new PdfArray(new[] { 0d, 0d, 0d }));
                foreign.SetFlag(PdfAnnotation.PRINT);
                if (kind != "same")
                    foreign.GetPdfObject().Put(PdfName.Rect, new PdfArray(new double[] { 33.25, 239.25, 186.75, 256.75 }));
                foreign.GetPdfObject().Put(marker, PdfBoolean.TRUE);
            }
            File.Copy(source, tagged);
            var pen = kind == "legacy" ? Colors.Blue : System.Windows.Media.Color.FromRgb(233, 0, 0);
            var own = new HandwritingPageState(1,
                [new(1, EditorToolKind.Pen, pen, 7, 1, false,
                    [new(42, 152, .8), new(178, 152, .8)])], 320, 400);
            writer.SaveEditableState(tagged, new(tagged, [own]));
            if (kind is "legacy" or "same" or "ambiguous") Unlabel(tagged, mixed);
            else if (kind == "reverse")
            {
                using var reverse = new PdfDocument(new PdfReader(tagged), new PdfWriter(mixed));
                var page = reverse.GetPage(1).GetPdfObject();
                var items = page.GetAsArray(PdfName.Annots);
                page.Put(PdfName.Annots, new PdfArray { items.Get(1), items.Get(0) });
            }
            else File.Copy(tagged, mixed);

            var saved = File.ReadAllBytes(mixed);
            var document = engine.OpenDocument(mixed);
            var plan = document.PageLayouts[0].Annotations;
            var review = ReviewCollection.FromPdf(document, default);
            File.Copy(mixed, left);
            writer.SaveEditableState(left, new(left, []));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } samples)
            {
                Directory.CreateDirectory(samples);
                foreach (var file in new[] { source, mixed, left })
                    File.Copy(file, Path.Combine(samples, Path.GetFileName(file)), true);
            }
            using var result = new PdfDocument(new PdfReader(left));
            var remaining = result.GetPage(1).GetAnnotations();
            var kept = remaining.Count(a => a.GetPdfObject().ContainsKey(marker));
            Console.WriteLine($"COINCIDENT {kind} visible={plan.Visible} mixed={plan.Mixed} rows={review.Items.Count} remaining={remaining.Count} external={kept}");
            if (kind == "ambiguous")
            {
                TestAssert.True(kept == 1 && remaining.Count == 2 && plan.Visible && !plan.Mixed &&
                    review.Items.Sum(item => item.Strokes) == 2 && FileContent.Matches(mixed, saved));
                continue;
            }
            TestAssert.True(kept == 1 && remaining.Count == 1 && plan.Visible && plan.Mixed &&
                review.Items.Count == 1 && review.Items.Single().Strokes == 1, $"Missing external ink in {kind}");
            var actual = Pixels(engine.RenderPage(document, 1, 1.4).GetAwaiter().GetResult());
            var expected = Pixels(engine.RenderPage(engine.OpenDocument(source), 1, 1.4).GetAwaiter().GetResult());
            TestAssert.True(actual.SequenceEqual(expected) && FileContent.Matches(mixed, saved));
        }
        Console.WriteLine("PASS COINCIDENT identical external stroke survives review, rendering and removal of personal ink in four cases, ambiguous pair kept intact");
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("external-preview-");
        try
        {
            CheckHandoutSource(dir.FullName);
            CheckCoincident(dir.FullName);
            var path = Path.Combine(dir.FullName, "foreign.pdf");
            Create(path);
            var original = File.ReadAllBytes(path);
            var engine = new CommercialPdfEngine();
            var input = engine.OpenDocument(path);
            byte[] Read(PdfEngineDocument source, int n, bool thumb) => Pixels(thumb
                ? engine.RenderThumbnail(source, n, 240).GetAwaiter().GetResult()
                : engine.RenderPage(source, n, 1.4).GetAwaiter().GetResult());
            var expected = new Dictionary<(int, bool), byte[]>();
            var states = new List<HandwritingPageState>();
            for (var n = 1; n <= 3; n++)
            {
                var layout = engine.GetPageLayout(input, n);
                foreach (bool thumb in new[] { false, true })
                {
                    var b = Read(input, n, thumb);
                    var color = Enumerable.Range(0, b.Length / 4).Where(i => b[4*i] < 120).ToArray();
                    TestAssert.True(n == 3 ? color.Length == 0 : color.Length > 250 &&
                        color.All(i => b[i*4 + 2] > 180 && b[i*4 + 1] < 120),
                        $"Expected external red only on first two pages. Page {n} thumbnail={thumb} pixels={color.Length}.");
                    expected.Add((n, thumb), b);
                }
                states.Add(new(n, [new HandwritingStroke(n, EditorToolKind.Pen, Colors.Blue, 7, 1, false,
                    [new(50, 45, .8), new(170, 50, .8)])], layout.Width, layout.Height));
            }
            TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
            var storage = new PdfHandwritingPersistenceService();
            storage.SaveEditableState(path, new HandwritingDocumentState(path, states));
            var legacy = Path.Combine(dir.FullName, "legacy.pdf");
            Unlabel(path, legacy);
            foreach (var candidate in new[] { path, legacy })
            {
                var saved = File.ReadAllBytes(candidate);
                var document = engine.OpenDocument(candidate);
                var isLegacy = candidate == legacy;
                var review = ReviewCollection.FromPdf(document, default);
                TestAssert.True(review.Items.Count == 2 && review.Items.Sum(x => x.Strokes) == 2,
                    $"External ink review mismatch after reload. Legacy={isLegacy}, rows={review.Items.Count}");
                foreach (var entry in expected)
                {
                    var (page, thumb) = entry.Key;
                    var plan = document.PageLayouts[page - 1].Annotations;
                    TestAssert.True(plan.Mixed == (page != 3) && plan.Visible == (page != 3) &&
                        (plan.Legacy?.Count ?? 0) == (isLegacy ? 1 : 0));
                    var actual = Read(document, page, thumb);
                    TestAssert.True(actual.SequenceEqual(entry.Value),
                        $"Saved appearance leaked into the background or external pen changed. Page {page}, thumbnail={thumb}, legacy={isLegacy}.");
                }
                TestAssert.True(saved.SequenceEqual(document.Content) && saved.SequenceEqual(File.ReadAllBytes(candidate)));
                TestAssert.Equal(3, storage.LoadEditableState(candidate).Pages.Count);
                if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } examples)
                {
                    Directory.CreateDirectory(examples);
                    File.Copy(candidate, Path.Combine(examples, isLegacy ? "external-legacy.pdf" : "external-mixed.pdf"), true);
                }
            }
            storage.SaveEditableState(legacy, new HandwritingDocumentState(legacy, []));
            using (var pdf = new PdfDocument(new PdfReader(legacy)))
                TestAssert.Equal(5, Enumerable.Range(1, 3).Sum(n => pdf.GetPage(n).GetAnnotations().Count));
            Console.WriteLine("PASS ANNOT external appearance, hidden flag, Inkboard and legacy layers, crop+rotate, 12 page/thumbnail pixel comparisons, metadata and file integrity");
        }
        finally { dir.Delete(true); }
    }
}
