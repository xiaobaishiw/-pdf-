using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseHandout(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var before = File.ReadAllBytes(path);
        var copy = Path.ChangeExtension(path, "handout.pdf");
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        TestAssert.True(await vm.FindTextAsync("离线识别中文") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        vm.ClearTextRange();
        StudioReviewItemsTests.AddInk(vm, y: 300);
        StudioReviewItemsTests.AddComment(vm, "正文保留图像，摘录中可搜索。");
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddComment(vm, "独立的第二页注释");
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.HandoutOptions.IsVisible && study.HandoutPages.Text.Contains("1–2"));
        TestAssert.True(study.SearchableBody.IsChecked == false && study.SearchableHint.Text.Contains("只保留画面"));
        Capture(layout, "handout-options");
        study.SearchableBody.IsChecked = true;
        await InvokeButton(study, "收起讲义选项");
        TestAssert.True(study.HandoutButton.IsVisible && study.ExportNotes.IsVisible);
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.SearchableBody.IsChecked == false);
        var clicks = 0;
        vm.ShowExportDialog = d =>
        {
            TestAssert.True(d.Filter.Contains("*.pdf") && d.OverwritePrompt && d.FileName.EndsWith("复习讲义.pdf"));
            d.FileName = copy;
            return ++clicks > 1;
        };
        async Task<bool> Export()
        {
            await InvokeButton(study, "导出讲义 PDF");
            var result = await study.ActiveReviewExport;
            await Settle();
            return result;
        }
        TestAssert.True(!await Export() && !File.Exists(copy));
        var originalTarget = "keep this target"u8.ToArray();
        File.WriteAllBytes(copy, originalTarget);
        bool cancelled = false;
        void Cancel(object? sender, PropertyChangedEventArgs e)
        {
            if (cancelled || !vm.IsExporting || e.PropertyName != nameof(vm.WorkspaceMessage) ||
                !vm.WorkspaceMessage.Contains("原第")) return;
            cancelled = true;
            vm.CancelExport();
        }
        vm.PropertyChanged += Cancel;
        try { TestAssert.True(!await Export() && cancelled && FileContent.Matches(copy, originalTarget)); }
        finally { vm.PropertyChanged -= Cancel; }
        TestAssert.True(!vm.IsExporting && study.CreateHandout.IsEnabled && !layout.ExportBar.IsVisible &&
            vm.ExportIndeterminate && vm.ExportProgressValue == 0);
        var completed = new List<double>();
        var progressVisible = false;
        void TrackSheets(object? sender, PropertyChangedEventArgs e)
        {
            if (!vm.IsExporting || e.PropertyName != nameof(vm.WorkspaceMessage) ||
                !vm.WorkspaceMessage.Contains("原第")) return;
            completed.Add(vm.ExportProgressValue);
            if (vm.ExportProgressValue != 50) return;
            layout.UpdateLayout();
            var bar = layout.ExportBar;
            var indicator = bar.Template.FindName("PART_Indicator", bar) as FrameworkElement;
            progressVisible = bar.IsVisible && !bar.IsIndeterminate && bar.Value == 50 &&
                indicator != null && Math.Abs(indicator.ActualWidth - bar.ActualWidth / 2) <= 1.1;
            Capture(layout, "handout-progress");
        }
        vm.PropertyChanged += TrackSheets;
        try { TestAssert.True(await Export(), vm.RecognitionMessage); }
        finally { vm.PropertyChanged -= TrackSheets; }
        TestAssert.True(completed.SequenceEqual([0d, 50d]) && progressVisible && !layout.ExportBar.IsVisible &&
            vm.ExportIndeterminate && vm.ExportProgressValue == 0, "Page progress missing or stale after retry.");
        Console.WriteLine("PASS PROGRESS first and second sheets, half-filled indicator, cancel and retry, reset after completion");
        var check = new EditorViewModel();
        check.OpenDocument(copy);
        TestAssert.True(check.TotalPages == 3);
        var summary = await check.ReadTextPageAsync(3);
        TestAssert.True(summary?.Lines.Any(x => x.Text.Contains("离线识别中文")) == true &&
            summary.Lines.Any(x => x.Text.Contains("独立的第二页注释")), "Notes missing from selectable appendix.");
        TestAssert.True(!study.HandoutOptions.IsVisible);
        void SaveSample(string kind)
        {
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                File.Copy(copy, Path.Combine(folder, "handout-" + kind + ".pdf"), true);
        }
        SaveSample("mixed");
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.SearchableBody.IsChecked == false);
        study.SearchableBody.IsChecked = true;
        await Settle();
        TestAssert.True(study.SearchableHint.Text.Contains("遮挡"));
        Capture(layout, "handout-searchable");
        TestAssert.True(await Export(), vm.RecognitionMessage);
        TestAssert.True(!study.HandoutOptions.IsVisible && study.SearchableBody.IsChecked == false &&
            vm.RecognitionMessage.Contains("正文可搜索 1/2 页"), vm.RecognitionMessage);
        var portable = new EditorViewModel();
        portable.OpenDocument(copy);
        var first = await portable.ReadTextPageAsync(1);
        var second = await portable.ReadTextPageAsync(2);
        TestAssert.True(first != null && first.Lines.Count(l => l.Text.Contains("离线识别中文")) == 1 &&
            first.Lines.Any(l => l.Text.Contains("Offline image 2026")) && first.Lines.Any(l => l.Text.Contains("繁體中文")) &&
            second?.Lines.Count == 0, "Missing, duplicate or newly recognized page.");
        TestAssert.True(ReferenceEquals(job, vm.ActiveRecognition));
        SaveSample("searchable");
        await InvokeButton(study, "导出复习讲义");
        study.SearchableBody.IsChecked = true;
        study.NoteQuery.Text = "离 线";
        await Settle();
        TestAssert.True(study.SearchableBody.IsChecked == false);
        await InvokeButton(study, "收起讲义选项");
        window.Width = 940;
        window.Height = 660;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await InvokeButton(study, "导出复习讲义");
        study.AppendNotes.IsChecked = false;
        TestAssert.True(study.HandoutPages.Text == "1 页  ·  1" && study.CreateHandout.IsEnabled);
        Capture(layout, "handout-filtered");
        TestAssert.True(await Export(), vm.RecognitionMessage);
        check.OpenDocument(copy);
        TestAssert.Equal(1, check.TotalPages);
        SaveSample("page");
        await InvokeButton(study, "导出复习讲义");
        study.SearchableBody.IsChecked = true;
        await Settle();
        Capture(layout, "handout-searchable-night");
        TestAssert.True(study.CreateHandout.IsVisible && study.SearchableHint.IsVisible && study.AppendNotes.IsChecked == false);
        TestAssert.True(await Export(), vm.RecognitionMessage);
        TestAssert.True(vm.RecognitionMessage.Contains("正文可搜索 1/1 页"), vm.RecognitionMessage);
        SaveSample("searchable-page");
        var firstOnly = File.ReadAllBytes(copy);
        study.NoteQuery.Text = "独立的第二页注释";
        await Settle();
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.HandoutPages.Text == "1 页  ·  2" && study.SearchableBody.IsChecked == false);
        study.SearchableBody.IsChecked = true;
        TestAssert.True(!await Export() && vm.RecognitionMessage.Contains("没有可用正文") &&
            FileContent.Matches(copy, firstOnly) && study.CreateHandout.IsEnabled,
            "An empty layer replaced an existing target or did not offer a retry.");
        await InvokeButton(study, "收起讲义选项");
        Console.WriteLine("PASS HANDOUT SEARCH opt-in reset, selection change, no new OCR, no duplicates, appendix and image-only sheet, narrow dark theme");
        TestAssert.True(vm.CurrentPageNumber == 2 && ReferenceEquals(job, vm.ActiveRecognition) &&
            vm.HasUnsavedChanges && FileContent.Matches(path, before));
        TestAssert.True(vm.Undo() && vm.Redo());
        await study.ActiveNotes;
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PASS HANDOUT WPF confirmation, dialog cancellation, mid-render cancel, all content, OCR and typed appendix, dark narrow view, single filtered sheet, no source changes");
    }

    private static async Task ExerciseHandoutReference(Window window, EditorLayout layout, EditorViewModel vm, string home)
    {
        var src = Environment.GetEnvironmentVariable("INKBOARD_TEST_PDF")!;
        var expected = Environment.GetEnvironmentVariable("INKBOARD_TEST_STROKES")!.Split(',').Select(int.Parse).ToArray();
        var pages = Enumerable.Range(1, expected.Length).Where(n => expected[n - 1] > 0).ToArray();
        var path = Path.Combine(home, "reference.pdf");
        var output = Path.Combine(home, "handout.pdf");
        File.Copy(src, path);
        var before = PdfFileTransaction.Hash(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        var searchable = Environment.GetEnvironmentVariable("INKBOARD_TEST_HANDOUT_SEARCH") == "1";
        var scanned = Environment.GetEnvironmentVariable("INKBOARD_TEST_HANDOUT_RECOGNIZE");
        if (searchable && !string.IsNullOrWhiteSpace(scanned))
        {
            vm.StartRecognition(scanned.Split(',').Select(int.Parse).ToArray());
            await vm.ActiveRecognition;
        }
        await Settle();
        var job = vm.ActiveRecognition;
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        study.Ink.IsChecked = true;
        study.Ink.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.Notes.Items.Cast<ReviewItem>().Sum(i => i.Strokes) == expected.Sum());
        if (searchable)
        {
            TestAssert.True(study.SearchableBody.IsVisible && study.SearchableBody.IsChecked == false);
            var toggle = new System.Windows.Automation.Peers.CheckBoxAutomationPeer(study.SearchableBody);
            ((System.Windows.Automation.Provider.IToggleProvider)toggle).Toggle();
            await Settle();
            TestAssert.True(study.SearchableBody.IsChecked == true && study.SearchableHint.Text.Contains("遮挡"));
        }
        vm.ShowExportDialog = d => { d.FileName = output; return true; };
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_HANDOUT_CANCEL") is { Length: > 0 } cancelAt)
        {
            foreach (int at in cancelAt.Split(',').Select(int.Parse))
                await CancelHandoutAtSheet(layout, vm, output, pages, at);
        }
        var sw = Stopwatch.StartNew();
        long last = 0, worst = 0;
        var initialPause = GC.GetTotalPauseDuration();
        var lastPause = initialPause;
        var startBytes = GC.GetTotalAllocatedBytes();
        long longestPause = 0;
        int ticks = 0;
        var gaps = new List<long>();
        var progressValues = new List<double>();
        void Phase(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(vm.WorkspaceMessage) && vm.IsExporting)
            {
                var state = vm.WorkspaceMessage;
                var phase = state.Contains("原第") ? "render" : state.Contains("排版") ? "notes" :
                    state.Contains("检查") ? "check" : "prepare";
                if (phase == "render") progressValues.Add(vm.ExportProgressValue);
                Console.WriteLine($"HANDOUT phase {phase} since click={sw.ElapsedMilliseconds}ms complete={vm.ExportProgressValue:F1}%");
            }
        }
        vm.PropertyChanged += Phase;
        var heartbeat = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) };
        heartbeat.Tick += (_, _) =>
        {
            var now = sw.ElapsedMilliseconds;
            gaps.Add(now - last);
            var pause = GC.GetTotalPauseDuration();
            var stopped = (long)(pause - lastPause).TotalMilliseconds;
            longestPause = Math.Max(stopped, longestPause);
            lastPause = pause;
            if (now - last > 150) Console.WriteLine($"HANDOUT heartbeat {last}..{now}ms, managed pauses in gap={stopped}ms");
            worst = Math.Max(worst, now - last);
            last = now;
            ticks++;
        };
        heartbeat.Start();
        bool accepted;
        using (Environment.GetEnvironmentVariable("INKBOARD_TEST_DISPATCHER") == "1" ? new DispatcherProbe(sw) : null)
        {
            await InvokeButton(study, "导出讲义 PDF");
            accepted = await study.ActiveReviewExport;
        }
        heartbeat.Stop();
        vm.PropertyChanged -= Phase;
        sw.Stop();
        Console.WriteLine($"HANDOUT memory managed allocations={(GC.GetTotalAllocatedBytes()-startBytes)/1048576d:F1}MiB, pauses={(GC.GetTotalPauseDuration()-initialPause).TotalMilliseconds:F1}ms, max per interval={longestPause}ms");
        TestAssert.True(progressValues.SequenceEqual(Enumerable.Range(0, pages.Length).Select(i => i * 100d / pages.Length))
            && !vm.IsExporting && vm.ExportIndeterminate && vm.ExportProgressValue == 0,
            "Sheet progress must match all selected pages in order.");
        TestAssert.True(accepted && ticks > 2, $"Export failed or no dispatcher messages, ticks={ticks}.");
        var check = new EditorViewModel();
        check.OpenDocument(output);
        TestAssert.True(check.TotalPages == pages.Length + 1);
        var reopened = InkboardPdfStudio.Services.PdfEngine.CommercialPdfEngine.OpenSnapshot(output, File.ReadAllBytes(output));
        var outline = DocumentContents.Read(reopened, default);
        var links = reopened.PageLayouts[^1].Links;
        TestAssert.True(reopened.PageLayouts.Take(pages.Length).All(page => page.Links.Length == 0));
        TestAssert.True(links.Select(item => item.Target.Page).SequenceEqual(Enumerable.Range(1, pages.Length)));
        Console.WriteLine($"PASS APPENDIX reference sheets={pages.Length} links={links.Length} order checked");
        TestAssert.True(outline.Entries.Take(pages.Length).Select(e => e.Title).SequenceEqual(pages.Select(n => $"原第 {n} 页")));
        int withText = 0;
        for (var n = 1; n <= pages.Length; n++)
        {
            check.SelectPage(n);
            await check.EnsureCurrentPagePreviewLoadedAsync();
            TestAssert.True(check.CurrentPageImage != null && !check.HasCurrentPageRenderError);
            if (searchable)
            {
                var sourceIndex = await vm.ReadTextPageAsync(pages[n - 1]);
                var exportedIndex = await check.ReadTextPageAsync(n);
                TestAssert.True(sourceIndex != null && exportedIndex != null);
                static string Normalize(string text) => string.Concat(text.Normalize().Where(c => !char.IsWhiteSpace(c)));
                var rows = sourceIndex!.Lines.Where(l => !l.Excluded &&
                    !l.Atoms.Any(a => a.IsUncertain && !a.Corrected)).Select(l => Normalize(l.Text)).Where(s => s.Length > 0).ToArray();
                var outputText = string.Concat(exportedIndex!.Lines.Select(l => Normalize(l.Text)));
                var restored = rows.Where(l => outputText.Contains(l, StringComparison.Ordinal)).Sum(l => l.Length);
                var total = rows.Sum(l => l.Length);
                if (outputText.Length > 0) withText++;
                Console.WriteLine($"HANDOUT coverage original={pages[n - 1]} rows={rows.Length} eligible={total} inMatchedRows={restored} extracted={outputText.Length}");
                TestAssert.True(total == 0 ? outputText.Length == 0 : restored > 0 && outputText.Length <= total,
                    "Search text missing, duplicated, or present on a sheet without eligible rows.");
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_RASTER_HASH") == "1")
            {
                var bitmap = (System.Windows.Media.Imaging.BitmapSource)check.CurrentPageImage!;
                var stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
                var data = new byte[stride * bitmap.PixelHeight];
                bitmap.CopyPixels(data, stride, 0);
                Console.WriteLine($"SHEET {n} {bitmap.PixelWidth}x{bitmap.PixelHeight} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))}");
            }
        }
        if (searchable)
        {
            TestAssert.True(withText > 0 && study.SearchableBody.IsChecked == false);
            Console.WriteLine($"PASS HANDOUT searchable reference {withText}/{pages.Length} body pages with available text, no implicit OCR");
        }
        TestAssert.True(vm.CurrentPageNumber == 1 && !vm.HasUnsavedChanges && ReferenceEquals(job, vm.ActiveRecognition) &&
            before.SequenceEqual(PdfFileTransaction.Hash(path)) && before.SequenceEqual(PdfFileTransaction.Hash(src)));
        Console.WriteLine($"PASS HANDOUT reference {expected.Length} -> {pages.Length} sheets + 1 summary, {expected.Sum()} input strokes, {new FileInfo(output).Length} B, export incl. UI={sw.ElapsedMilliseconds}ms, 30ms heartbeats={ticks}, p95={gaps.Order().ElementAt((int)((gaps.Count - 1) * .95))}ms, worst gap={worst}ms, originals unchanged");
    }
}
