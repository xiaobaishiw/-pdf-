using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Font;
using Box = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioRecallWorkbookTests
{
    internal static RecallSet Create(string path)
    {
        using var doc = new PdfDocument(new PdfWriter(path));
        var rows = new List<ReviewItem>();
        var font = PdfFontFactory.CreateFont();
        for (var i = 0; i < 5; i++)
        {
            var n = i + 1;
            var page = doc.AddNewPage();
            page.SetRotation(90 * (i % 4));
            page.SetCropBox(new Box(28, 47, 510, 337));
            if (i == 1) page.GetPdfObject().Put(PdfName.UserUnit, new PdfNumber(1.25));
            var coords = PageCoordinates.FromPage(page);
            var size = coords.Size;
            var label = "PULSE " + n;
            var angle = i switch { 0 => 0, 1 => 15, 2 => -32, 3 => 90, _ => 180 };
            var axis = new Vector(Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180));
            var down = new Vector(-axis.Y, axis.X);
            Point P(double x, double y) => new Point(size.Width / 2, size.Height / 2) + axis * (x - 52) + down * (y - 13);
            var quad = new TextQuad(P(0, 0), P(106, 0), P(0, 28), P(106, 28));
            var raw = coords.ToPdf(P(5, 21));
            var x = coords.ToPdf(P(6, 21)) - raw;
            var y = coords.ToPdf(P(5, 20)) - raw;
            new PdfCanvas(page).SetFillColorRgb(.93f,.95f,.98f).Rectangle(28, 47, 510, 337).Fill()
                .SetFillColorRgb(.14f,.33f,.63f).Rectangle(28, 352, 510, 32).Fill()
                .BeginText().SetFontAndSize(font, 13).SetFillColorRgb(1,1,1).MoveText(40, 362)
                .ShowText("Digital systems  /  Exercise " + n).EndText()
                .SetFillColorRgb(.09f,.18f,.27f).BeginText().SetFontAndSize(font, 21)
                .SetTextMatrix((float)x.X, (float)x.Y, (float)y.X, (float)y.Y, (float)raw.X, (float)raw.Y)
                .ShowText(label).EndText();
            var atoms = new TextAtom[] { new(label, quad, TextOrigin.Native) };
            var mask = RecallMask.From(new(n, label, [quad], atoms, [0]), size)!;
            var row = new ReviewItem(n, ReviewKind.Mark, "下划线", "EXTRA NOTE", mask.Focus)
                { Quote = label, Quads = [quad], Mask = mask };
            rows.Add(i == 2 ? row with { Kind = ReviewKind.Ink, Highlighter = true, Strokes = 1 } : row);
        }
        // Exclude the unlocatable page even though it has visible text.
        doc.AddNewPage();
        rows.Add(new(6, ReviewKind.Comment, "批注", "UNSELECTED", new()));
        doc.GetCatalog().GetPdfObject().Put(PdfName.OpenAction, new PdfDictionary());
        var a = new PdfDictionary();
        a.Put(PdfName.Subtype, PdfName.Link);
        a.Put(PdfName.Rect, new PdfArray(new float[] { 35, 51, 110, 65 }));
        var action = new PdfDictionary();
        action.Put(PdfName.S, PdfName.URI);
        action.Put(PdfName.URI, new PdfString("https://example.invalid/"));
        a.Put(PdfName.A, action);
        doc.GetPage(1).GetPdfObject().Put(PdfName.Annots, new PdfArray { a });
        rows.Reverse();
        return new(rows);
    }

    private sealed class Signal(Action<int> report) : IProgress<ReviewHandout.Progress>
    {
        public void Report(ReviewHandout.Progress value) => report(value.CompletedSheets);
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("inkboard-recall-tests-");
        try
        {
            var path = Path.Combine(dir.FullName, "source.pdf");
            var target = Path.Combine(dir.FullName, "exercises.pdf");
            var set = Create(path);
            var before = File.ReadAllBytes(path);
            var state = new HandwritingDocumentState(path, []) { FileRevision = new(before, 6) };
            var steps = new List<int>();
            RecallWorkbook.Write(path, target, state, set, new Signal(steps.Add), default);
            TestAssert.True(steps.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }));
            var expected = File.ReadAllBytes(target);
            using (var pdf = new PdfDocument(new PdfReader(target)))
            {
                TestAssert.True(pdf.GetNumberOfPages() == 10 && !pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.OpenAction));
                for (var i = 1; i <= 10; i++)
                {
                    var n = (i - 1) % 5 + 1;
                    var page = pdf.GetPage(i);
                    var text = PdfTextExtractor.GetTextFromPage(page).Replace(" ", "");
                    TestAssert.True(text.Contains($"原第{n}页") && text.Contains(i <= 5 ? "核对答案" : "返回练习") &&
                        !text.Contains("PULSE") && !text.Contains("EXTRA"), text);
                    var links = page.GetAnnotations();
                    TestAssert.True(links.Count == 1 && links[0].GetPdfObject().Size() == 7 &&
                        links[0].GetPdfObject().GetAsArray(PdfName.Dest).GetAsDictionary(0).GetIndirectReference() ==
                        pdf.GetPage(i <= 5 ? i + 5 : i - 5).GetPdfObject().GetIndirectReference());
                }
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } output)
            {
                File.Copy(path, Path.Combine(output, "exercises-original.pdf"), true);
                File.Copy(target, Path.Combine(output, "exercises.pdf"), true);
            }
            int refused = 0;
            void Reject(Action operation)
            {
                try { operation(); }
                catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or OperationCanceledException)
                {
                    TestAssert.True(FileContent.Matches(target, expected) && FileContent.Matches(path, before) &&
                        Directory.GetFiles(dir.FullName).Length == 2);
                    refused++;
                    return;
                }
                throw new Exception("Unsafe practice export completed.");
            }
            Reject(() => RecallWorkbook.Write(path, path, state, set, null, default));
            Reject(() => RecallWorkbook.Write(path, target, state, new([]), null, default));
            using var stop = new CancellationTokenSource();
            Reject(() => RecallWorkbook.Write(path, target, state, set, new Signal(i => { if (i == 1) stop.Cancel(); }), stop.Token));
            var first = new RecallSet([set.Questions[^1]]);
            using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject(() => RecallWorkbook.Write(path, target, state, first, null, default));
            var changed = state with { FileRevision = new(before[..^1], 6) };
            Reject(() => RecallWorkbook.Write(path, target, changed, first, null, default));
            var atom = new TextAtom("x", TextQuad.FromRect(new Rect(3, 3, .15, 1)), TextOrigin.Native);
            var tiny = RecallMask.From(new(1, "x", [atom.Quad], [atom], [0]), new Size(510,337));
            TestAssert.True(tiny != null);
            var tooSmall = new RecallSet([first.Questions[0] with { Mask = tiny }]);
            Reject(() => RecallWorkbook.Write(path, target, state, tooSmall, null, default));
            TestAssert.True(refused == 6 && FileContent.Matches(path, before) && FileContent.Matches(target, expected));
            var newer = "newer version from a different writer"u8.ToArray();
            try
            {
                RecallWorkbook.Write(path, target, state, first,
                    new Signal(i => { if (i == 1) File.WriteAllBytes(target, newer); }), default);
                throw new Exception("Expected changed destination to be protected.");
            }
            catch (InvalidOperationException)
            {
                TestAssert.True(FileContent.Matches(target, newer) && FileContent.Matches(path, before) &&
                    Directory.GetFiles(dir.FullName).Length == 2);
            }
            Console.WriteLine("PASS WORKBOOK 5 cropped pages, rotation, units, oblique text, 10 direct links, header text only, six failures preserved both files, concurrent edit retained");
        }
        finally
        {
            if (dir.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) &&
                dir.Name.StartsWith("inkboard-recall-tests-", StringComparison.Ordinal))
                dir.Delete(true);
        }
    }
}
