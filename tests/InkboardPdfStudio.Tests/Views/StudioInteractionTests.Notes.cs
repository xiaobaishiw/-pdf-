using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static void CheckNotePosition(EditorLayout layout, ReviewItem note)
    {
        var workspace = layout.Workspace;
        var viewer = workspace.PageScrollViewer;
        var paper = Find<ContinuousPageSurface>(workspace).FirstOrDefault(c => c.IsLoaded && c.IsVisible &&
            c.DataContext is ContinuousPageItemViewModel vm && vm.PageNumber == note.PageNumber)?.SurfaceRoot;
        FrameworkElement surface = paper == null ? workspace.PageStage : paper;
        var target = surface.TranslatePoint(new Point(surface.ActualWidth * note.Fraction.X,
            surface.ActualHeight * note.Fraction.Y), viewer);
        TestAssert.True(surface.IsVisible && new Rect(viewer.RenderSize).Contains(target),
            $"Note outside viewport on page {note.PageNumber}, {target} in {viewer.RenderSize}, visible={surface.IsVisible}");
        TestAssert.True(workspace.ReviewCue.IsVisible && !workspace.ReviewCue.IsHitTestVisible &&
            workspace.ReviewFocus.Data is { } data && !data.IsEmpty(), $"Missing non-interactive cue for {note.Heading}");
        var rect = workspace.ReviewFocus.Data.Bounds;
        var actual = workspace.ReviewCue.TranslatePoint(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), viewer);
        TestAssert.True((actual - target).Length < 1, $"Misaligned cue at {actual}, expected {target} on {note.PageNumber}.");
        Console.WriteLine($"CUE {note.Kind} page {note.PageNumber} error={(actual - target).Length:F2} DIP");
        if (layout.RecognitionNotice.IsVisible)
        {
            var bounds = layout.RecognitionNotice.TransformToVisual(viewer).TransformBounds(new Rect(layout.RecognitionNotice.RenderSize));
            var guide = workspace.ReviewCue.TransformToVisual(viewer).TransformBounds(rect);
            TestAssert.True(!bounds.IntersectsWith(guide), $"Message {bounds} overlaps selected note {guide}");
        }
    }

    private static async Task ExerciseNotes(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        path = Path.ChangeExtension(path, "notes.pdf");
        StudioTextTests.CreateDocument(path, repeatedPhrase: true);
        var original = File.ReadAllBytes(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        TestAssert.True(await vm.SetRememberOcrAsync(true));
        var recognition = vm.ActiveRecognition;
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        TestAssert.Equal(2, study.Notes.Items.Count);
        TestAssert.True(await vm.FindTextAsync("Inkboard PDF Studio") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        TestAssert.True(await vm.FindTextAsync("离线识别中文") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Underline);
        vm.ClearTextRange();
        StudioReviewItemsTests.AddComment(vm, "课后复习时对照第 2 页，比较中英文识别结果。");
        StudioReviewItemsTests.AddInk(vm);
        StudioReviewItemsTests.AddInk(vm, y: 280);
        StudioReviewItemsTests.AddInk(vm, true, 307);
        await study.ActiveNotes;
        await Settle();
        ReviewItem[] Rows() => study.Notes.Items.Cast<ReviewItem>().ToArray();
        TestAssert.True(Rows().Length == 7 && Rows().Any(r => r.Quote == "离线识别中文"), study.ReviewStatus.Text);
        Capture(layout, "review-list");
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        TestAssert.True(!Rows().Any(r => r.Label == "荧光笔") && Rows().Length == 6);
        TestAssert.True(vm.Redo());
        await study.ActiveNotes;
        TestAssert.True(Rows().Single(r => r.Label == "荧光笔").Strokes == 1);
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddComment(vm, "复习完成后核对笔记");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(Rows().Length == 8);
        void Choose(RadioButton button)
        {
            button.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        }
        Choose(study.Marks);
        TestAssert.Equal(3, Rows().Length);
        Choose(study.Ink);
        TestAssert.True(Rows().Sum(r => r.Strokes) == 4 && Rows().All(r => r.PageNumber == 1));
        Choose(study.Comments);
        TestAssert.True(Rows().Length == 2 && Rows().All(r => r.Kind == ReviewKind.Comment));
        // "2" appears on the first page as content as well as being a page number.
        study.NoteQuery.Text = "2";
        TestAssert.Equal(2, Rows().Length);
        await InvokeButton(study, "按页码筛选重点");
        TestAssert.True(study.ReviewPageQuery.Text == "2" && Rows().Length == 0);
        study.NoteQuery.Clear();
        TestAssert.True(Rows().Length == 1 && Rows()[0].PageNumber == 2);
        study.ReviewPageQuery.Text = "１";
        TestAssert.True(Rows().Length == 1 && Rows()[0].PageNumber == 1 && Rows()[0].Text.Contains("2"));
        await InvokeButton(study, "清除页码筛选");
        TestAssert.True(Rows().Length == 2 && vm.CurrentPageNumber == 2 && study.Comments.IsChecked == true);
        Console.WriteLine("PASS REVIEW PAGES WPF distinguish 2 in page one comment, page two, retain type and viewport");
        study.NoteQuery.Text = "课 后";
        TestAssert.Equal(1, Rows().Length);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        study.Notes.SelectedIndex = 0;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.CurrentPageNumber == 1 && layout.Workspace.TravelBack.IsEnabled);
        CheckNotePosition(layout, Rows().Single());
        Capture(layout, "review-filtered");
        await InvokeButton(layout.Workspace, "返回原处");
        TestAssert.True(vm.CurrentPageNumber == 2);
        TestAssert.True(ReferenceEquals(recognition, vm.ActiveRecognition) && original.SequenceEqual(File.ReadAllBytes(path)));
        TestAssert.True(await vm.SaveDocumentAsync());
        await vm.ActiveOcrCache;
        vm.OpenDocument(path);
        await vm.ActiveOcrCache;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(!study.IsVisible && !vm.HasUnsavedChanges && !layout.Workspace.TravelTools.IsVisible,
            $"Reopened session, sidebar={study.IsVisible}, dirty={vm.HasUnsavedChanges}, history={layout.Workspace.TravelTools.IsVisible}");
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(Rows().Length == 8 && Rows().Sum(r => r.Strokes) == 4 && Rows().Any(r => r.Quote == "离线识别中文"));
        Capture(layout, "review-reopened");
        var before = File.ReadAllBytes(path);
        TestAssert.True(study.ReviewStep.IsVisible && study.Notes.SelectedIndex == -1);
        await InvokeButton(study, "上一条重点");
        TestAssert.True(study.Notes.SelectedIndex == 7 && study.ReviewStatus.Text.Contains("8/8"));
        CheckNotePosition(layout, Rows()[7]);
        vm.Notice("已从本机恢复识别结果。可以选中文字、添加标记或复制摘录。");
        await InvokeButton(study, "下一条重点");
        TestAssert.True(layout.RecognitionNotice.IsVisible, "Missing test notice.");
        TestAssert.Equal(0, study.Notes.SelectedIndex);
        CheckNotePosition(layout, Rows()[0]);
        Capture(layout, "review-top");
        var f3 = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study)!, 0, Key.F3)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        study.NoteQuery.RaiseEvent(f3);
        TestAssert.True(f3.Handled && study.Notes.SelectedIndex == 1);
        for (var j = 0; j < 13; j++) study.NavigateNote(false);
        await Settle();
        TestAssert.Equal(6, study.Notes.SelectedIndex);
        CheckNotePosition(layout, Rows()[6]);
        Capture(layout, "review-step");
        study.NoteQuery.Text = "missing-0-items";
        await Settle();
        TestAssert.True(!layout.Workspace.ReviewCue.IsVisible && !study.ReviewStep.IsVisible &&
                        study.Notes.Items.Count == 0 && !study.ReviewActions.IsEnabled);
        study.NoteQuery.Clear();
        Choose(study.AllNotes);
        await Settle();
        window.Width = 940;
        window.Height = 700;
        vm.ZoomToPageZoom(2.2);
        await Settle();
        foreach (var note in Rows().Where(x => !x.External).Reverse())
        {
            study.Notes.SelectedItem = note;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            CheckNotePosition(layout, note);
        }
        Capture(layout, "review-narrow");
        await Task.Delay(1800);
        TestAssert.True(!layout.Workspace.ReviewCue.IsVisible && layout.Workspace.ReviewFocus.Data == null);
        await InvokeButton(study, "下一条重点");
        CheckNotePosition(layout, Rows()[study.Notes.SelectedIndex]);
        var viewer = layout.Workspace.PageScrollViewer;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset > 40 ? viewer.VerticalOffset - 36 : viewer.VerticalOffset + 36);
        await Settle();
        TestAssert.True(!layout.Workspace.ReviewCue.IsVisible, "Scrolled focus should not linger");
        await InvokeButton(study, "上一条重点");
        study.Close();
        TestAssert.True(!layout.Workspace.ReviewCue.IsVisible && !vm.HasUnsavedChanges &&
            before.SequenceEqual(File.ReadAllBytes(path)));
        Console.WriteLine("PASS STEP WPF wrap, F3, rapid steps, filter, dark mode, scroll, close and unchanged PDF");
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PASS NOTES WPF live marks and comments, scroll, scope, ink undo/redo, saved OCR and reopen, no duplicates");
    }
}
