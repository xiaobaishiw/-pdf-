using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioAnswerPaperTests
{
    internal static void Run()
    {
        TestAssert.True(EditorViewModel.ParsePageRange("３－５、1， 4至6, 8—8, １", 8)
            .SequenceEqual(new[] { 1, 3, 4, 5, 6, 8 }));
        TestAssert.True(EditorViewModel.ParsePageRange("2147483647", int.MaxValue).Single() == int.MaxValue);
        TestAssert.Equal(1, EditorViewModel.ParsePageIntervals("1-10000000", 10000000).Length);
        foreach (var bad in new[] { "", "4-", "-3", "1,0", "6-4", "2,8", "1，", "1-2-3", "两页", "999999999999" })
        {
            try
            {
                EditorViewModel.ParsePageRange(bad, 7);
                throw new InvalidOperationException("Unexpected valid range " + bad);
            }
            catch (FormatException) { }
        }
        Console.WriteLine("PASS REVIEW PAGES membership, full-width input, overlap, boundary and 10 invalid ranges");
        var dir = Directory.CreateTempSubdirectory("inkboard-answer-");
        try
        {
            var source = Path.Combine(dir.FullName, "lesson.pdf");
            var target = Path.Combine(dir.FullName, "A4.pdf");
            var set = StudioRecallWorkbookTests.Create(source);
            var original = File.ReadAllBytes(source);
            var state = new HandwritingDocumentState(source, []) { FileRevision = new(original, 6) };
            RecallWorkbook.Write(source, target, state, set, null, default, ruled: true);
            using (var pdf = new PdfDocument(new PdfReader(target)))
            {
                TestAssert.Equal(10, pdf.GetNumberOfPages());
                TestAssert.True(!pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.AcroForm));
                for (var i = 1; i <= 10; i++)
                {
                    var page = pdf.GetPage(i);
                    var paper = page.GetPageSize();
                    var text = PdfTextExtractor.GetTextFromPage(page);
                    var n = i <= 5 ? i + 5 : i - 5;
                    TestAssert.True(paper.GetWidth() == 595 && paper.GetHeight() == 842 && page.GetRotation() == 0);
                    TestAssert.True(!text.Contains("PULSE") && !text.Contains("NOTE") &&
                        (i <= 5 ? text.Contains("作答区") && !text.Contains("订正") :
                            text.Contains("订正与笔记") && text.Contains("再看") && text.Contains("记住了")), text);
                    var link = page.GetAnnotations().Single().GetPdfObject();
                    TestAssert.True(link.GetAsArray(PdfName.Dest).GetAsDictionary(0).GetIndirectReference() ==
                        pdf.GetPage(n).GetPdfObject().GetIndirectReference());
                }
            }
            TestAssert.True(FileContent.Matches(source, original));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } outputs)
                File.Copy(target, Path.Combine(outputs, "a4-angles.pdf"), true);
            Console.WriteLine("PASS PAPER five cropped pairs, 595 x 842, ten links, practice and correction rules, no fields or answer text");
            foreach (var ruled in new[] { false, true })
            {
                RecallWorkbook.Write(source,target,state,set,null,default,ruled,questionsOnly:true);
                using var solo = new PdfDocument(new PdfReader(target));
                TestAssert.Equal(5,solo.GetNumberOfPages());
                var catalog = solo.GetCatalog().GetPdfObject();
                TestAssert.True(!catalog.ContainsKey(PdfName.AF) && !catalog.ContainsKey(PdfName.AcroForm) &&
                    !catalog.ContainsKey(PdfName.OpenAction) && !catalog.ContainsKey(PdfName.Names));
                int images = 0;
                for (var j = 1; j < solo.GetNumberOfPdfObjects(); j++)
                    if (solo.GetPdfObject(j) is PdfStream stream && PdfName.Image.Equals(stream.GetAsName(PdfName.Subtype)))
                        images++;
                TestAssert.Equal(5,images);
                for (var n = 1; n <= 5; n++)
                {
                    var page = solo.GetPage(n);
                    var text = PdfTextExtractor.GetTextFromPage(page);
                    TestAssert.True(page.GetAnnotations().Count == 0 && text.Contains("日期") &&
                        text.Contains("遮字练习") && text.Contains("作答区") == ruled &&
                        !text.Contains("核对答案") && !text.Contains("对照原文") && !text.Contains("订正") &&
                        !text.Contains("PULSE") && !text.Contains("NOTE"),text);
                }
                TestAssert.True(FileContent.Matches(source,original));
                if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dirOut)
                    File.Copy(target,Path.Combine(dirOut,ruled ? "questions-angles-a4.pdf" : "questions-angles.pdf"),true);
            }
            var prior = File.ReadAllBytes(target);
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try
            {
                RecallWorkbook.Write(source,target,state,set,null,cancel.Token,questionsOnly:true);
                throw new InvalidOperationException("Unexpected questions PDF after cancel.");
            }
            catch (OperationCanceledException) { }
            TestAssert.True(FileContent.Matches(target,prior) && FileContent.Matches(source,original));
            Console.WriteLine("PASS QUESTIONS five pages twice, five images in each document, no missing targets, original and existing output retained");
        }
        finally
        {
            if (dir.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) &&
                dir.Name.StartsWith("inkboard-answer-", StringComparison.Ordinal))
                dir.Delete(true);
        }
    }
}
