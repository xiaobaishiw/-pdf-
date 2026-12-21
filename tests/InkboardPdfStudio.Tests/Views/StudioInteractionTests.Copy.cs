using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseCopyReference(Window window, EditorLayout layout, EditorViewModel vm, string home)
    {
        var src = Environment.GetEnvironmentVariable("INKBOARD_TEST_PDF")!;
        var counts = Environment.GetEnvironmentVariable("INKBOARD_TEST_STROKES")!.Split(',').Select(int.Parse).ToArray();
        var path = Path.Combine(home, "fixture.pdf");
        var copy = Path.Combine(home, "copy.pdf");
        File.Copy(src, path);
        var before = PdfFileTransaction.Hash(path);
        var time = File.GetLastWriteTimeUtc(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        var page = Array.FindIndex(counts, count => count > 0) + 1;
        vm.SelectPage(page);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.CurrentPageInkStrokes.Count == counts[page - 1]);
        StudioReviewItemsTests.AddComment(vm, "临时副本标记");
        StudioReviewItemsTests.AddInk(vm, true, 121);
        vm.ShowExportDialog = dialog => { dialog.FileName = copy; return true; };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await InvokeButton(layout, "导出");
        TestAssert.True(await vm.ActiveExport);
        timer.Stop();
        TestAssert.True(vm.HasUnsavedChanges && vm.DocumentPath == path && vm.CurrentPageNumber == page);
        TestAssert.True(vm.Undo() && vm.CurrentPageInkStrokes.Count == counts[page - 1] && vm.Redo());
        var check = new EditorViewModel();
        check.OpenDocument(copy);
        await check.ActiveOcrCache;
        var review = await new EditorViewModel.ReviewBrowser(check).ReadAsync(default);
        TestAssert.True(review != null && check.TotalPages == counts.Length);
        var actual = Enumerable.Range(1, counts.Length).Select(p => review!.Items.Where(i => i.PageNumber == p).Sum(i => i.Strokes));
        var startCount = counts.Sum();
        counts[page - 1]++;
        TestAssert.True(counts.SequenceEqual(actual) && review!.Items.Count(i => i.Text == "临时副本标记") == 1);
        TestAssert.True(File.GetLastWriteTimeUtc(path) == time && before.SequenceEqual(PdfFileTransaction.Hash(path)) &&
            before.SequenceEqual(PdfFileTransaction.Hash(src)));
        Console.WriteLine($"PASS COPY reference {counts.Length} pages, all stroke counts {startCount} + 1, added comment, original hashes and modified time preserved, undo/redo, export with UI wait={timer.Elapsed.TotalMilliseconds:F0}ms");
    }

    private static async Task ExerciseCopy(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var original = File.ReadAllBytes(path);
        var copy = Path.ChangeExtension(path, "copy.pdf");
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        var requests = 0;
        bool correctDialog = false;
        vm.ShowExportDialog = dialog =>
        {
            requests++;
            correctDialog = dialog.FileName == Path.GetFileNameWithoutExtension(path) + " - 副本.pdf" &&
                dialog.OverwritePrompt && dialog.Filter.Contains("*.pdf");
            dialog.FileName = copy;
            return requests > 1;
        };
        await InvokeButton(layout, "导出");
        TestAssert.True(requests == 1 && correctDialog && !File.Exists(copy) && !vm.HasUnsavedChanges);
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await Settle();
        var native = vm.EditBlocks.Single(b => b.TextBox?.Text == "Inkboard PDF Studio");
        TestAssert.True(vm.SelectEditBlock(native), native.ReadOnlyReason);
        vm.SetDraftPosition(new(48, 50, 355, 34));
        vm.UpdateDraft("Revision 中文 2026", vm.BoxDraft!.Style with { Size = 18, Family = "Arial" });
        TestAssert.True(vm.HasDraftChanges);
        vm.SelectedRibbonTab = EditorRibbonTab.Start;
        await Settle();
        await InvokeButton(layout, "导出");
        TestAssert.True(requests == 2 && await vm.ActiveExport, vm.RecognitionMessage);
        await Settle();
        TestAssert.True(!vm.HasDraftChanges && vm.HasUnsavedChanges && vm.DocumentPath == path);
        TestAssert.True(layout.RecognitionNotice.IsVisible && vm.WorkspaceMessage.Contains("已导出副本"));
        Capture(layout, "copy-complete");
        TestAssert.True(FileContent.Matches(path, original));
        var check = new EditorViewModel();
        check.OpenDocument(copy);
        var index = await check.ReadTextPageAsync(1);
        TestAssert.True(index!.Lines.Any(l => l.Text.Contains("Revision 中文 2026")) &&
            !index.Lines.Any(l => l.Text.Contains("Inkboard PDF Studio")), "Draft missing from the copy");
        vm.FinishEditing();
        await Settle();
        TestAssert.True(vm.Undo());
        await vm.ContentPreview;
        await Settle();
        var prior = await vm.ReadTextPageAsync(1);
        TestAssert.True(prior?.Lines.Any(l => l.Text.Contains("Inkboard PDF Studio")) == true && vm.Redo(), "Undo after export");
        await vm.ContentPreview;
        await Settle();
        TestAssert.True(vm.HasUnsavedChanges);
        var pending = vm.RunExportAsync("正在导出副本…", async token =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12), token);
            return "意外完成";
        }, default);
        await Settle();
        TestAssert.True(layout.RecognitionNotice.IsVisible && vm.IsExporting &&
            Find<ProgressBar>(layout.RecognitionNotice).Single(b => b.IsVisible).IsIndeterminate);
        TestAssert.True(!vm.ExportDocumentCommand.CanExecute(null));
        Capture(layout, "copy-progress");
        await InvokeButton(layout.RecognitionNotice, "取消或关闭");
        TestAssert.True(!await pending && !vm.IsExporting && vm.WorkspaceMessage.Contains("已取消导出"));
        TestAssert.True(vm.ExportDocumentCommand.CanExecute(null));
        TestAssert.True(FileContent.Matches(path, original) && vm.HasUnsavedChanges);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
        {
            File.Copy(path, Path.Combine(folder, "copy-source.pdf"), true);
            File.Copy(copy, Path.Combine(folder, "copy-draft.pdf"), true);
        }
        TestAssert.True(await vm.SaveDocumentAsync() && !vm.HasUnsavedChanges);
        Console.WriteLine("PASS COPY WPF ribbon, dialog cancel, active PDF inline draft, reopened, original preserved, undo/redo, progress cancel, explicit save");
    }
}
