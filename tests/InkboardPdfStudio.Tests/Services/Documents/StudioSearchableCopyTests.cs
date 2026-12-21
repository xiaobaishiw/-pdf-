using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using PdfSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioSearchableCopyTests
{
    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("inkboard-copy-text-");
        var previous = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(dir.FullName, "records"));
        try
        {
            Flow(Path.Combine(dir.FullName, "diagram.pdf"), Path.Combine(dir.FullName, "copy.pdf"));
            Rotation(Path.Combine(dir.FullName, "rotate.pdf"), Path.Combine(dir.FullName, "both.pdf"));
            TestAssert.True(!Directory.EnumerateFiles(dir.FullName, ".inkboard-*.tmp").Any());
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", previous);
            dir.Delete(true);
        }
    }

    private static void Keep(string path, string name)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.Copy(path, Path.Combine(folder, "copy-text-" + name + ".pdf"), true);
    }

    private static void Flow(string path, string target)
    {
        StudioTextTests.CreateDocument(path);
        var original = File.ReadAllBytes(path);
        var engine = new StudioAreaSelectionTests.CountingOcr();
        var vm = StudioReopenTests.Create(engine);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        bool Export(string file, CancellationToken token = default) =>
            vm.ExportAvailableTextAsync(file, token).GetAwaiter().GetResult();
        void Select(Rect? bounds)
        {
            vm.StartRecognition([1], region: bounds);
            vm.ActiveRecognition.GetAwaiter().GetResult();
        }
        File.WriteAllBytes(target, original);
        TestAssert.True(!Export(target) && engine.Calls == 0 && FileContent.Matches(target, original));
        vm.AddCommentAnnotation(new Point(80, 80));
        TestAssert.True(!vm.ExportSearchableAsync(target).GetAwaiter().GetResult() && engine.Calls == 0 &&
            vm.RecognitionMessage.Contains("批注") && FileContent.Matches(target, original));
        vm.CancelCommentAction();
        Select(null);
        Select(new(39, 208, 40, 29));
        TestAssert.True(vm.SelectedText == "离线" && vm.CorrectOcrSelection("本地"));
        Select(new(79, 208, 40, 29));
        TestAssert.True(vm.SelectedText == "识别" && vm.ExcludeOcrSelection(vm.ActiveTextRange!));
        TestAssert.True(vm.PagesWithOcrText == 1 && engine.Calls == 1);
        var job = vm.ActiveRecognition;
        TestAssert.True(vm.FindTextAsync("Inkboard PDF").GetAwaiter().GetResult() != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        vm.ClearTextRange();
        StudioReviewItemsTests.AddComment(vm, "有待澄清的定义");
        StudioReviewItemsTests.AddInk(vm, y: 300);
        TestAssert.True(!Export(target, new CancellationToken(true)) && !Export(path) && !Export(path + ".txt"));
        using (var hold = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            TestAssert.True(!Export(target));
        TestAssert.True(FileContent.Matches(target, original) && FileContent.Matches(path, original));
        TestAssert.True(Export(target), vm.RecognitionMessage);
        TestAssert.True(vm.ActiveRecognition == job && engine.Calls == 1 && !vm.HasPageRecognition(2));
        TestAssert.True(vm.HasUnsavedChanges && !vm.IsExporting && vm.DocumentPath == path);
        TestAssert.True(vm.Undo() && vm.CurrentPageInkStrokes.Count == 0);
        TestAssert.True(vm.Redo() && vm.CurrentPageInkStrokes.Count == 1);
        void Reopen(bool whole)
        {
            var state = PdfHandwritingPersistenceService.ReadSnapshot(target, File.ReadAllBytes(target));
            TestAssert.True(state.Comments?.Single().Text == "有待澄清的定义" && state.TextStudio?.Marks.Count == 1);
            using var pdf = new PdfDocument(new PdfReader(target));
            TestAssert.Equal(2, pdf.GetNumberOfPages());
            string Text(int n) => string.Concat(PdfPageAnalysis.Read(pdf.GetPage(n), default).Lines
                .Select(l => l.Text)).Replace(" ", "");
            var s = Text(1);
            TestAssert.True(s == "InkboardPDFStudio本地中文", "Wrong native + partial row: " + s);
            TestAssert.Equal(whole ? "离线识别中文" : "", Text(2));
        }
        Reopen(false);
        Keep(target, "available");
        TestAssert.True(vm.ExportSearchableAsync(target).GetAwaiter().GetResult(), vm.RecognitionMessage);
        TestAssert.True(engine.Calls == 2 && vm.PagesWithOcrText == 2 && vm.HasUnsavedChanges);
        Reopen(true);
        Keep(target, "complete");
        TestAssert.True(FileContent.Matches(path, original));
        Console.WriteLine("PASS SEARCH COPY corrected/excluded, no extra OCR, remaining page only, original unchanged, undo/redo, annotations, cancellation and locked target");
    }

    private static void Rotation(string path, string target)
    {
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
            for (var n = 1; n <= 6; n++)
            {
                int width = n is 2 or 4 ? 340 : 440, height = 780 - width;
                var page = pdf.AddNewPage(new PdfSize(width + 40, height + 60));
                page.SetRotation(90 * ((n - 1) % 4));
                page.SetCropBox(new(20, 30, width, height));
                if (n == 5) page.GetPdfObject().Put(PdfName.UserUnit, new PdfNumber(1.5));
                var canvas = new PdfCanvas(page);
                canvas.SetFillColorRgb(.96f, .98f, .94f).Rectangle(20, 30, width, height).Fill()
                    .SetFillColorRgb(.15f, .22f, .38f).BeginText().SetFontAndSize(font, 12)
                    .MoveText(width / 2, height / 2).ShowText("Native " + n).EndText()
                    .SetStrokeColorRgb(.9f, .2f, .07f).SetLineWidth(3)
                    .MoveTo(26, 48).LineTo(width + 18, height).Stroke()
                    .ConcatMatrix(2, 0, 0, 2, 65, 78);
                var annotation = new PdfDictionary();
                annotation.Put(PdfName.Type, PdfName.Annot);
                annotation.Put(PdfName.Subtype, n == 6 ? PdfName.Redact : PdfName.Text);
                annotation.Put(PdfName.Rect, new PdfArray(new double[] { 43, 236, 59, 252 }));
                annotation.Put(PdfName.Contents, new PdfString("Reference mark"));
                annotation.MakeIndirect(pdf);
                page.GetPdfObject().Put(PdfName.Annots, new PdfArray { annotation });
            }
        }
        var original = File.ReadAllBytes(path);
        var state = new HandwritingDocumentState(path, []) { FileRevision = new(original, 6) };
        var reverse = StudioHandoutTextTests.MixedReverse();
        var forward = reverse.Map(p => new Point(440 - p.X, 340 - p.Y));
        static TextLine Row(string value) => new(value.Select((ch, i) =>
            new TextAtom(ch.ToString(), TextQuad.FromRect(new(30 + 12 * i, 95, 12, 17)), TextOrigin.Recognized)).ToArray());
        var values = Enumerable.Range(1, 5).ToDictionary(n => n,
            n => new[] { forward, Row("Page " + n + " 简体"), reverse });
        int Write(Dictionary<int, TextLine[]> lines) =>
            PdfHandwritingPersistenceService.ExportSearchable(path, target, state, lines, default);
        TestAssert.Equal(values.Values.SelectMany(x => x).Sum(l => l.Atoms.Count), Write(values));
        Keep(path, "source");
        Keep(target, "rotated");
        using (var pdf = new PdfDocument(new PdfReader(target)))
        {
            for (var n = 1; n <= 6; n++)
            {
                var page = pdf.GetPage(n);
                var index = PdfPageAnalysis.Read(page, default);
                TestAssert.True(page.GetPdfObject().GetAsArray(PdfName.Annots)?.Size() == 1);
                var words = index.Lines.Where(l => l.Text.Contains("WiFi")).OrderBy(l => l.Atoms[0].Quad.Center.Y).ToArray();
                TestAssert.Equal(n == 6 ? 0 : 2, words.Length, "Missing row on page " + n);
                if (n == 6) continue;
                for (var i = 0; i < 2; i++)
                {
                    var expected = i == 0 ? forward : reverse;
                    TestAssert.Equal(expected.Text, words[i].Text, $"Page {n} row {i}, unexpected segmentation: {string.Join("/", index.Lines.Select(l => l.Text))}");
                    var errors = words[i].Atoms.Zip(expected.Atoms, (a,b) => (a.Quad.Center - b.Quad.Center).Length);
                    TestAssert.True(errors.Max() < 1, $"Misaligned search text, page {n}: {errors.Max():F3}");
                }
            }
        }
        var before = File.ReadAllBytes(target);
        void Reject(int page, string value, string reason)
        {
            try { Write(new() { [page] = [Row(value)] }); throw new Exception("Expected rejection: " + reason); }
            catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains(reason), ex.Message); }
            TestAssert.True(FileContent.Matches(target, before) && FileContent.Matches(path, original));
        }
        Reject(6, "Secret", "密文");
        Reject(3, "\uFFFD", "不支持");
        Console.WriteLine("PASS SEARCH COPY reversed mixed widths, rotations, offset crop, UserUnit, native graphic and foreign annotations, redaction and unsupported glyph reject");
    }
}
