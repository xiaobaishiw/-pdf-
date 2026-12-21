using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static Stroke InkSample() => new(new StylusPointCollection
    {
        new StylusPoint(110, 115), new StylusPoint(117, 129), new StylusPoint(152, 112),
        new StylusPoint(198, 139), new StylusPoint(210, 121)
    }) { DrawingAttributes = new DrawingAttributes { Width = 3, Height = 3 } };

    private static void AssertFrame(FrameworkElement host, bool visible)
    {
        string[] handles = ["TopLeft", "Top", "TopRight", "Right", "BottomRight", "Bottom", "BottomLeft", "Left"];
        var names = handles.Select(h => "LassoResizeHandle" + h).Prepend("LassoSelectionBoxAccent").Prepend("LassoSelectionBox");
        var mismatches = names.Where(n => ((FrameworkElement)host.FindName(n)).Visibility !=
            (visible ? Visibility.Visible : Visibility.Collapsed)).ToArray();
        TestAssert.True(mismatches.Length == 0,
            $"{host.GetType().Name}: expected visible={visible}, mismatches: {string.Join(", ", mismatches)}");
    }

    private static async Task ExerciseLasso(EditorLayout layout, EditorViewModel vm)
    {
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        foreach (var mode in new[] { PageDisplayMode.Continuous, PageDisplayMode.SinglePage })
        {
            vm.SetPageDisplayMode(mode);
            vm.SelectTool(EditorToolKind.Lasso);
            vm.SelectPage(1);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var continuous = mode == PageDisplayMode.Continuous;
            FrameworkElement host = continuous ? Find<ContinuousPageSurface>(workspace)
                .Single(c => c.IsLoaded && c.IsVisible && c.DataContext is ContinuousPageItemViewModel { PageNumber: 1 }) : workspace;
            var root = (FrameworkElement)host.FindName(continuous ? "SurfaceRoot" : "PageStage");
            Point At(int x, int y) => root.TranslatePoint(new Point(x * root.ActualWidth / 600, y * root.ActualHeight / 800), workspace);
            vm.BeginHistoryTransaction();
            vm.CurrentPageInkStrokes.Add(InkSample());
            vm.MarkCurrentPageInkEdited();
            vm.EndHistoryTransaction();
            await Settle();
            // CaptureMouse raises a synthetic move at the physical cursor. Its
            // window-relative position is outside this off-screen test window.
            MouseEventHandler ignoreCaptureMove = (_, e) => e.Handled = true;
            layout.AddHandler(Mouse.PreviewMouseMoveEvent, ignoreCaptureMove, true);
            try { workspace.BeginMouseLasso(At(75, 90)); }
            finally { layout.RemoveHandler(Mouse.PreviewMouseMoveEvent, ignoreCaptureMove); }
            workspace.ContinueMouseLasso(At(250, 90));
            workspace.ContinueMouseLasso(At(250, 165));
            workspace.ContinueMouseLasso(At(75, 165));
            workspace.EndMouseLasso(At(75, 90));
            await Settle();
            Capture(layout, $"lasso-{mode}-selected");
            TestAssert.True(workspace.HasLassoSelection && vm.HasEditableSelection && workspace.CanDeleteSelection,
                $"Failed to select stroke on {mode} selected={workspace.HasLassoSelection}, state={vm.HasEditableSelection}, delete={workspace.CanDeleteSelection}");
            AssertFrame(host, true);
            layout.DeleteActiveSelection();
            await Settle();
            Capture(layout, $"lasso-{mode}-deleted");
            TestAssert.Equal(0, vm.CurrentPageInkStrokes.Count);
            TestAssert.True(!workspace.HasLassoSelection && !vm.HasEditableSelection && !workspace.CanDeleteSelection);
            AssertFrame(host, false);
            TestAssert.True(vm.Undo());
            await Settle();
            TestAssert.Equal(1, vm.CurrentPageInkStrokes.Count);
            AssertFrame(host, false);
            TestAssert.True(vm.Redo());
            await Settle();
            TestAssert.Equal(0, vm.CurrentPageInkStrokes.Count);
            AssertFrame(host, false);
            Console.WriteLine("PASS WPF lasso " + mode + " stroke, delete, undo, redo, no leftover handles");
            await ExerciseMixedSelection(layout, vm, host, workspace.SelectAllEditableContent, workspace.NudgeSelection, workspace.ScaleSelection);
            if (continuous)
            {
                vm.CurrentPageInkStrokes.Add(InkSample());
                vm.MarkCurrentPageInkEdited();
                await Settle();
                workspace.SelectAllEditableContent();
                AssertFrame(host, true);
                vm.SelectPage(2);
                await Settle();
                AssertFrame(host, false);
                TestAssert.True(!workspace.CanDeleteSelection && !vm.HasEditableSelection);
                vm.SelectPage(1);
                await Settle();
                TestAssert.Equal(1, vm.CurrentPageInkStrokes.Count);
                TestAssert.True(!workspace.CanDeleteSelection && !vm.HasEditableSelection);
                workspace.SelectAllEditableContent();
                vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
                await Settle();
                TestAssert.True(!workspace.CanDeleteSelection && !vm.HasEditableSelection);
                workspace.SelectAllEditableContent();
                AssertFrame(workspace, true);
                vm.SetPageDisplayMode(PageDisplayMode.Continuous);
                await Settle();
                AssertFrame(workspace, false);
                TestAssert.True(!workspace.CanDeleteSelection && !vm.HasEditableSelection);
                workspace.SelectAllEditableContent();
                layout.DeleteActiveSelection();
                await Settle();
                TestAssert.Equal(0, vm.CurrentPageInkStrokes.Count);
                Console.WriteLine("PASS WPF continuous navigation and mode changes do not leave a stale or hidden selection");
            }
        }

        var folder = Path.GetDirectoryName(vm.DocumentPath)!;
        await ExerciseReadingAnnotations(layout, vm, Path.Combine(folder, "reading.pdf"));
        await ExerciseWritingCrops(Path.Combine(folder, "cropped.pdf"));
        var path = Path.Combine(folder, "test.inkboard");
        new WhiteboardDocumentService().Create(path);
        var board = new EditorViewModel(new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(),
            new PdfHandwritingPersistenceService(), whiteboardRecoveryService: new WhiteboardRecoveryService(folder));
        var boardLayout = new EditorLayout { DataContext = board };
        Window.GetWindow(layout)!.Content = boardLayout;
        board.OpenDocument(path);
        board.SelectTool(EditorToolKind.Lasso);
        await Settle();
        var whiteboard = Find<WhiteboardWorkspace>(boardLayout).Single(w => w.IsVisible);
        await ExerciseMixedSelection(boardLayout, board, whiteboard, whiteboard.SelectAllEditableContent, whiteboard.NudgeSelection, whiteboard.ScaleSelection);
        board.SaveDocument();
    }

    private static async Task ExerciseMixedSelection(EditorLayout layout, EditorViewModel vm,
        FrameworkElement host, Action selectAll, Action<double, double> nudge, Action<double> scale)
    {
        vm.CurrentPageInkStrokes.Add(InkSample());
        vm.MarkCurrentPageInkEdited();
        TestAssert.True(vm.AddShapeAnnotation(new Rect(90, 90, 58, 45)) != null);
        var image = new ImageAnnotationViewModel(1, 85, 168, 48, 25, "img-" + Guid.NewGuid().ToString("N"));
        var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr32, null, new int[4], 8);
        bitmap.Freeze();
        image.SetImageForDisplaySize(bitmap, 48, 25);
        vm.CurrentPageImageAnnotations.Add(image);
        await Settle();
        selectAll();
        AssertFrame(host, true);
        var shapes = vm.CurrentPageShapeAnnotations;
        var images = vm.CurrentPageImageAnnotations;
        (double InkX, double ShapeX, double ImageX, double Width) Position() => (
            vm.CurrentPageInkStrokes.Single().StylusPoints[0].X, shapes.Single().BaseX, images.Single().BaseX, images.Single().BaseWidth);
        void Check((double InkX, double ShapeX, double ImageX, double Width) expected)
        {
            var p = Position();
            TestAssert.True(Math.Abs(expected.InkX - p.InkX) < .08 &&
                Math.Abs(expected.ShapeX - p.ShapeX) < .01 && Math.Abs(expected.ImageX - p.ImageX) < .01 &&
                Math.Abs(expected.Width - p.Width) < .01 && images.Single().Image != null,
                $"Mixed selection on {host.GetType().Name}: expected {expected} got {p}");
        }
        var original = Position();
        nudge(34,19);
        var moved = Position();
        TestAssert.True(moved.InkX > original.InkX && moved.ShapeX > original.ShapeX && moved.ImageX > original.ImageX);
        scale(1.15);
        var resized = Position();
        TestAssert.True(resized.Width > original.Width);
        TestAssert.True(vm.Undo());
        await Settle();
        Check(moved);
        TestAssert.True(vm.Undo());
        await Settle();
        Check(original);
        TestAssert.True(vm.Redo() && vm.Redo());
        await Settle();
        Check(resized);
        selectAll();
        AssertFrame(host, true);
        layout.DeleteActiveSelection();
        await Settle();
        TestAssert.Equal(0, vm.CurrentPageInkStrokes.Count);
        TestAssert.Equal(0, vm.CurrentPageShapeAnnotations.Count);
        TestAssert.Equal(0, vm.CurrentPageImageAnnotations.Count);
        TestAssert.True(!vm.HasEditableSelection);
        AssertFrame(host, false);

        TestAssert.True(vm.Undo());
        await Settle();
        Check(resized);
        TestAssert.True(vm.Redo());
        await Settle();
        TestAssert.True(vm.CurrentPageInkStrokes.Count == 0 && shapes.Count == 0 && images.Count == 0);
        AssertFrame(host, false);
        var note = CommentAnnotationViewModel.Create(1, new Point(130, 125), 1, "选区测试");
        vm.CurrentPageCommentAnnotations.Add(note);
        await Settle();
        selectAll();
        AssertFrame(host, true);
        layout.DeleteActiveSelection();
        TestAssert.True(vm.IsDeleteConfirmationOpen);
        vm.CancelDeleteComment();
        await Settle();
        TestAssert.True(vm.HasEditableSelection && note.IsSelected);
        AssertFrame(host, true);
        layout.DeleteActiveSelection();
        vm.ConfirmDeleteComment();
        await Settle();
        TestAssert.True(!vm.HasEditableSelection && !vm.HasSelectedAnnotations);
        TestAssert.Equal(0, vm.CurrentPageCommentAnnotations.Count);
        AssertFrame(host, false);
        TestAssert.True(vm.Undo());
        await Settle();
        var restored = vm.CurrentPageCommentAnnotations.Single();
        TestAssert.True(restored.Id == note.Id && restored.Text == "选区测试");
        vm.BeginHistoryTransaction();
        restored.Text = "改完也可以撤回";
        vm.EndHistoryTransaction();
        TestAssert.True(vm.Undo() && vm.CurrentPageCommentAnnotations.Single().Text == "选区测试");
        TestAssert.True(vm.Redo() && vm.CurrentPageCommentAnnotations.Single().Text == "改完也可以撤回");
        vm.RequestDeleteComment(vm.CurrentPageCommentAnnotations.Single());
        vm.ConfirmDeleteComment();
        TestAssert.True(vm.Undo() && vm.CurrentPageCommentAnnotations.Single().Text == "改完也可以撤回");
        TestAssert.True(vm.Redo() && vm.CurrentPageCommentAnnotations.Count == 0);
        await Settle();
        AssertFrame(host, false);
        Console.WriteLine($"PASS WPF {host.GetType().Name} mixed ink, shape, picture move, resize, delete and comment text undo/redo");
    }
}
