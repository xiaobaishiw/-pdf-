using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.ViewModels;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioHandoutTests
{
    private static void UnsavedContent(string path, string copy)
    {
        StudioTextTests.CreateDocument(path);
        var before = File.ReadAllBytes(path);
        var vm = StudioReopenTests.Create(new());
        vm.OpenDocument(path);
        vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        var row = vm.EditBlocks.Single(b => b.TextBox?.Text == "Inkboard PDF Studio");
        TestAssert.True(vm.SelectEditBlock(row));
        vm.SetDraftPosition(new(48, 50, 355, 34));
        vm.UpdateDraft("Revision 中文 2026", vm.BoxDraft!.Style with { Size = 18, Family = "Arial" });
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult());
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.FinishEditing();

        var pixels = Enumerable.Range(0, 96 * 54).SelectMany(_ => new byte[] { 216, 32, 205, 255 }).ToArray();
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(96, 54, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, pixels, 96 * 4);
        bitmap.Freeze();
        var image = new ImageAnnotationViewModel(1, 324, 495, 160, 90, "synthetic-test");
        image.SetImageForDisplaySize(bitmap, 160, 90);
        vm.CurrentPageImageAnnotations.Add(image);
        StudioReviewItemsTests.AddComment(vm, "visible only in appendix");
        var browser = new EditorViewModel.ReviewBrowser(vm);
        var all = browser.ReadAsync(default).GetAwaiter().GetResult()!;
        var choice = new ReviewSelection(all.Items.Where(i => i.Kind == ReviewKind.Comment).ToArray(), true, false);
        TestAssert.True(vm.ExportHandoutAsync(choice, browser, copy, false).GetAwaiter().GetResult(), vm.RecognitionMessage);
        TestAssert.True(vm.HasUnsavedChanges && FileContent.Matches(path, before));
        using var pdf = new PdfDocument(new PdfReader(copy));
        TestAssert.True(pdf.GetNumberOfPages() == 1 && pdf.GetPage(1).GetAnnotations().Count == 0 &&
            PdfTextExtractor.GetTextFromPage(pdf.GetPage(1)) == "");
        var withSearch = Path.ChangeExtension(copy, "search.pdf");
        TestAssert.True(vm.ExportHandoutAsync(choice, browser, withSearch, false, searchable: true)
            .GetAwaiter().GetResult(), vm.RecognitionMessage);
        using var searchable = new PdfDocument(new PdfReader(withSearch));
        var text = PdfTextExtractor.GetTextFromPage(searchable.GetPage(1)).Replace(" ", "");
        TestAssert.True(text.Contains("Revision中文2026") && !text.Contains("InkboardPDFStudio") &&
            !text.Contains("visibleonlyinappendix") && FileContent.Matches(path, before) && vm.HasUnsavedChanges, text);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } outDir)
            File.Copy(withSearch, Path.Combine(outDir, "handout-search-unsaved.pdf"), true);
        Console.WriteLine("PASS HANDOUT changed title and inserted image, comments select sheet, optional notes absent, only the new title searchable");
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-handout-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        try
        {
            string FileIn(string file) => Path.Combine(temp.FullName, file);
            var path = FileIn("lectures.pdf");
            var copy = FileIn("handout.pdf");
            var plain = FileIn("ink.pdf");
            StudioContentsTests.MakeContents(path);
            void Keep(string file, string name)
            {
                if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                    File.Copy(file, Path.Combine(folder, "handout-" + name + ".pdf"), true);
            }
            Keep(path, "original");
            UnsavedContent(FileIn("unsaved.pdf"), FileIn("unsaved-result.pdf"));
            Keep(FileIn("unsaved-result.pdf"), "unsaved");
            var ocr = new StudioAreaSelectionTests.CountingOcr();
            var vm = StudioReopenTests.Create(ocr);
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            void Visit(int page)
            {
                vm.SelectPage(page);
                vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            }
            Visit(1);
            StudioReviewItemsTests.AddInk(vm, y: 188);
            Visit(2);
            StudioReviewItemsTests.AddComment(vm, "UNSELECTED PRIVATE NOTE");
            vm.SaveDocument();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            Visit(1);
            vm.BeginHistoryTransaction();
            vm.CurrentPageInkStrokes.Clear();
            vm.MarkCurrentPageInkEdited();
            vm.EndHistoryTransaction();
            foreach (var page in new[] { 1, 6, 13 })
            {
                Visit(page);
                StudioReviewItemsTests.AddInk(vm, y: 365);
                Console.WriteLine($"HANDOUT original={page} layout={vm.CurrentPageLayoutWidth:F1}x{vm.CurrentPageLayoutHeight:F1}");
            }
            TestAssert.True(vm.AddShapeAnnotation(new Rect(148 * vm.PageScale, 388 * vm.PageScale, 90 * vm.PageScale, 45 * vm.PageScale)) != null);
            StudioReviewItemsTests.AddComment(vm, "請複習 Cache 設計。花时间比较不同的替换策略。");
            var original = File.ReadAllBytes(path);
            var stamp = File.GetLastWriteTimeUtc(path);
            var browser = new EditorViewModel.ReviewBrowser(vm);
            var all = browser.ReadAsync(default).GetAwaiter().GetResult()!;
            var rows = all.Items.Where(r => r.PageNumber != 2).ToArray();
            TestAssert.True(!all.Items.Any(x => x.IsArea));
            var practice = new EditorViewModel.ReviewBrowser(vm, includeAreaCandidates: true);
            var withBox = practice.ReadAsync(default).GetAwaiter().GetResult()!;
            TestAssert.True(withBox.Items.Count == all.Items.Count + 1 &&
                withBox.Items.Single(x => x.IsArea) is { PageNumber: 13, Quote.Length: 0 });
            var choice = new ReviewSelection(rows, true, false);
            TestAssert.True(choice.Pages.SequenceEqual([1, 6, 13]) && choice.Items.Length == 4);
            bool Export(string target, ReviewSelection selection, bool notes, CancellationToken ct = default) =>
                vm.ExportHandoutAsync(selection, browser, target, notes, ct).GetAwaiter().GetResult();
            TestAssert.True(!Export(path, choice, true) && !Export(FileIn("bad.md"), choice, false));
            TestAssert.True(!Export(copy, choice, true, new CancellationToken(true)));
            TestAssert.True(Export(copy, choice, true), vm.RecognitionMessage);
            Keep(copy, "with-notes");
            using (var pdf = new PdfDocument(new PdfReader(copy)))
            {
                TestAssert.True(pdf.GetNumberOfPages() == 4 && !pdf.GetReader().HasRebuiltXref());
                for (int n = 1; n <= 3; n++)
                    TestAssert.True(PdfTextExtractor.GetTextFromPage(pdf.GetPage(n)).Length == 0 &&
                        pdf.GetPage(n).GetAnnotations().Count == 0 && pdf.GetPage(n).GetRotation() == 0);
                var text = PdfTextExtractor.GetTextFromPage(pdf.GetPage(4));
                TestAssert.True(text.Contains("Cache") && text.Contains("設計") && !text.Contains("PRIVATE NOTE"), text);
            }
            var doc = CommercialPdfEngine.OpenSnapshot(copy, File.ReadAllBytes(copy));
            var outline = DocumentContents.Read(doc, default).Entries;
            TestAssert.True(outline.Select(x => x.PageNumber).SequenceEqual([1, 2, 3, 4]) &&
                outline[1].Title.Contains("6") && outline[2].Title.Contains("13") && outline[3].Title == "重点摘录");
            var before = File.ReadAllBytes(copy);
            using (var occupied = File.OpenRead(copy)) TestAssert.True(!Export(copy, choice, false));
            TestAssert.True(FileContent.Matches(copy, before));
            var one = new ReviewSelection(rows.Where(r => r.PageNumber == 6).ToArray(), true, false);
            TestAssert.True(Export(plain, one, false), vm.RecognitionMessage);
            Keep(plain, "plain");
            using (var pdf = new PdfDocument(new PdfReader(plain)))
            {
                TestAssert.True(pdf.GetNumberOfPages() == 1 && pdf.GetPage(1).GetPageSize().GetWidth() == 800);
            }
            TestAssert.True(FileContent.Matches(path, original) && File.GetLastWriteTimeUtc(path) == stamp &&
                vm.CurrentPageNumber == 13 && vm.HasUnsavedChanges && ocr.Calls == 0);
            TestAssert.True(vm.Undo() && !Export(plain, one, false) && vm.Redo());
            TestAssert.True(!Directory.EnumerateFiles(temp.FullName, ".inkboard-*.tmp").Any());
            Console.WriteLine("PASS HANDOUT selected 3 of 14, cropped and rotated, ink updated, optional visible CJK notes, bookmarks, no attachments, locked target and preserved source");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", old);
            temp.Delete(true);
        }
    }
}
