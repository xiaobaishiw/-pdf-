using System.IO;
using System.Windows;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Exercise tab changes and the top-level keyboard handler, not just a
    // standalone panel. Keep all files and preferences within the test home.
    private static async Task ExerciseLecture(EditorViewModel vm, string path, string home)
    {
        var original = File.ReadAllBytes(path);
        var other = Path.Combine(home, "other.pdf");
        var output = Path.Combine(home, "lecture-round.pdf");
        StudioTextTests.CreateDocument(other, repeatedPhrase: true);
        var second = File.ReadAllBytes(other);
        AppContext.SetData("Inkboard.VersionsPath", Path.Combine(home, "versions"));
        var library = new DocumentLibraryService(path + ".library", path + ".metadata");
        var recent = new RecentDocumentsService(path + ".recent", []);
        vm.SetRecentDocumentsService(recent);
        var shell = new MainWindowViewModel(new HomeViewModel(recentDocumentsService: recent, libraryService: library), vm,
            sessionStore: new DocumentSessionStore(path + ".session"));
        var window = new MainWindow(shell, new WindowPlacementStore(path + ".placement"))
        {
            Left = -18000, Top = -18000, Width = 1320, Height = 905, ShowInTaskbar = false,
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            window.Show();
            EditorLayout Active() => Find<EditorLayout>(window).Single(l => l.IsVisible);
            async Task<EditorLayout> Open(string file)
            {
                await shell.OpenExternalFilesAsync([file]);
                await WaitUntil(() => shell.ActiveTab?.Editor.DocumentPath == file &&
                    Find<EditorLayout>(window).Any(l => l.IsVisible && l.DataContext == shell.ActiveTab.Editor), "active document");
                vm = shell.ActiveTab!.Editor;
                vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
                vm.SelectTool(EditorToolKind.Select);
                vm.SelectedRibbonTab = EditorRibbonTab.Start;
                await vm.EnsureCurrentPagePreviewLoadedAsync();
                await vm.ActiveOcrCache;
                await Settle();
                return Active();
            }

            var layout = await Open(path);
            await InvokeButton(layout, "识别文字");
            await vm.ActiveRecognition;
            TestAssert.True(await vm.SetRememberOcrAsync(true));
            var recognition = vm.ActiveRecognition;
            TestAssert.True(await vm.FindTextAsync("离线识别中文") != null);
            vm.ApplyTextMark(PdfTextMarkKind.Highlight);
            vm.ClearTextRange();
            StudioReviewItemsTests.AddInk(vm);
            StudioReviewItemsTests.AddComment(vm, "对照复习");
            var study = layout.Study;
            vm.SelectedRibbonTab = EditorRibbonTab.Page;
            await Settle();
            await InvokeButton(layout, "目录");
            await study.ActiveContents;
            TestAssert.True(study.ContentsBody.IsVisible);
            Capture(layout, "lecture-ribbon-page");
            ThemeManager.Shared.SetMode(AppThemeMode.Dark);
            vm.SelectedRibbonTab = EditorRibbonTab.Comment;
            await Settle();
            await InvokeButton(layout, "重点");
            await study.ActiveNotes;
            study.NoteQuery.Text = "离线识别中文";
            await Settle();
            var mark = study.Notes.Items.Cast<ReviewItem>().Single();
            TestAssert.True(mark.Quote == "离线识别中文" && vm.HasUnsavedChanges);
            await InvokeButton(study, "开始复习");
            CheckNotePosition(layout, mark);
            Capture(layout, "lecture-single");
            ThemeManager.Shared.SetMode(AppThemeMode.Light);
            vm.SelectedRibbonTab = EditorRibbonTab.Start;
            await Settle();
            void Press(Key key)
            {
                var source = study.LocateRound.IsVisible ? study.LocateRound : study.BackRound;
                var evt = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                source.RaiseEvent(evt);
                TestAssert.True(evt.Handled, $"Desktop missed key {key}");
            }
            Press(Key.D1);
            await Settle();
            TestAssert.True(study.RepeatRound.IsVisible);
            Press(Key.Back);
            await Settle();
            TestAssert.True(!study.RepeatRound.IsVisible && study.RoundQuote.Text == mark.Quote);
            Press(Key.D2);
            await Settle();
            await InvokeButton(study, "回到起点");
            TestAssert.True(study.Notes.Items.Count == 1 && study.ReviewBody.IsVisible);
            vm.ShowExportDialog = dialog => { dialog.FileName = output; return true; };
            await InvokeButton(study, "导出复习讲义");
            study.AppendNotes.IsChecked = true;
            await InvokeButton(study, "导出讲义 PDF");
            TestAssert.True(await study.ActiveReviewExport && File.Exists(output));
            TestAssert.True(ReferenceEquals(recognition, vm.ActiveRecognition) && vm.HasUnsavedChanges &&
                FileContent.Matches(path, original));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                File.Copy(output, Path.Combine(folder, "lecture-round.pdf"), overwrite: true);
            await InvokeButton(layout, "保存");
            await WaitUntil(() => !shell.SaveActiveDocumentCommand.IsExecuting && !vm.IsSaving, "save from lecture");
            await vm.ActiveOcrCache;
            var saved = File.ReadAllBytes(path);
            TestAssert.True(!vm.HasUnsavedChanges && !saved.SequenceEqual(original));
            shell.CloseTab(shell.ActiveTab);
            TestAssert.True(shell.DocumentTabs.Count == 0);
            layout = await Open(path);
            TestAssert.True(vm.RememberOcrResults && !layout.Study.IsVisible);
            var cold = vm.ActiveRecognition;
            var first = shell.ActiveTab!;
            study = layout.Study;
            await InvokeButton(layout, "查看重点");
            await study.ActiveNotes;
            study.NoteQuery.Text = "离线识别中文";
            await Settle();
            TestAssert.True(study.Notes.Items.Count == 1 && !vm.HasUnsavedChanges);
            await InvokeButton(study, "开始复习");
            TestAssert.True(study.RoundQuote.Text == mark.Quote && ReferenceEquals(cold, vm.ActiveRecognition));
            var next = await Open(other);
            TestAssert.True(!next.Study.IsVisible && !next.Study.RoundBody.IsVisible && next.Study.RoundQuote.Text.Length == 0);
            shell.ActivateTab(first);
            await Settle();
            var back = Active();
            TestAssert.True(!back.Study.RoundBody.IsVisible && first.Editor.DocumentPath == path &&
                ReferenceEquals(cold, first.Editor.ActiveRecognition) && !first.Editor.HasUnsavedChanges &&
                FileContent.Matches(path, saved) && FileContent.Matches(other, second));
            Console.WriteLine("PASS LECTURE MainWindow single-page OCR, navigation, undo self-assessment, export, save, reopen, OCR cache and tab isolation");
        }
        finally
        {
            window.DataContext = null;
            window.Close();
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
        }
    }
}
