using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static class ContinuousZoomLayoutTests
{
    public static void Run()
    {
        var pages = new[]
        {
            new ContinuousPageItemViewModel(1) { LayoutWidth = 600, LayoutHeight = 800 },
            new ContinuousPageItemViewModel(2) { LayoutWidth = 480, LayoutHeight = 640 }
        };
        pages[0].PageImage = new DrawingImage(new GeometryDrawing(Brushes.White, null,
            new RectangleGeometry(new Rect(0, 0, 6, 8))));
        var sheet = new FrameworkElementFactory(typeof(ContinuousPageSurface));
        sheet.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 8, 8, 12));
        sheet.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        var list = new ItemsControl
        {
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(PageVirtualizingStackPanel))),
            ItemTemplate = new DataTemplate { VisualTree = sheet },
            ItemsSource = pages
        };
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        var viewport = new ScrollViewer
        {
            Content = list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var bounds = new Rect(0, 0, 1024, 540);
        viewport.Measure(bounds.Size);
        viewport.Arrange(bounds);
        viewport.UpdateLayout();

        // A fixed viewport is important: a resize or an explicit InvalidateMeasure
        // would accidentally repair the stale extent that this test should catch.
        var panel = Find<PageVirtualizingStackPanel>(list)!;
        var page = Find<ContinuousPageSurface>(panel)!;
        foreach (var scale in new[] { 1.0, 1.15, 1.75, 2.5, 0.65, 1.5, 1.0 })
        {
            foreach (var item in pages) item.DisplayScale = scale;
            viewport.UpdateLayout();

            var paper = (Grid)((Border)page.Content).Child;
            var image = paper.Children.OfType<Image>().Single();
            var ink = Find<InkCanvas>(page)!;
            var inkBounds = ink.TransformToVisual(paper).TransformBounds(new Rect(ink.RenderSize));
            Near(pages[0].DisplayWidth, paper.ActualWidth, "Paper width", scale);
            Near(pages[0].DisplayHeight, paper.ActualHeight, "Paper height", scale);
            Near(paper.ActualWidth, page.ActualWidth - 2, "Unclipped frame width", scale);
            Near(paper.ActualHeight, page.ActualHeight - 2, "Unclipped frame height", scale);
            Near(paper.ActualWidth, image.ActualWidth, "PDF width", scale);
            Near(paper.ActualHeight, image.ActualHeight, "PDF height", scale);
            Near(paper.ActualWidth, inkBounds.Width, "Ink width", scale);
            Near(paper.ActualHeight, inkBounds.Height, "Ink height", scale);
            Near(pages.Max(p => p.DisplayWidth) + 18, panel.DesiredSize.Width, "Stack width", scale);
            Near(pages.Sum(p => p.DisplayHeight + 22), viewport.ExtentHeight, "Scroll height", scale);
            Near(Math.Max(0, panel.DesiredSize.Width - viewport.ViewportWidth), viewport.ScrollableWidth,
                "Horizontal scroll range", scale);
        }
    }

    private static void Near(double expected, double actual, string what, double scale)
        => TestAssert.True(Math.Abs(expected - actual) < 0.01, $"{what} at {scale}: expected {expected}, got {actual}");

    private static T? Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (Find<T>(child) is { } nested) return nested;
        }
        return null;
    }
}
