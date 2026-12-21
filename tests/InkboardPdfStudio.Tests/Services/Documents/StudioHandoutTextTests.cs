using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Canvas.Parser;
using PdfSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioHandoutTextTests
{
    private static void Create(string path)
    {
        using var pdf = new PdfDocument(new PdfWriter(path));
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        foreach (var n in Enumerable.Range(1, 8))
        {
            var page = pdf.AddNewPage(new PdfSize(440, 340));
            if (n == 3) page.SetRotation(90);
            if (n == 4) page.SetRotation(180);
            if (n == 5) page.SetRotation(270);
            if (n == 6)
            {
                page.SetCropBox(new(40, 20, 360, 290));
                page.GetPdfObject().Put(PdfName.UserUnit, new PdfNumber(2));
            }
            if (n == 7) continue;
            var canvas = new PdfCanvas(page);
            void Print(string s, int x, int y, int mode = 0)
            {
                canvas.BeginText().SetFontAndSize(font, 18).SetTextRenderingMode(mode)
                    .MoveText(x, y).ShowText(s).EndText();
            }
            Print(n == 2 ? "UNSELECTED PAGE" : $"Chapter {n} Data", 70, 260);
            Print("INVISIBLE LABEL", 70, 227, 3);
            if (n == 1) Print("COVERED BY SHAPE", 70, 165);
            if (n == 6) Print("OUTSIDE", 65, 8);
            if (n == 4) Print("Wide MEM iii 110011 PDF", 70, 135);
            if (n == 8)
            {
                var annotation = new PdfDictionary();
                annotation.Put(PdfName.Type, PdfName.Annot);
                annotation.Put(PdfName.Subtype, PdfName.Redact);
                annotation.Put(PdfName.Rect, new PdfArray(new double[] { 68, 253, 230, 280 }));
                annotation.MakeIndirect(pdf);
                page.GetPdfObject().Put(PdfName.Annots, new PdfArray { annotation });
            }
        }
    }

    private static TextLine Line(string value, double y, double confidence = 1, bool corrected = false) =>
        new(value.Select((ch, i) => new TextAtom(ch.ToString(), TextQuad.FromRect(new(40 + 13 * i, y, 13, 16)),
            TextOrigin.Recognized, confidence) { Corrected = corrected }).ToArray());

    internal static TextLine MixedReverse()
    {
        double left = 60;
        var atoms = new List<TextAtom>();
        foreach (var ch in "繁體 WiFi 版本 2")
        {
            int width = ch >= 128 ? 17 : ch is ' ' or 'i' ? 5 : ch == 'W' ? 16 : 10;
            atoms.Add(new(ch.ToString(), TextQuad.FromRect(new(left, 50, width, 18)), TextOrigin.Recognized));
            left += width;
        }
        return new TextLine(atoms).Map(p => new Point(440 - p.X, 340 - p.Y));
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("handout-search-");
        var path = Path.Combine(dir.FullName, "original.pdf");
        var target = Path.Combine(dir.FullName, "study.pdf");
        try
        {
            Create(path);
            var original = File.ReadAllBytes(path);
            var state = new HandwritingDocumentState(path, [], Shapes:
                [new(1, 60, 148, 260, 40, FillColor: System.Windows.Media.Colors.Black)])
                { FileRevision = new(original, 8) };
            var shape = new PageCoordinates(0, 0, 440, 340, 0);
            var ocr = new Dictionary<int, RecognizedPage>
            {
                [7] = new(shape, [Line("简体與繁體 PDF", 36),
                    Line("繁體 文字 42", 90).Map(p => new Point(440 - p.X, 340 - p.Y)), MixedReverse(), Line("EXCLUDED", 80) with { Excluded = true },
                    Line("UNCERTAIN", 111, .35), Line("校對", 142, .4, true), Line("UNSUPPORTED\uFFFD", 175)], [], true, 0),
                [2] = new(shape, [Line("WRONG PAGE", 85)], [], true, 0)
            };
            ReviewSelection Selection(int[] pages) => new(pages.Select(n =>
                new ReviewItem(n, ReviewKind.Comment, "批注", "UNSELECTED COMMENT", new(.2, .5))).ToArray(), true, false);
            ReviewHandout.Result Write(int[] pages, bool search, CancellationToken token = default) =>
                ReviewHandout.Write(path, target, state, Selection(pages), false, null, token, search ? ocr : null);
            void Keep(string sample, string file)
            {
                if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                    File.Copy(file, Path.Combine(folder, "handout-search-" + sample + ".pdf"), true);
            }
            int[] selected = [1, 3, 4, 5, 6, 7];
            Keep("source", path);
            Write(selected, false);
            Keep("plain", target);
            var result = Write(selected, true);
            Console.WriteLine($"HANDOUT search selected={result.Pages} searchable={result.Searchable} skipped={result.SkippedLines}");
            TestAssert.True(result is { Pages: 6, Searchable: 6, Summary: 0, SkippedLines: >= 3 });
            using (var pdf = new PdfDocument(new PdfReader(target)))
            {
                for (var i = 0; i < selected.Length; i++)
                {
                    var page = pdf.GetPage(i + 1);
                    var index = PdfPageAnalysis.Read(page, default);
                    var value = string.Concat(index.Lines.Select(l => l.Text)).Replace(" ", "");
                    var expected = selected[i] == 7 ? "简体與繁體PDF校對繁體文字42繁體WiFi版本2" : $"Chapter{selected[i]}Data";
                    if (selected[i] == 4) expected += "WideMEMiii110011PDF";
                    if (selected[i] == 7)
                    {
                        var mixed = index.Lines.Single(x => x.Text.Contains("WiFi"));
                        Console.WriteLine($"HANDOUT REOPEN measured origin={mixed.Atoms[0].Quad.Center}, width={mixed.Atoms[0].Quad.Width:F2}, height={mixed.Atoms[0].Quad.Height:F2}");
                        var expectedQuad = MixedReverse().Atoms[0].Quad;
                        TestAssert.True((mixed.Atoms[0].Quad.Center - expectedQuad.Center).Length < 1 &&
                            Math.Abs(mixed.Atoms[0].Quad.Height - expectedQuad.Height) < 1,
                            "Inkboard selection has drifted on re-open.");
                    }
                    TestAssert.True(value == expected && index.Lines.SelectMany(l => l.Atoms)
                        .All(a => a.Origin == TextOrigin.EmbeddedOcr), $"Unexpected search layer on sheet {i+1}: {value}");
                }
            }
            Keep("mixed", target);
            var again = Path.Combine(dir.FullName, "again.pdf");
            try
            {
                var next = new HandwritingDocumentState(target, []) { FileRevision = new(File.ReadAllBytes(target), 6) };
                var twice = ReviewHandout.Write(target, again, next, Selection([1, 2, 3, 4, 5, 6]), false, null, default,
                    new Dictionary<int, RecognizedPage>());
                TestAssert.True(twice.Searchable == 6 && twice.SkippedLines == 0,
                    $"Re-export lost hidden rows: searchable={twice.Searchable}, skipped={twice.SkippedLines}");
                using var previous = new PdfDocument(new PdfReader(target));
                using var reopened = new PdfDocument(new PdfReader(again));
                for (var sheet = 1; sheet <= 6; sheet++)
                {
                    static string[] Rows(PdfPage p) => PdfPageAnalysis.Read(p, default).Lines.Select(l => l.Text).ToArray();
                    TestAssert.True(Rows(previous.GetPage(sheet)).SequenceEqual(Rows(reopened.GetPage(sheet))),
                        $"Read order changed after exporting sheet {sheet} again.");
                }
                Keep("again", again);
            }
            finally { File.Delete(again); }
            var saved = File.ReadAllBytes(target);
            void Refuse(int n, string cause)
            {
                try { Write([n], true); throw new Exception("Expected rejection: " + cause); }
                catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains(cause), ex.Message); }
                TestAssert.True(FileContent.Matches(target, saved));
            }
            Refuse(8, "密文");
            ocr[7] = ocr[7] with { Space = shape with { Rotation = 90 } };
            Refuse(7, "方向");
            ocr.Clear();
            Refuse(7, "没有可用正文");
            TestAssert.True(FileContent.Matches(path, original));
            Console.WriteLine("PASS HANDOUT text three rotations, crop and UserUnit, opt-in, skipped rows, confirmed corrections, hidden label, opaque shape, no text, redaction and stale OCR refused");
        }
        finally
        {
            File.Delete(target);
            File.Delete(path);
            dir.Delete();
        }
    }
}
