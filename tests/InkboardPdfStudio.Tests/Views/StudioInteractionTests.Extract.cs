using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseExtract(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var copy = Path.ChangeExtension(path, "md");
        var source = File.ReadAllBytes(path);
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
        StudioReviewItemsTests.AddComment(vm, "例题甲：比较 CPU 和内存。");
        StudioReviewItemsTests.AddInk(vm);
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddComment(vm, "例题乙：下周检查。");
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.Notes.Items.Count == 6 && study.ExportNotes.IsEnabled, study.ReviewStatus.Text);
        int calls = 0;
        vm.ShowExportDialog = dialog =>
        {
            TestAssert.True(dialog.OverwritePrompt && dialog.FileName.EndsWith("重点摘录.md", StringComparison.Ordinal) &&
                dialog.Filter.Contains("*.md"));
            dialog.FileName = copy;
            return ++calls != 1;
        };
        async Task<bool> Click()
        {
            await InvokeButton(study, "导出重点摘录");
            return await study.ActiveReviewExport;
        }
        TestAssert.True(!await Click() && calls == 1 && !File.Exists(copy));
        TestAssert.True(await Click(), vm.RecognitionMessage);
        var all = File.ReadAllText(copy);
        TestAssert.True(all.Contains("全部重点 · 2 页 · 6 条 · 2 笔") && all.Contains("离线识别中文") &&
            all.Contains("例题甲") && all.Contains("例题乙") && !all.Contains(Path.GetDirectoryName(path)!));
        Capture(layout, "review-export");
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.Copy(copy, Path.Combine(folder, "review-all.md"), true);
        study.NoteQuery.Text = "不存在的笔记";
        TestAssert.True(!study.ExportNotes.IsEnabled && study.Notes.Items.Count == 0);
        study.NoteQuery.Text = "例 题 乙";
        TestAssert.True(study.ExportNotes.IsEnabled);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        window.Width = 940;
        window.Height = 665;
        await Settle();
        TestAssert.True(await Click(), vm.RecognitionMessage);
        var filtered = File.ReadAllText(copy);
        TestAssert.True(filtered.Contains("当前筛选 · 1 页 · 1 条") && filtered.Contains("## 第 2 页") &&
            filtered.Contains("例题乙") && !filtered.Contains("例题甲") && !filtered.Contains("第 1 页") &&
            !filtered.Contains("离线识别中文") && !filtered.Contains("荧光笔"));
        Capture(layout, "review-export-filtered");
        vm.ShowExportDialog = dialog => { dialog.FileName = copy; study.NoteQuery.Clear(); return true; };
        TestAssert.True(!await Click() && File.ReadAllText(copy) == filtered);
        TestAssert.True(vm.CurrentPageNumber == 2 && ReferenceEquals(job, vm.ActiveRecognition) &&
            vm.HasUnsavedChanges && FileContent.Matches(path, source));
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        TestAssert.True(study.Notes.Items.Count == 5 && vm.Redo());
        await study.ActiveNotes;
        TestAssert.True(study.Notes.Items.Count == 6);
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PASS MD WPF canceled dialog, all vs filtered page, zero results disabled, nested filter change, dark narrow view, undo/redo and no OCR or original changes");
    }
}
