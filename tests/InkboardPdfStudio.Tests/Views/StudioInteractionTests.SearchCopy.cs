using System.ComponentModel;
using PDFtoImage;
using SkiaSharp;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseSearchCopy(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var before = File.ReadAllBytes(path);
        var copy = Path.ChangeExtension(path, "searchable.pdf");
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        var split = Find<RecognitionOptions>(layout).Single(c => c.IsVisible);
        var parent = split.SearchExport;
        var ready = split.ExportReady;
        var all = parent.Items.OfType<MenuItem>().Single(i => i.Tag as string == "export");
        async Task Open()
        {
            await InvokeButton(split, "识别范围和导出");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.True(split.Options.IsOpen && parent.IsEnabled);
            parent.IsSubmenuOpen = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.True(all.IsEnabled && split.CopyScope.Header.ToString()!.Contains("全部 2 页"));
        }
        void Close()
        {
            parent.IsSubmenuOpen = false;
            split.Options.IsOpen = false;
        }
        async Task<bool> Click(MenuItem item)
        {
            await Open();
            TestAssert.True(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
            Close();
            return await vm.ActiveExport;
        }
        await Open();
        TestAssert.True(!ready.IsEnabled);
        Close();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        TestAssert.True(vm.PagesWithOcrText == 1 && !vm.HasPageRecognition(2));
        StudioReviewItemsTests.AddInk(vm, y: 330);
        StudioReviewItemsTests.AddComment(vm, "核对已有内容");
        foreach (var theme in new[] { AppThemeMode.Dark, AppThemeMode.Light })
        {
            ThemeManager.Shared.SetMode(theme);
            await Settle();
            await Open();
            try
            {
                TestAssert.True(ready.IsEnabled && ready.InputGestureText == "1 页");
                var popup = (Popup)parent.Template.FindName("PART_Popup", parent);
                var sub = (Border)popup.Child;
                TestAssert.True(popup.IsOpen && sub.IsVisible);
                TestAssert.Equal(ThemeColor("AppSurfaceElevatedBrush"), ((SolidColorBrush)sub.Background).Color);
                TestAssert.Equal(ThemeColor("AppTextBrush"), ((SolidColorBrush)ready.Foreground).Color);
                Capture(sub, "search-export-" + theme);
            }
            finally { Close(); }
        }
        var blob = "do not overwrite"u8.ToArray();
        File.WriteAllBytes(copy, blob);
        int dialogs = 0;
        bool whole = false;
        vm.ShowExportDialog = d =>
        {
            TestAssert.True(d.Title.Contains(whole ? "识别全部后导出" : "已有识别结果") &&
                d.Title.Contains("保留全部 2 页") && d.FileName.EndsWith("可搜索.pdf") && d.OverwritePrompt);
            d.FileName = copy;
            return ++dialogs > 1;
        };
        TestAssert.True(!await Click(ready) && dialogs == 1 && FileContent.Matches(copy, blob));
        bool cancelled = false;
        void Cancel(object? sender, PropertyChangedEventArgs e)
        {
            if (cancelled || !vm.IsExporting || e.PropertyName != nameof(vm.WorkspaceMessage) ||
                !vm.WorkspaceMessage.Contains("原第 1 页")) return;
            cancelled = true;
            vm.CancelExport();
        }
        vm.PropertyChanged += Cancel;
        try { TestAssert.True(!await Click(ready) && cancelled && FileContent.Matches(copy, blob)); }
        finally { vm.PropertyChanged -= Cancel; }
        TestAssert.True(await Click(ready), vm.RecognitionMessage);
        TestAssert.True(vm.ActiveRecognition == job && !vm.HasPageRecognition(2));
        TestAssert.True(vm.RecognitionMessage.Contains("2 页副本") && vm.RecognitionMessage.Contains("1 页加入"));
        async Task Check(bool complete)
        {
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                File.Copy(copy, Path.Combine(folder, complete ? "search-all.pdf" : "search-first.pdf"), true);
            var read = new EditorViewModel();
            read.OpenDocument(copy);
            await read.ActiveOcrCache;
            await read.EnsureCurrentPagePreviewLoadedAsync();
            TestAssert.True(read.TotalPages == 2 && read.CurrentPageInkStrokes.Count == 1);
            var first = await read.ReadTextPageAsync(1);
            var second = await read.ReadTextPageAsync(2);
            string s = string.Concat(first!.Lines.Select(l => l.Text)).Replace(" ", "");
            string p2 = string.Concat(second!.Lines.Select(l => l.Text)).Replace(" ", "");
            TestAssert.True(s.Contains("离线识别中文") && s.Contains("繁體中文圖片資訊") &&
                s.Contains("Offlineimage2026") && s.Split("InkboardPDFStudio").Length == 2, s);
            TestAssert.True(complete ? p2.Contains("HELLOWORLD") : p2.Length == 0, p2);
            var state = PdfHandwritingPersistenceService.ReadSnapshot(copy, File.ReadAllBytes(copy));
            TestAssert.True(state.Comments?.Single().Text == "核对已有内容");
            TestAssert.True(vm.DocumentPath == path && vm.HasUnsavedChanges &&
                !vm.IsOcrBusy && !vm.IsExporting && FileContent.Matches(path, before));
        }
        await Check(false);
        whole = true;
        TestAssert.True(await Click(all), vm.RecognitionMessage);
        TestAssert.True(vm.PagesWithOcrText == 2 && dialogs == 4 && vm.ActiveRecognition != job);
        await Check(true);
        TestAssert.True(vm.Undo() && vm.Redo() && vm.HasUnsavedChanges);
        var keep = File.ReadAllBytes(copy);
        vm.ShowExportDialog = d =>
        {
            d.FileName = copy;
            vm.ClearRecognition();
            return true;
        };
        TestAssert.True(!await Click(ready) && FileContent.Matches(copy, keep) && vm.PagesWithOcrText == 0);
        Console.WriteLine("PASS SEARCH COPY WPF light, dark, both menu actions, cancellation in picker and mid-export, OCR reuse, real neural OCR, ink, comment, stale inputs");
    }

    private static async Task ExerciseSearchCopyReference(Window window, EditorLayout layout, EditorViewModel vm, string home)
    {
        var source = Environment.GetEnvironmentVariable("INKBOARD_TEST_PDF")!;
        var expected = Environment.GetEnvironmentVariable("INKBOARD_TEST_STROKES")!.Split(',').Select(int.Parse).ToArray();
        var subset = Environment.GetEnvironmentVariable("INKBOARD_TEST_COPY_PAGES");
        var available = !string.IsNullOrEmpty(subset);
        var input = Path.Combine(home, "input.pdf");
        var output = Path.Combine(home, "output.pdf");
        File.Copy(source, input);
        var original = PdfFileTransaction.Hash(source);
        vm.OpenDocument(input);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        if (available)
        {
            vm.StartRecognition(subset!.Split(',').Select(int.Parse));
            await vm.ActiveRecognition;
        }
        await Settle();
        var job = vm.ActiveRecognition;
        var split = Find<RecognitionOptions>(layout).Single(c => c.IsVisible);
        var parent = split.SearchExport;
        vm.ShowExportDialog = dialog => { dialog.FileName = output; return true; };
        await InvokeButton(split, "识别范围和导出");
        parent.IsSubmenuOpen = true;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var action = parent.Items.OfType<MenuItem>().Single(i => i.Tag as string == (available ? "exportAvailable" : "export"));
        TestAssert.True(parent.IsEnabled && action.IsEnabled);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, action));
        parent.IsSubmenuOpen = false;
        split.Options.IsOpen = false;
        TestAssert.True(await vm.ActiveExport, "Reference export failed");
        clock.Stop();
        TestAssert.True(!vm.IsOcrBusy && !vm.IsExporting && !vm.HasUnsavedChanges);
        if (available) TestAssert.True(vm.ActiveRecognition == job && vm.PagesWithOcrText == subset!.Split(',').Length);
        Console.WriteLine($"SEARCH COPY timing available={available} OCRpages={vm.PagesWithOcrText} ms={clock.ElapsedMilliseconds}");
        var check = new EditorViewModel();
        check.OpenDocument(output);
        await check.ActiveOcrCache;
        TestAssert.True(check.TotalPages == expected.Length && check.PagesWithOcrText == 0);
        static string Normalize(string text) => string.Concat(text.Normalize().Where(c => !char.IsWhiteSpace(c)));
        // Layout-driven preview resolutions can differ. Render both complete
        // PDFs with the same settings, including the saved annotation layer.
        static Task<byte[][]> Raster(string name, int count) => PdfRenderGate.RunAsync(async () =>
        {
            var options = new PDFtoImage.RenderOptions { Width = 1056, Dpi = 120, WithAspectRatio = true,
                BackgroundColor = SKColors.White, WithAnnotations = true, AntiAliasing = PdfAntiAliasing.All, UseTiling = true };
            var hashes = new List<byte[]>();
            await foreach (var bitmap in Conversion.ToImagesAsync(File.ReadAllBytes(name), Enumerable.Range(0,count).ToArray(),
                null, options, default).ConfigureAwait(false))
            {
                using (bitmap) hashes.Add(System.Security.Cryptography.SHA256.HashData(bitmap.GetPixelSpan()));
            }
            TestAssert.True(hashes.Count == count);
            return hashes.ToArray();
        }, default);
        var aPixels = await Raster(input, expected.Length);
        var bPixels = await Raster(output, expected.Length);
        Console.WriteLine($"SEARCH COPY raster identical {aPixels.Zip(bPixels).Count(b => b.First.SequenceEqual(b.Second))}/{expected.Length}");
        for (int n = 1; n <= expected.Length; n++)
        {
            vm.SelectPage(n);
            check.SelectPage(n);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await check.EnsureCurrentPagePreviewLoadedAsync();
            TestAssert.True(!check.HasCurrentPageRenderError && check.CurrentPageImage != null &&
                !vm.HasCurrentPageRenderError && vm.CurrentPageImage != null);
            if (n == 1)
            {
                var left = (System.Windows.Media.Imaging.BitmapSource)vm.CurrentPageImage!;
                var right = (System.Windows.Media.Imaging.BitmapSource)check.CurrentPageImage!;
                Console.WriteLine($"SEARCH COPY WPF preview pixels {left.PixelWidth}x{left.PixelHeight} vs {right.PixelWidth}x{right.PixelHeight}");
            }
            var same = aPixels[n - 1].SequenceEqual(bPixels[n - 1]);
            var a = (await vm.ReadTextPageAsync(n))!.Lines.Where(l => !l.Excluded).Select(l => Normalize(l.Text)).ToArray();
            var b = string.Concat((await check.ReadTextPageAsync(n))!.Lines.Select(l => Normalize(l.Text)));
            int total = a.Sum(l => l.Length);
            int matched = a.Where(r => b.Contains(r, StringComparison.Ordinal)).Sum(r => r.Length);
            Console.WriteLine($"SEARCH COPY p={n} same={same} ink={vm.CurrentPageInkStrokes.Count}/{check.CurrentPageInkStrokes.Count} text={total}/{matched}/{b.Length}");
            TestAssert.True(same && expected[n - 1] == vm.CurrentPageInkStrokes.Count &&
                vm.CurrentPageInkStrokes.Count == check.CurrentPageInkStrokes.Count && matched == total && total == b.Length,
                $"Reopened page {n} changed.");
        }
        check.SelectPage(1);
        await check.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddInk(check, y: 325);
        TestAssert.True(check.CurrentPageInkStrokes.Count == expected[0] + 1 && check.Undo() &&
            check.CurrentPageInkStrokes.Count == expected[0] && check.Redo() && check.CurrentPageInkStrokes.Count == expected[0] + 1);
        TestAssert.True(original.SequenceEqual(PdfFileTransaction.Hash(input)) && original.SequenceEqual(PdfFileTransaction.Hash(source)));
        Console.WriteLine($"PASS SEARCH COPY reference pages={expected.Length} strokes={expected.Sum()} OCRpages={vm.PagesWithOcrText} original unchanged and reopened ink undo/redo");
    }
}
