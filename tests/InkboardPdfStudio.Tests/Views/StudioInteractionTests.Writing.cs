using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseWritingReference(EditorLayout layout, EditorViewModel vm)
    {
        var study = layout.Study;
        var rows = study.Notes.Items.Count;
        TestAssert.True(rows >= 1 && study.ReviewBody.IsVisible, $"No study entries: {rows}");
        var answered = rows > 1 ? 1 : 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await InvokeButton(study, "开始复习");
        if (answered > 0) await InvokeButton(study, "再看");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var count = vm.CurrentPageInkStrokes.Count;
        TestAssert.True(count > 0 && study.RoundIndex.Text == $"{answered+1} / {rows}");
        var viewer = layout.Workspace.PageScrollViewer;
        var place = new Point(viewer.HorizontalOffset,viewer.VerticalOffset);
        clock.Restart();
        StudioReviewItemsTests.AddInk(vm,y:221);
        await study.ActiveNotes;
        var ready = clock.ElapsedMilliseconds;
        await Settle();
        var delta=(place-new Point(viewer.HorizontalOffset,viewer.VerticalOffset)).Length;
        TestAssert.True(study.RoundBody.IsVisible && study.RoundUpdate.IsVisible &&
            study.RoundIndex.Text == $"{answered+1} / {rows}" && study.RoundTally.Text.Contains($"再看 {answered} 条") &&
            vm.CurrentPageInkStrokes.Count == count+1 && delta < 3, $"Round after adding a stroke, page {vm.CurrentPageNumber}, offset delta {delta:F2}");
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        TestAssert.True(study.RoundBody.IsVisible && !study.RoundUpdate.IsVisible && study.RoundIndex.Text == $"{answered+1} / {rows}" &&
            study.RoundTally.Text.Contains($"再看 {answered} 条") && vm.CurrentPageInkStrokes.Count == count,
            $"Round lost after undo, page {vm.CurrentPageNumber} / {vm.CurrentPageInkStrokes.Count} strokes");
        if (answered == 0)
        {
            await InvokeButton(study, "再看");
            TestAssert.True(study.RepeatRound.IsVisible && study.RoundTally.Text.Contains("再看 1 条"));
        }
        await InvokeButton(study,"上一步");
        TestAssert.True(study.RoundTally.Text.Contains("再看 0 条") && study.RoundIndex.Text == $"1 / {rows}");
        await InvokeButton(study,"回到起点");
        TestAssert.True(!study.RoundBody.IsVisible && study.Notes.Items.Count == rows);
        Console.WriteLine($"PASS WRITING reference {count} strokes on edited page, refreshed in {ready}ms incl debounce, offset delta {delta:F2}, undo, self-assessment and return");
    }

    private static async Task ExerciseStudyWriting(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var original = File.ReadAllBytes(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        var recognition = vm.ActiveRecognition;
        StudioReviewItemsTests.AddInk(vm);
        var study = layout.Study;
        var viewer = layout.Workspace.PageScrollViewer;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        void Filter(RadioButton button)
        {
            button.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        }
        Filter(study.Ink);
        await Settle();
        TestAssert.True(study.Notes.Items.Count == 2);
        vm.ZoomToPageZoom(2);
        await Settle();
        viewer.ScrollToHorizontalOffset(103);
        viewer.ScrollToVerticalOffset(184);
        await Settle();
        Point Where() => new(viewer.HorizontalOffset,viewer.VerticalOffset);
        var origin = Where();
        await InvokeButton(study,"开始复习");
        await Settle();
        TestAssert.True(study.RoundHeading.Text.Contains("手写笔迹") && study.RoundIndex.Text == "1 / 2");
        await InvokeButton(study,"再看");
        await Settle();
        var place = Where();
        var current = study.RoundQuote.Text;
        StudioReviewItemsTests.AddInk(vm,y:96);
        TestAssert.True(study.RoundBody.IsVisible && !study.RoundChoices.IsEnabled && !study.BackRound.IsEnabled);
        study.RememberRound.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await study.ActiveNotes;
        await Settle();
        void Unchanged()
        {
            TestAssert.True(study.RoundBody.IsVisible && study.RoundChoices.IsEnabled &&
                study.RoundIndex.Text == "2 / 2" && study.RoundQuote.Text == current &&
                study.RoundTally.Text.Contains("再看 1 条") && study.BackRound.IsEnabled,
                $"Progress changed: {study.RoundIndex.Text}, {study.RoundTally.Text}, {study.RoundUpdate.Text}, {vm.RecognitionMessage}");
        }
        Unchanged();
        TestAssert.True(study.RoundUpdate.IsVisible && (place-Where()).Length < 3,
            $"Adding a pen stroke recentered the reading position: {place} -> {Where()}");
        Capture(layout,"round-writing");
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        await Settle();
        Unchanged();
        TestAssert.True(!study.RoundUpdate.IsVisible && vm.CurrentPageInkStrokes.Count == 1);
        TestAssert.True(vm.Redo());
        await study.ActiveNotes;
        await Settle();
        Unchanged();
        await InvokeButton(study,"记住了");
        await InvokeButton(study,"只看待复习重点");
        TestAssert.True(study.RoundTitle.Text.Contains("第 2 轮") && study.RoundIndex.Text == "1 / 1" &&
            study.RoundQuote.Text.Contains("1 笔"));
        for (int i=0;i<5;i++) StudioReviewItemsTests.AddInk(vm,y:298 + 12*i);
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.RoundBody.IsVisible && study.RoundIndex.Text == "1 / 1" &&
            study.RoundTally.Text.Contains("已记住 1 条") && vm.CurrentPageInkStrokes.Count == 7);
        await InvokeButton(study,"回到起点");
        await Settle();
        var delta = (Where()-origin).Length;
        TestAssert.True(delta < 3 && study.Notes.SelectedItem is ReviewItem { Strokes: 7 } &&
            study.Notes.Items.Count == 2, $"Return after writing failed, delta={delta:F2}, notes={study.Notes.Items.Count}");
        Console.WriteLine($"PASS WRITING added above earlier ink, pending guard, cancel/redo, retry, 5 quick edits, live selection, return delta={delta:F2} DIP");

        await InvokeButton(study,"开始复习");
        vm.BeginHistoryTransaction();
        vm.CurrentPageInkStrokes[0].Transform(new Matrix(1,0,0,1,40,0),false);
        vm.MarkCurrentPageInkEdited();
        vm.EndHistoryTransaction();
        await study.ActiveNotes;
        TestAssert.True(!study.RoundBody.IsVisible && study.ReviewBody.IsVisible &&
            vm.CurrentPageInkStrokes.Count == 7,"Changing an original stroke must end an obsolete round even when count is unchanged.");

        var longNote = string.Concat(Enumerable.Repeat("推导时先排除空闲周期。下一步再看图示。\n",30));
        StudioReviewItemsTests.AddComment(vm,longNote);
        await study.ActiveNotes;
        Filter(study.AllNotes);
        window.Width = 920;
        window.Height = 630;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        await InvokeButton(study,"开始复习");
        var oldCount = study.Notes.Items.Count;
        for (int attempt=0; attempt<oldCount && !study.RoundHeading.Text.Contains("批注"); attempt++)
            await InvokeButton(study,"记住了");
        TestAssert.True(study.RoundQuote.Text.Contains("空闲周期") &&
            !vm.RecognitionMessage.Contains("已返回列表"),"A stale previous-round notice is still on screen.");
        study.RoundScroll.ScrollToVerticalOffset(187);
        await Settle();
        var noteScroll = study.RoundScroll.VerticalOffset;
        var textOrigin = study.RoundQuote.TranslatePoint(new Point(),layout);
        var index = study.RoundIndex.Text;
        StudioReviewItemsTests.AddInk(vm,true,485);
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.RoundIndex.Text == index && study.Notes.Items.Count == oldCount + 1 &&
            noteScroll > 120 && Math.Abs(study.RoundScroll.VerticalOffset - noteScroll) < 2);
        TestAssert.True((textOrigin - study.RoundQuote.TranslatePoint(new Point(),layout)).Length < 2);
        Capture(layout,"round-writing-night");
        await InvokeButton(study,"返回列表");
        TestAssert.True(study.Notes.SelectedItem is ReviewItem { Kind:ReviewKind.Comment } &&
            study.Notes.Items.Count == oldCount + 1 && !study.RoundUpdate.IsVisible);
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)) &&
            ReferenceEquals(recognition,vm.ActiveRecognition) && vm.HasUnsavedChanges);
        study.Close();
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PASS WRITING same count movement rejected, long note scroll stable, newly added marker visible on exit, original and OCR unchanged");
    }
}
