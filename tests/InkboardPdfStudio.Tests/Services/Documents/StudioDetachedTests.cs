using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Filespec;
using Path = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

// An external editor can keep normal PDF appearances but discard the companion
// attachment. Saving a new drawing must not claim or delete those appearances.
internal static class StudioDetachedTests
{
    private static void CheckUnlinked(PdfHandwritingPersistenceService writer, string initial, string path, Action<string> sample)
    {
        // Only the catalog association disappeared. The embedded JSON is
        // still an ordinary file belonging to the user, not a live layer.
        byte[] NamedContent(PdfDocument pdf, int count)
        {
            var tree = pdf.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames();
            TestAssert.Equal(count, tree.Count);
            var raw = tree[new PdfString("InkboardHandwriting.json")];
            var spec = (PdfDictionary)(raw is PdfIndirectReference reference ? reference.GetRefersTo() : raw);
            return spec.GetAsDictionary(PdfName.EF).GetAsStream(PdfName.F).GetBytes();
        }
        byte[] original;
        using (var document = new PdfDocument(new PdfReader(initial),new PdfWriter(path)))
        {
            original = NamedContent(document, 1);
            document.GetCatalog().GetPdfObject().Remove(PdfName.AF);
        }
        var state = writer.LoadEditableState(path);
        TestAssert.True(state.Pages.Count == 0);
        foreach (int y in new[] { 132, 240 })
        {
            var fresh = state with { Shapes = [new(2, 24, y, 245, 62, Colors.DarkGreen, Colors.Transparent, 3)] };
            writer.SaveEditableState(path, fresh);
            state = writer.LoadEditableState(path);
            TestAssert.True(state.Shapes?.Single().Y == y && state.Pages.Count == 0);
            using var pdf = new PdfDocument(new PdfReader(path));
            TestAssert.Equal(1, pdf.GetAssociatedFiles().Size());
            TestAssert.True(NamedContent(pdf, 2).SequenceEqual(original));
            TestAssert.Equal(4, pdf.GetPage(1).GetAnnotations().Count);
            TestAssert.Equal(2, pdf.GetPage(2).GetAnnotations().Count);
        }
        sample(path);
        Console.WriteLine("PASS UNLINKED name-only attachment retained, one active state after two saves");
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("inkboard-detached-");
        var files = new List<string>();
        string FileFor(string name)
        {
            var path = Path.Combine(dir.FullName, name + ".pdf");
            files.Add(path);
            return path;
        }
        void Sample(string path)
        {
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } target)
                File.Copy(path, Path.Combine(target, "detached-" + Path.GetFileName(path)), true);
        }
        try
        {
            var source = FileFor("editable");
            using (var pdf = new PdfDocument(new PdfWriter(source)))
                for (int i = 0; i < 2; i++) pdf.AddNewPage(new PageSize(320, 400));
            var asset = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null,
                new byte[] { 40, 40, 215, 255, 50, 180, 46, 255, 240, 90, 45, 255, 142, 43, 43, 255 }, 8);
            asset.Freeze();
            var pages = new[] { 1, 2 }.Select(n => new HandwritingPageState(n,
                [new(n, EditorToolKind.Pen, Colors.MidnightBlue, 8, 1, false,
                    [new(50, 45, .8), new(170, 50, .8)])], 320, 400)).ToArray();
            var state = new HandwritingDocumentState(source, pages,
                Shapes: [new(1, 45, 96, 130, 54, Colors.Indigo, Colors.Transparent, 4)],
                Images: [new(1, 60, 284, 110, 75, "rgb")],
                TextStudio: new([new PdfTextMark("line", 1, PdfTextMarkKind.Highlight,
                    Colors.Gold, [40, 218, 175, 218, 40, 191, 175, 191])], []))
            { PictureAssets = new Dictionary<string, BitmapSource> { ["rgb"] = asset } };
            var service = new PdfHandwritingPersistenceService();
            service.SaveEditableState(source, state);
            var engine = new CommercialPdfEngine();
            TestAssert.True(engine.OpenDocument(source).PageLayouts.All(l => !l.Annotations.Visible));
            Sample(source);

            foreach (bool foreign in new[] { false, true })
            {
                var prefix = foreign ? "foreign-" : "";
                var file = FileFor(prefix + "stripped");
                using (var pdf = new PdfDocument(new PdfReader(source), new PdfWriter(file)))
                {
                    var catalog = pdf.GetCatalog();
                    catalog.GetPdfObject().Remove(PdfName.AF);
                    var tree = catalog.GetNameTree(PdfName.EmbeddedFiles);
                    foreach (var key in tree.GetNames().Keys.ToArray()) tree.RemoveEntry(key);
                    if (foreign)
                        pdf.AddAssociatedFile("notes.bin", PdfFileSpec.CreateEmbeddedFileSpec(pdf,
                            new byte[] { 18, 42, 7 }, "notes", "notes.bin", null, null, PdfName.Data));
                }
                Sample(file);
                var bytes = File.ReadAllBytes(file);
                var opened = engine.OpenDocument(file);
                var old = service.LoadEditableState(file) with
                {
                    FileRevision = new PdfFileRevision(bytes, 2),
                    PictureAssets = new Dictionary<string, BitmapSource>()
                };
                TestAssert.True(old.Pages.Count == 0 && old.Shapes is not { Count: > 0 });
                service.SaveEditableState(file, old);
                TestAssert.True(FileContent.Matches(file, bytes));
                var visible = opened.PageLayouts.Count(l => l.Annotations.Visible && !l.Annotations.Mixed);
                var review = ReviewCollection.FromPdf(opened, default);
                var fresh = old with { Shapes = [new(2, 24, 132, 245, 62, Colors.DarkGreen, Colors.Transparent, 3)] };
                var paper = PdfHandwritingPersistenceService.HandoutBackground(file, fresh, [1, 2], default);
                var one = PdfHandwritingPersistenceService.HandoutBackground(file, fresh, [2], default);
                var background = FileFor(prefix + "background");
                File.WriteAllBytes(background, paper.Bytes);
                var copy = FileFor(prefix + "search");
                PdfHandwritingPersistenceService.ExportSearchable(file, copy, fresh,
                    new Dictionary<int, TextLine[]>(), default);
                var merged = FileFor(prefix + "merged");
                File.Copy(file, merged);
                service.MergeIntoPdf(merged, fresh with { SourcePath = merged, FileRevision = null });
                TestAssert.True(FileContent.Matches(file, bytes));
                service.SaveEditableState(file, fresh);
                var saved = FileFor(prefix + "saved");
                File.Copy(file, saved);
                var next = engine.OpenDocument(file);
                var again = service.LoadEditableState(file);
                TestAssert.True(again.Shapes?.Count == 1 && again.Pages.Count == 0);
                service.SaveEditableState(file, again with { Shapes = [] });
                var removed = FileFor(prefix + "removed");
                File.Copy(file, removed);
                var observations = new List<int>();
                foreach (var path in new[] { background, copy, merged, saved, removed })
                {
                    Sample(path);
                    using var pdf = new PdfDocument(new PdfReader(path));
                    var entries = Enumerable.Range(1, 2).SelectMany(n => pdf.GetPage(n).GetAnnotations()).ToArray();
                    observations.Add(entries.Count(a => !AnnotationDisplay.Managed(a.GetPdfObject())));
                    if (foreign)
                    {
                        var tree = pdf.GetCatalog().GetNameTree(PdfName.EmbeddedFiles);
                        TestAssert.True(tree.GetNames().ContainsKey(new PdfString("notes.bin")));
                    }
                }
                Console.WriteLine($"DETACHED foreign={foreign}, visible={visible}, notes={review.Items.Count}, " +
                    $"handout pages={paper.WithAnnotations}/{one.WithAnnotations}, retained={string.Join(',', observations)}");
                TestAssert.Equal(2, visible);
                TestAssert.True(review.Items.Count == 3 && review.Items.All(i => i.External));
                TestAssert.True(paper.WithAnnotations && one.WithAnnotations && observations.All(n => n == 5));
                TestAssert.True(next.PageLayouts[1].Annotations.Mixed);
                TestAssert.True(ReviewCollection.FromPdf(next, default).Items.Count == 3);
                foreach (int n in new[] { 1, 2 })
                {
                    byte[] Pixels(PdfEngineDocument d, bool thumb)
                    {
                        var image = (BitmapSource)(thumb ? engine.RenderThumbnail(d, n, 230).GetAwaiter().GetResult()
                            : engine.RenderPage(d, n, 1.5).GetAwaiter().GetResult());
                        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                        return pixels;
                    }
                    foreach (bool thumbnail in new[] { true, false })
                    {
                        var expected = Pixels(opened, thumbnail);
                        TestAssert.True(expected.Count(c => c < 170) > 250 && expected.SequenceEqual(Pixels(next, thumbnail)));
                    }
                }
            }
            CheckUnlinked(service, source, FileFor("unlinked"), Sample);
            foreach (var emptyKind in new[] { "empty", "uncompressed", "no-stream" })
            {
                var broken = FileFor(emptyKind + "-before");
                using (var pdf = new PdfDocument(new PdfReader(source), new PdfWriter(broken)))
                {
                    var spec = pdf.GetAssociatedFiles().GetAsDictionary(0);
                    if (emptyKind != "no-stream")
                    {
                        var empty = new PdfStream(Array.Empty<byte>());
                        if (emptyKind == "uncompressed") empty.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                        empty.MakeIndirect(pdf);
                        var dictionary = spec.GetAsDictionary(PdfName.EF);
                        dictionary.Put(PdfName.F, empty);
                        dictionary.Put(PdfName.UF, empty);
                    }
                    else spec.Remove(PdfName.EF);
                }
                Sample(broken);
                var original = File.ReadAllBytes(broken);
                var displayed = engine.OpenDocument(broken);
                var present = displayed.PageLayouts.Count(p => p.Annotations.Visible);
                var previous = service.LoadEditableState(broken);
                TestAssert.True(previous.Pages.Count == 0 && previous.Shapes is not { Count: > 0 });
                var after = FileFor(emptyKind + "-after");
                File.Copy(broken, after);
                var newState = previous with
                {
                    SourcePath = after, Shapes = [new(2, 24, 132, 245, 62, Colors.DarkGreen, Colors.Transparent, 3)]
                };
                service.SaveEditableState(after, newState);
                Sample(after);
                using var check = new PdfDocument(new PdfReader(after));
                var kept = Enumerable.Range(1, 2).SelectMany(n => check.GetPage(n).GetAnnotations())
                    .Count(a => !AnnotationDisplay.Managed(a.GetPdfObject()));
                Console.WriteLine($"MISSING PAYLOAD {emptyKind} pages={present}, annotations={kept}");
                TestAssert.True(present == 2 && kept == 5);
                TestAssert.True(ReviewCollection.FromPdf(displayed, default).Items.Count == 3);
                TestAssert.True(service.LoadEditableState(after).Shapes?.Single().Y == 132);
                TestAssert.True(FileContent.Matches(broken, original));
                TestAssert.Equal(2, check.GetAssociatedFiles().Size());
                TestAssert.Equal(2, check.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Count);
            }
            Console.WriteLine("PASS MISSING PAYLOAD old file entries and appearances retained, new rectangle editable");
            Console.WriteLine("PASS DETACHED five appearances, no attachment and unrelated attachment, display, thumb, review, write paths, reopen");
        }
        finally
        {
            foreach (string f in files) File.Delete(f);
            dir.Delete();
        }
    }
}
