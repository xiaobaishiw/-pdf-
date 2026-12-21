using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task CheckWordDrag(EditorLayout layout, EditorViewModel vm, PageTextIndex page, TextLine line)
    {
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        var frame = new Rect(10, 20, 40, 16);
        var view = new Size(100, 120);
        TestAssert.Equal(new Vector(50, 0), ScanSelectionDrag.Constrain(new Vector(123, 14), frame, view, true));
        TestAssert.Equal(new Vector(0, -20), ScanSelectionDrag.Constrain(new Vector(12, -90), frame, view, true));
        TestAssert.Equal(new Vector(-10, 84), ScanSelectionDrag.Constrain(new Vector(-22, 123), frame, view, false));
        var previousMode = vm.PageDisplayMode;
        var viewer = (ScrollViewer)workspace.FindName("PageScrollViewer");
        foreach (var mode in new[] { PageDisplayMode.SinglePage, PageDisplayMode.Continuous })
        {
            vm.SetPageDisplayMode(mode);
            if (mode == PageDisplayMode.Continuous) vm.ZoomToPageZoom(2);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            FrameworkElement host = mode == PageDisplayMode.SinglePage ? workspace :
                Find<ContinuousPageSurface>(workspace).Single(c => c.IsLoaded && c.IsVisible &&
                    c.DataContext is ContinuousPageItemViewModel item && item.PageNumber == 1);
            var stage = (FrameworkElement)host.FindName(host == workspace ? "PageStage" : "SurfaceRoot");
            var origin = line.Atoms[0].Quad.Center;
            Point Position(FrameworkElement element) =>
                element.TranslatePoint(page.Space.ToView(origin, element.RenderSize), viewer);
            if (mode == PageDisplayMode.Continuous)
            {
                viewer.ScrollToHorizontalOffset(0);
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + Position(stage).Y - viewer.ViewportHeight * .36);
                await Settle();
                TestAssert.True(viewer.VerticalOffset > 50,
                    $"Continuous offset {viewer.VerticalOffset:F2}, viewport {viewer.ViewportHeight:F1}, stage {stage.RenderSize}, target {Position(stage)}");
            }
            await vm.SelectTextAsync(1, origin, line.Atoms[1].Quad.Center, page.Space.Size);
            await Settle();
            TestAssert.Equal("离线", vm.SelectedText);
            var start = page.Space.ToView(origin, stage.RenderSize);
            var end = page.Space.ToView(origin + new Vector(115, 93), stage.RenderSize);
            TestAssert.True(ScanSelectionDrag.Hit(vm, 1, start, stage.RenderSize),
                $"Start outside selection {mode}, at {start}, stage {stage.RenderSize}, editable={vm.CanRequestScanEdit}");
            TestAssert.True(!ScanSelectionDrag.Hit(vm, 1, end, stage.RenderSize), $"End inside original selection {mode}");
            await AreaPointer(host, stage, "DownAsync", start);
            TestAssert.True(Mouse.Captured is ScanSelectionDrag, $"Could not capture {mode} word drag. {Mouse.Captured}");
            var first = (ScanSelectionDrag)Mouse.Captured!;
            first.Preview(start + new Vector(1, 1));
            TestAssert.True(!first.Moving, $"Below-threshold drag moved in {mode}");
            first.Preview(end);
            TestAssert.True(first.Moving && !vm.HasUnsavedChanges,
                $"Preview failed {mode}, moving={first.Moving}, modified={vm.HasUnsavedChanges}, captured={Mouse.Captured}");
            Capture(layout, "word-ghost-" + mode);
            first.Cancel();
            await Settle();
            TestAssert.True(!vm.HasUnsavedChanges && !vm.IsPdfEditing && Mouse.Captured is not ScanSelectionDrag,
                $"Cancel left state in {mode}, modified={vm.HasUnsavedChanges}, editing={vm.IsPdfEditing}, captured={Mouse.Captured}");
            TestAssert.Equal("离线", vm.SelectedText);
            await AreaPointer(host, stage, "DownAsync", start);
            TestAssert.True(Mouse.Captured is ScanSelectionDrag,
                $"Retry did not capture {mode}, input={vm.InputTool}, modifiers={Keyboard.Modifiers}, mouse={Mouse.Captured}");
            var before = Position(stage);
            await ((ScanSelectionDrag)Mouse.Captured!).DropAsync(end);
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Text == "离线", vm.RecognitionMessage);
            var moved = vm.DraftBounds;
            if (mode == PageDisplayMode.Continuous)
            {
                var during = Position((FrameworkElement)workspace.FindName("PageStage"));
                Console.WriteLine($"WORD MOVE zoomed origin {before} -> {during}");
                TestAssert.True(Math.Abs((before - during).Y) < 3, "Page jumped while opening the moved word");
            }
            var offset = moved.TopLeft - vm.EditTarget!.Bounds.TopLeft;
            TestAssert.True((offset - new Vector(115, 93)).Length < .05, $"Unexpected drag {offset}");
            Capture(layout, "word-position-" + mode);
            TestAssert.True(vm.Undo() && !vm.HasEditTarget, "Moving a selection needs only one Undo.");
            TestAssert.True(vm.Redo() && vm.IsScanDraft && vm.DraftBounds == moved);
            if (mode == PageDisplayMode.SinglePage)
            {
                var input = Find<RichTextBox>(layout).Single(r => r.IsVisible);
                input.SelectAll();
                input.Selection.Text = "离线版";
                await Settle();
                var size = vm.BoxDraft!.Style.Size;
                var changed = vm.BoxDraft;
                var fit = Find<Button>(layout).Single(b => b.IsVisible && b.Name == "FitWidthButton");
                fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, fit));
                for (int i = 0; i < 30 && vm.BoxDraft!.Style.Size == size; i++) await Task.Delay(100);
                await Settle();
                TestAssert.True(vm.BoxDraft!.Text == "离线版" && vm.BoxDraft.Style.Size < size &&
                    vm.DraftBounds.Width == moved.Width && input.FontSize == vm.BoxDraft.Style.Size, vm.RecognitionMessage);
                Capture(layout, "word-fit");
                TestAssert.True(vm.Undo() && vm.BoxDraft == changed && input.FontSize == size);
                TestAssert.True(vm.Redo() && vm.BoxDraft!.Style.Size < size);
                TestAssert.True(vm.Undo() && vm.Undo() && vm.BoxDraft!.Text == "离线");
            }
            TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            vm.FinishEditing();
            await Settle();
            if (mode == PageDisplayMode.Continuous)
            {
                var surface = Find<ContinuousPageSurface>(workspace).Single(c => c.IsLoaded && c.IsVisible &&
                    c.DataContext is ContinuousPageItemViewModel { PageNumber: 1 });
                var after = Position((FrameworkElement)surface.FindName("SurfaceRoot"));
                TestAssert.True(Math.Abs((before - after).Y) < 3, $"Page moved after editing {before} -> {after}");
            }
            var placed = await vm.ReadTextPageAsync(1);
            TestAssert.True(placed!.Lines.Single(l => l.Text == "离线").Bounds.IntersectsWith(moved));
            TestAssert.True(placed.Lines.Single(l => l.Text == "识别中文").HasOcr);
            TestAssert.True(vm.HasUnsavedChanges && vm.Undo());
            await vm.ContentPreview;
            var restored = await vm.ReadTextPageAsync(1);
            TestAssert.Equal(1, restored!.Lines.Count(l => l.HasOcr && l.Text == line.Text));
            await Settle();
            TestAssert.True(!vm.HasUnsavedChanges && !vm.IsPdfEditing && vm.PageDisplayMode == mode);
            Console.WriteLine($"WORD MOVE {mode} shift={offset}, cancel and one-step undo/redo OK");
        }
        vm.ZoomToPageZoom(1);
        vm.SetPageDisplayMode(previousMode);
        await Settle();
    }

    private static async Task CheckTitleDrag(EditorLayout layout, EditorViewModel vm, string path)
    {
        vm.OpenDocument(path);
        vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        var index = (await vm.ReadTextPageAsync(1))!;
        var a = index.Lines.Single(l => l.Text.Contains("INTRODUCTION"));
        var b = index.Lines.Single(l => l.Text.Contains("ORGANIZATION"));
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        var stage = (FrameworkElement)workspace.FindName("PageStage");
        vm.SelectTool(EditorToolKind.Select);
        var origin = a.Atoms[0].Quad.Center;
        await vm.SelectTextAsync(1, origin, b.Atoms[^1].Quad.Center, index.Space.Size);
        await Settle();
        var start = index.Space.ToView(origin, stage.RenderSize);
        var end = index.Space.ToView(origin + new Vector(8, 192), stage.RenderSize);
        TestAssert.Equal(2, vm.ActiveTextRange!.Lines.Count);
        TestAssert.True(vm.EditNoticeAtBottom, "The OCR result notice would cover the selected heading");
        TestAssert.True(ScanSelectionDrag.Hit(vm, 1, start, stage.RenderSize));
        var voidPoint = new Point(a.Atoms[^1].Quad.Center.X, b.Atoms[^1].Quad.Center.Y);
        TestAssert.True(!ScanSelectionDrag.Hit(vm, 1, index.Space.ToView(voidPoint, stage.RenderSize), stage.RenderSize));
        await AreaPointer(workspace, stage, "DownAsync", start);
        var gesture = (ScanSelectionDrag)Mouse.Captured!;
        gesture.Preview(end);
        Capture(layout, "title-ghost");
        await gesture.DropAsync(end);
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Text == a.Text + "\n" + b.Text, vm.RecognitionMessage);
        TestAssert.True(!vm.CanFitOriginalWidth && vm.BoxDraft!.Style.Foreground.R > 160);
        Capture(layout, "title-moved");
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        vm.FinishEditing();
        await Settle();
        var output = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(output.Lines.Count(l => !l.HasOcr && l.Bounds.Y > 180) == 2);
        TestAssert.True(!output.Lines.Any(l => l.HasOcr && (l.Text == a.Text || l.Text == b.Text)));
        TestAssert.True(output.Lines.Any(l => l.HasOcr && l.Text.Contains("CCIT")));
        Capture(layout, "title-placed");
        TestAssert.True(vm.Undo());
        await vm.ContentPreview;
        var restored = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(!vm.HasUnsavedChanges && restored.Lines.Any(l => l.HasOcr && l.Text == a.Text) &&
            restored.Lines.Any(l => l.HasOcr && l.Text == b.Text));
        TestAssert.Same(job, vm.ActiveRecognition);
        Console.WriteLine("WORD MOVE heading: two complete rows, original colour, no duplicate, undo OK");
    }
}
