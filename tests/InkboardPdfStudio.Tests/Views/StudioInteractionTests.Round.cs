using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseRound(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var original = File.ReadAllBytes(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var recognizer = vm.ActiveRecognition;
        var longText = string.Concat(Enumerable.Repeat("本节要点　English 第二段。\n", 40)) + "最后一段";
        StudioReviewItemsTests.AddComment(vm, longText);
        StudioReviewItemsTests.AddInk(vm);
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddComment(vm, "本节复习 · 例二");
        vm.SelectPage(1);
        var study = layout.Study;
        var workspace = layout.Workspace;
        var viewer = workspace.PageScrollViewer;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.Notes.Items.Count == 5 && vm.HasUnsavedChanges);
        study.NoteQuery.Text = "本节";
        TestAssert.True(study.Notes.Items.Count == 2);
        var items = study.Notes.Items.Cast<ReviewItem>().ToArray();
        vm.ZoomToPageZoom(2.25);
        await Settle();
        viewer.ScrollToHorizontalOffset(125);
        viewer.ScrollToVerticalOffset(344);
        await Settle();
        var start = new Point(viewer.HorizontalOffset, viewer.VerticalOffset);
        TestAssert.True(start.Y > 290 && vm.CurrentPageNumber == 1);
        var before = workspace.TravelBack.IsEnabled;
        Capture(layout, "round-list");
        await InvokeButton(study, "开始复习");
        TestAssert.True(study.RoundBody.IsVisible && !study.ReviewBody.IsVisible && !study.BackRound.IsEnabled &&
            study.RoundQuote.Text == longText && study.RoundScroll.ScrollableHeight > 0 &&
            study.RoundIndex.Text == "1 / 2" && study.RoundProgress.Value == 0);
        CheckNotePosition(layout, items[0]);
        Capture(layout, "round-start");
        study.RoundScroll.ScrollToBottom();
        await Settle();
        TestAssert.True(study.RoundScroll.VerticalOffset > 100);
        void SendKey(Key key)
        {
            var evt = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            study.LocateRound.RaiseEvent(evt);
            TestAssert.True(evt.Handled, $"Review key {key} was ignored");
        }
        SendKey(Key.D1);
        await Settle();
        TestAssert.True(vm.CurrentPageNumber == 2 && study.RoundIndex.Text == "2 / 2" && study.RoundScroll.VerticalOffset == 0 &&
            study.RoundTally.Text.Contains("再看 1 条") && study.RoundProgress.Value == 1);
        CheckNotePosition(layout, items[1]);
        SendKey(Key.Back);
        await Settle();
        TestAssert.True(vm.CurrentPageNumber == 1 && !study.BackRound.IsEnabled && study.RoundTally.Text.Contains("再看 0 条"));
        await InvokeButton(study, "记住了");
        await InvokeButton(study, "再看");
        TestAssert.True(study.RoundTitle.Text == "第 1 轮完成" && study.RepeatRound.IsVisible && !study.RoundChoices.IsVisible);
        Capture(layout, "round-repeat");
        await InvokeButton(study, "复习上一步");
        TestAssert.True(study.RoundProgress.Value == 1 && study.RoundQuote.Text.Contains("例二"));
        await InvokeButton(study, "再看");
        await InvokeButton(study, "只看待复习重点");
        TestAssert.True(study.RoundIndex.Text == "1 / 1" && study.RoundTitle.Text == "第 2 轮" &&
            !study.BackRound.IsEnabled && study.RoundQuote.Text == items[1].Text && study.RoundProgress.Value == 0);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        vm.ZoomToPageZoom(1.3);
        await Settle();
        SendKey(Key.F3);
        await Settle();
        CheckNotePosition(layout, items[1]);
        TestAssert.True(workspace.ReviewFocus.Data.Bounds.Bottom < viewer.ViewportHeight,
            "Review target overlaps the scroll bar on the short final page.");
        Capture(layout, "round-night");
        SendKey(Key.NumPad2);
        await Settle();
        TestAssert.True(study.RoundHeading.Text == "全部记住了" && !study.RepeatRound.IsVisible &&
            study.RoundTally.Text.Contains("已记住 2 条") && study.RoundProgress.Value == 1);
        Capture(layout, "round-done");
        await InvokeButton(study, "回到起点");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var error = (start - new Point(viewer.HorizontalOffset, viewer.VerticalOffset)).Length;
        TestAssert.True(study.ReviewBody.IsVisible && study.NoteQuery.Text == "本节" && study.Notes.SelectedIndex == 1 &&
            vm.CurrentPageNumber == 1 && Math.Abs(vm.PageZoom - 2.25) < .001 && error < 3 &&
            workspace.TravelBack.IsEnabled == before, $"Unexpected start place {vm.CurrentPageNumber}, delta={error}");
        Console.WriteLine($"PASS ROUND filtered, full comments, keyboard, back, retry, 225% zoom, origin delta {error:F2} DIP");
        window.Width = 908;
        window.Height = 625;
        await Settle();
        await InvokeButton(study, "开始复习");
        Capture(layout, "round-narrow");
        SendKey(Key.Escape);
        await Settle();
        TestAssert.True(study.ReviewBody.IsVisible && !study.RoundBody.IsVisible && study.Notes.Items.Count == 2);
        await InvokeButton(study, "开始复习");
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(!study.RoundBody.IsVisible && study.Notes.Items.Count == 1,
            "Undo must remove a document comment and retire the obsolete round");
        TestAssert.True(vm.Redo());
        await study.ActiveNotes;
        TestAssert.True(study.Notes.Items.Count == 2);
        await InvokeButton(study, "开始复习");
        study.ContentsTab.IsChecked = true;
        study.ContentsTab.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        await study.ActiveContents;
        TestAssert.True(!study.RoundBody.IsVisible && study.ContentsBody.IsVisible && study.RoundQuote.Text.Length == 0);
        TestAssert.True(ReferenceEquals(recognizer, vm.ActiveRecognition) && original.SequenceEqual(File.ReadAllBytes(path)));
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PASS ROUND narrow layout, Esc, comment undo/redo, invalidate on edit or tab switch, source unchanged");
    }

    private static async Task ExerciseReferenceRound(EditorLayout layout, EditorViewModel vm, ReviewItem[] items)
    {
        var study = layout.Study;
        var original = vm.CurrentPageNumber;
        var viewer = layout.Workspace.PageScrollViewer;
        var offset = viewer.VerticalOffset;
        var horizontal = viewer.HorizontalOffset;
        var zoom = vm.PageZoom;
        await InvokeButton(study, "开始复习");
        for (var i = 0; i < items.Length; i++)
        {
            TestAssert.True(study.RoundBody.IsVisible && study.RoundHeading.Text == items[i].Heading &&
                vm.CurrentPageNumber == items[i].PageNumber && study.RoundIndex.Text == $"{i+1} / {items.Length}");
            CheckNotePosition(layout, items[i]);
            await InvokeButton(study, i == 0 ? "再看" : "记住了");
        }
        TestAssert.True(study.RepeatRound.IsVisible && study.RoundTally.Text.Contains("再看 1 条"));
        await InvokeButton(study, "只看待复习重点");
        TestAssert.True(study.RoundTitle.Text == "第 2 轮" && study.RoundIndex.Text == "1 / 1");
        CheckNotePosition(layout, items[0]);
        await InvokeButton(study, "记住了");
        await InvokeButton(study, "回到起点");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var delta = Math.Max(Math.Abs(viewer.VerticalOffset - offset), Math.Abs(viewer.HorizontalOffset - horizontal));
        TestAssert.True(study.ReviewBody.IsVisible && vm.CurrentPageNumber == original &&
            Math.Abs(vm.PageZoom - zoom) < .001 && delta < 3, $"Reference round, back to {original}, error {delta:F2}");
        Console.WriteLine($"PASS ROUND WPF reference {items.Length}+1 decisions and origin page {original}, error={delta:F2} DIP");
    }
}
