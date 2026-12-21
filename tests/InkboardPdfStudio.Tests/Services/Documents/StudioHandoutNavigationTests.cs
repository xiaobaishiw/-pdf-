using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioHandoutNavigationTests
{
    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("inkboard-appendix-links-");
        try
        {
            var original = Path.Combine(dir.FullName, "source.pdf");
            StudioLinkTests.Create(original);
            var target = Path.Combine(dir.FullName, "handout.pdf");
            var data = File.ReadAllBytes(original);
            var state = new HandwritingDocumentState(original, []) { FileRevision = new(data, 14) };
            var text = string.Join('\n', Enumerable.Range(1, 104)
                .Select(i => $"ROW-{i:D3}  Instruction selection  复习題目"));
            var selection = new ReviewSelection(
            [
                new(13, ReviewKind.Ink, "手写笔迹", "", new Point(), Strokes: 3),
                new(6, ReviewKind.Comment, "文字批注", text, new Point()),
                new(2, ReviewKind.Mark, "高亮", "Example two", new Point()),
                new(1, ReviewKind.Comment, "文字批注", "Review one", new Point()),
                new(6, ReviewKind.Comment, "文字批注", "End of part six", new Point())
            ], true, false);
            var result = ReviewHandout.Write(original, target, state, selection, true, null, default);
            TestAssert.True(result.Pages == 4 && result.Summary >= 3 && result.Searchable == 0);
            var saved = File.ReadAllBytes(target);
            var check = CommercialPdfEngine.OpenSnapshot(target, saved);
            var links = check.PageLayouts.Skip(4).SelectMany(p => p.Links).ToArray();
            var destinations = links.Select(l => l.Target.Page).ToArray();
            TestAssert.True(destinations.Length == result.Summary + 3 &&
                destinations.SequenceEqual(new[]{1,2}.Concat(Enumerable.Repeat(3, result.Summary)).Append(4)),
                string.Join(",", destinations));
            using (var reader = new PdfDocument(new PdfReader(target)))
            {
                TestAssert.True(!reader.GetReader().HasRebuiltXref() && reader.GetNumberOfPages() == 4 + result.Summary);
                for (var i=1; i<=4; i++)
                    TestAssert.True(!reader.GetPage(i).GetPdfObject().ContainsKey(PdfName.Annots));
                var appendix = string.Join('\n', Enumerable.Range(5, result.Summary)
                    .Select(n => PdfTextExtractor.GetTextFromPage(reader.GetPage(n))));
                foreach (var i in Enumerable.Range(1,104))
                    TestAssert.True(appendix.Split($"ROW-{i:D3}").Length == 2, $"Row {i} lost or repeated");
                TestAssert.True(appendix.Contains("End of part six") && appendix.Contains("续"));
            }
            TestAssert.True(FileContent.Matches(original,data));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                File.Copy(target, Path.Combine(folder, "handout-links-long.pdf"), true);
            Console.WriteLine($"PASS APPENDIX 1,2,6,13 links {string.Join(",", destinations)} pages {result.Summary} repeated headers, no imported annotations, 104 rows preserved");

            // Run the actual transaction with intentionally damaged pending output.
            // Neither the existing destination nor the input can be changed.
            void Reject(Action<PdfPage, PdfDictionary> damage)
            {
                var navigation = new HandoutNavigation();
                try
                {
                    ExportFile.WriteStream(original, target, ".pdf", output =>
                    {
                        using var writer = new PdfWriter(output);
                        writer.SetCloseStream(false);
                        using var file = new PdfDocument(writer);
                        navigation.Register(7, file.AddNewPage());
                        navigation.Register(9, file.AddNewPage());
                        var page = file.AddNewPage();
                        navigation.Link(page, 7, 44, 680, 507, 27);
                        navigation.Link(page, 9, 44, 620, 507, 27);
                        navigation.Complete(2, 1);
                        damage(page, page.GetPdfObject().GetAsArray(PdfName.Annots).GetAsDictionary(0));
                    }, candidate =>
                    {
                        using var copy = new PdfDocument(new PdfReader(candidate));
                        navigation.Check(copy.GetPage(3), 3);
                    }, default);
                    throw new InvalidOperationException("Unexpected link accepted");
                }
                catch (InvalidDataException ex) when (ex.Message.Contains("链接校验")) { }
                TestAssert.True(FileContent.Matches(target,saved) && FileContent.Matches(original,data));
                TestAssert.True(!Directory.EnumerateFiles(dir.FullName, ".inkboard-*.tmp").Any());
            }
            Reject((p,_) => p.GetPdfObject().Remove(PdfName.Annots));
            Reject((p,l) => l.GetAsArray(PdfName.Dest).Set(0, p.GetDocument().GetPage(2).GetPdfObject()));
            Reject((_,l) => l.GetAsArray(PdfName.Dest).Set(1, PdfName.XYZ));
            Reject((_,l) => l.GetAsArray(PdfName.Rect).Set(0, new PdfNumber(0)));
            Reject((_,l) => l.GetAsArray(PdfName.Border).Set(2, new PdfNumber(2)));
            Reject((_,l) => l.Put(PdfName.Subtype, PdfName.Text));
            Reject((_,l) => l.Put(PdfName.Contents, new PdfString("Other")));
            Reject((_,l) => l.Put(PdfName.A, new PdfDictionary()));
            Reject((_,l) => { l.Remove(PdfName.P); l.Put(PdfName.AA, new PdfDictionary()); });
            Console.WriteLine("PASS APPENDIX rejected 9 unexpected link changes, prior target and source intact");
        }
        finally { dir.Delete(true); }
    }
}
