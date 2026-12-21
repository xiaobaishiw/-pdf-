using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioExclusionTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-exclude-");
        var previous = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "records"));
        try
        {
            var path = Path.Combine(temp.FullName, "diagram.pdf");
            StudioTextTests.CreateDocument(path);
            var original = File.ReadAllBytes(path);
            var engine = new StudioAreaSelectionTests.CountingOcr { Confidence = .52 };
            var editor = StudioReopenTests.Create(engine);
            editor.OpenDocument(path);
            editor.ActiveOcrCache.GetAwaiter().GetResult();
            void Read(Rect? area = null, bool force = false)
            {
                editor.StartRecognition([1], force, area);
                editor.ActiveRecognition.GetAwaiter().GetResult();
                editor.ActiveOcrCache.GetAwaiter().GetResult();
            }
            PageTextIndex Page() => editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            string Visible() => string.Join("|", Page().Lines.Where(l => l.HasOcr).Select(l => l.Text));
            bool Exclude() => editor.ExcludeOcrSelection(editor.ActiveTextRange!);
            var left = new Rect(39, 208, 40, 29);
            var middle = new Rect(79, 208, 40, 29);
            var row = new Rect(36, 202, 130, 44);
            Read();
            TestAssert.Equal("离线识别中文", Visible());
            Read(new Rect(20, 25, 360, 65));
            TestAssert.True(editor.SelectedText == "Inkboard PDF Studio" && !Exclude());
            Read(left);
            var stale = editor.ActiveTextRange!;
            Read(middle);
            TestAssert.True(!editor.ExcludeOcrSelection(stale));
            TestAssert.True(editor.SelectedText == "识别" && Exclude());
            TestAssert.Equal("离线|中文", Visible());
            TestAssert.True(!editor.HasUnsavedChanges && !editor.HasTextRange);
            TestAssert.True(editor.FindTextAsync("识别").GetAwaiter().GetResult() == null);
            TestAssert.True(editor.FindTextAsync("中文").GetAwaiter().GetResult() != null);
            Read(middle);
            TestAssert.True(!editor.HasTextRange && engine.Calls == 1);
            TestAssert.True(editor.Undo() && Visible() == "离线识别中文");
            TestAssert.True(editor.Redo() && Visible() == "离线|中文");
            TestAssert.True(editor.Undo() && Visible() == "离线识别中文");
            Read(left);
            TestAssert.True(Exclude() && Visible() == "识别中文");
            TestAssert.True(editor.SetRememberOcrAsync(true).GetAwaiter().GetResult());
            StudioOcrCacheTests.CheckSeparateProcess(temp.FullName, "diagram.pdf", "识别中文");
            var export = Path.Combine(temp.FullName, "export.pdf");
            TestAssert.True(editor.ExportSearchableAsync(export).GetAwaiter().GetResult(), editor.RecognitionMessage);
            using (var pdf = new PdfDocument(new PdfReader(export)))
            {
                var text = string.Join("", PdfPageAnalysis.Read(pdf.GetPage(1), default).Lines.Select(l => l.Text));
                TestAssert.True(text.Contains("识别中文") && !text.Contains("离线") && text.Contains("Inkboard"), text);
            }
            Read(row);
            TestAssert.True(Exclude() && !editor.HasAdditionalText(1) && editor.HasPageRecognition(1));
            editor.ActiveOcrCache.GetAwaiter().GetResult();
            editor.OpenDocument(path);
            editor.ActiveOcrCache.GetAwaiter().GetResult();
            var count = engine.Calls;
            Read(row);
            TestAssert.True(!editor.HasTextRange && editor.RememberOcrResults && !editor.HasAdditionalText(1));
            // Export may have recognized other pages. They must be offered
            // for review independently of page one's exclusion.
            var review = editor.BeginReview()!;
            var countOthers = 0;
            while (review.NextAsync(default).GetAwaiter().GetResult() is { } next)
            {
                TestAssert.True(next.PageNumber != 1, "Excluded line returned after reopening");
                countOthers++;
            }
            TestAssert.True(countOthers > 0);
            editor.SelectPage(1);
            TestAssert.Equal(count, engine.Calls);
            Read(middle, force: true);
            TestAssert.Equal("识别", Visible());
            Read(force: true);
            TestAssert.Equal("离线识别中文", Visible());
            TestAssert.True(!editor.HasUnsavedChanges && original.SequenceEqual(File.ReadAllBytes(path)));
            editor.ClearRecognition();
            editor.ActiveOcrCache.GetAwaiter().GetResult();
            Console.WriteLine("EXCLUDE partial row, stale/native guard, cache in new process, search, export, empty page and forced refresh passed");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", previous);
            temp.Delete(true);
        }
    }
}
