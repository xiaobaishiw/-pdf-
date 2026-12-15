using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseAreaSelection(EditorLayout layout, EditorViewModel vm)
    {
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        var viewer = (ScrollViewer)workspace.FindName("PageScrollViewer");
        var split = Find<RecognitionOptions>(layout).Single(c => c.IsVisible);
        var button = Find<Button>(split).Single();
        var menu = button.ContextMenu!;
        var busy = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsOcrBusy) && vm.IsOcrBusy) busy++;
        };

        await Check(PageDisplayMode.Continuous, 1);
        await Check(PageDisplayMode.Continuous, 1, retry: true);
        await Check(PageDisplayMode.Continuous, 1, number: 2, cold: true);
        await Check(PageDisplayMode.Continuous, 1, number: 2);
        TestAssert.Equal(2, vm.CurrentPageNumber);
        vm.SelectPage(1);
        await Settle();
        TestAssert.True(viewer.VerticalOffset < 16, "Explicit navigation back to page 1 was suppressed.");
        await Check(PageDisplayMode.Continuous, 3);
        await Check(PageDisplayMode.SinglePage, 3);

        async Task Check(PageDisplayMode mode, double zoom, int number = 1, bool retry = false, bool cold = false)
        {
            var tag = retry ? "retryRegion" : "region";
            var region = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Tag, tag));
            vm.SetPageDisplayMode(mode);
            vm.ZoomToPageZoom(zoom);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var continuous = mode == PageDisplayMode.Continuous;
            FrameworkElement host = continuous ? Find<ContinuousPageSurface>(workspace)
                .Single(c => c.IsLoaded && c.IsVisible && c.DataContext is ContinuousPageItemViewModel item && item.PageNumber == number) : workspace;
            var root = (FrameworkElement)host.FindName(continuous ? "SurfaceRoot" : "PageStage");
            var page = (await vm.ReadTextPageAsync(number))!;
            var expectedText = number == 1 ? "繁體中文圖片資訊" : "第二页扫描文字";
            var box = number == 1 ? Rect.Inflate(page.Lines.Single(l => l.Text.Contains(expectedText)).Bounds, 4, 4)
                                  : new Rect(1, 1, 260, 47);
            var bounds = page.Space.ToView(box, root.RenderSize);
            var at = root.TranslatePoint(bounds.TopLeft, viewer);
            viewer.ScrollToVerticalOffset(number == 2 ? viewer.ScrollableHeight - 3 :
                zoom == 1 ? 72 : viewer.VerticalOffset + at.Y - viewer.ViewportHeight * .46);
            viewer.ScrollToHorizontalOffset(46);
            await Settle();
            var expected = new Point(viewer.HorizontalOffset, viewer.VerticalOffset);
            if (cold) TestAssert.Equal(1, vm.CurrentPageNumber);
            var previousBusy = busy;
            var previousJob = vm.ActiveRecognition;
            TestAssert.True(expected.Y > 20 && (zoom == 1 || expected.X > 0), $"Missing scroll range {expected} in {mode}");
            var moves = new List<Point>();
            void Moved(object sender, ScrollChangedEventArgs e)
            {
                if (e.OriginalSource == viewer && (e.HorizontalChange != 0 || e.VerticalChange != 0))
                    moves.Add(new Point(e.HorizontalOffset, e.VerticalOffset));
            }
            viewer.ScrollChanged += Moved;
            try
            {
                button.Focus();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                region.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, region));
                menu.IsOpen = false;
                await Settle();
                TestAssert.True(vm.IsChoosingOcrArea);
                var start = bounds.BottomRight;
                var end = bounds.TopLeft;
                var point = root.TranslatePoint(start, viewer);
                await AreaPointer(host, root, "DownAsync", start);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                TestAssert.True(root.IsMouseCaptured);
                TestAssert.Equal(point, root.TranslatePoint(start, viewer), "Drift under pointer during mouse down.");
                await AreaPointer(host, root, "Move", end);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await AreaPointer(host, root, "UpAsync", end);
                await vm.ActiveRecognition;
                await Settle();
                Console.WriteLine($"OCRTEST area {mode} zoom={zoom} page={number} action={tag} offset={expected} changes={moves.Count} busy={busy - previousBusy} text={vm.SelectedText}");
                TestAssert.Equal(0, moves.Count, $"{mode} jumped during selection: {string.Join(" / ", moves)}");
                TestAssert.Equal(point, root.TranslatePoint(start, viewer));
                if (!retry && !cold)
                {
                    TestAssert.Same(previousJob, vm.ActiveRecognition);
                    TestAssert.Same(page, (await vm.ReadTextPageAsync(number))!);
                }
                TestAssert.Equal(retry || cold ? 1 : 0, busy - previousBusy);
                TestAssert.Equal(number, vm.CurrentPageNumber);
                TestAssert.Equal(expectedText, vm.SelectedText);
                TestAssert.True(!vm.IsChoosingOcrArea && !vm.IsOcrBusy);
                var tools = Find<TextActionBar>(layout).Single(t => t.IsVisible);
                var overlay = new Rect(tools.TranslatePoint(new Point(), root), tools.RenderSize);
                foreach (var quad in vm.ActiveTextRange!.Quads)
                    TestAssert.True(!overlay.IntersectsWith(page.Space.ToView(quad.Bounds, root.RenderSize)),
                        $"Toolbar {overlay} obscures selected text on page {number}.");
                if (number == 1) TestAssert.Equal(23d, tools.Margin.Bottom);
                if (!retry && !cold) Capture(layout, $"area-{mode}-{zoom}-p{number}");
            }
            finally
            {
                viewer.ScrollChanged -= Moved;
                menu.IsOpen = false;
                if (root.IsMouseCaptured) root.ReleaseMouseCapture();
            }
            vm.ClearTextRange();
        }
    }

    // Feed deterministic page-relative points to the same WPF handlers as a drag,
    // without moving the user's mouse or depending on desktop coordinates.
    private static async Task AreaPointer(FrameworkElement host, FrameworkElement root, string operation, Point point)
    {
        var name = host is PdfWorkspace ? "HandlePageStagePointer" : "HandlePointer";
        var handler = host.GetType().GetMethod(name + operation, BindingFlags.Instance | BindingFlags.NonPublic)!;
        MouseEventArgs e = operation == "Move" ? new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) :
            new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left);
        e.RoutedEvent = operation switch
        {
            "Move" => Mouse.PreviewMouseMoveEvent,
            "DownAsync" => Mouse.PreviewMouseDownEvent,
            _ => Mouse.PreviewMouseUpEvent
        };
        e.Source = root;
        if (handler.Invoke(host, [point, null, e]) is Task task) await task;
    }
}
