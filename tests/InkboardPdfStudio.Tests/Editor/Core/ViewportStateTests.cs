using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Editor.Core;

public static class ViewportStateTests
{
    public static void Run()
    {
        Default_UsesExpectedInitialValues();
        ZoomBy_ClampsToUpperBound();
        ZoomBy_ClampsToLowerBound();
        PanBy_AddsOffsets();
        PageZoom_ShouldScaleOnlyPaperCoordinates();
    }

    private static void PageZoom_ShouldScaleOnlyPaperCoordinates()
    {
        var initial = new Size(600, 800);
        var enlarged = new Size(900, 1200);
        var inside = PageZoomAnchor.Capture(new Point(150, 600), initial);
        TestAssert.Equal(new Point(225, 900), inside.Resolve(enlarged));

        var gap = PageZoomAnchor.Capture(new Point(-12, 809), initial);
        TestAssert.Equal(new Point(-12, 1209), gap.Resolve(enlarged));
        TestAssert.Equal(new Point(-12, 409), gap.Resolve(new Size(300, 400)));
        var edge = PageZoomAnchor.Capture(new Point(620, -7), initial);
        TestAssert.Equal(new Point(920, -7), edge.Resolve(enlarged));
    }

    private static void Default_UsesExpectedInitialValues()
    {
        var state = ViewportState.Default;

        TestAssert.Equal(1.0, state.Zoom);
        TestAssert.Equal(0.0, state.OffsetX);
        TestAssert.Equal(0.0, state.OffsetY);
    }

    private static void ZoomBy_ClampsToUpperBound()
    {
        var state = ViewportState.Default.ZoomBy(100.0);

        TestAssert.Equal(15.0, state.Zoom);
    }

    private static void ZoomBy_ClampsToLowerBound()
    {
        var state = ViewportState.Default.ZoomBy(0.01);

        TestAssert.Equal(0.25, state.Zoom);
    }

    private static void PanBy_AddsOffsets()
    {
        var state = ViewportState.Default.PanBy(24.5, -12.0);

        TestAssert.Equal(24.5, state.OffsetX);
        TestAssert.Equal(-12.0, state.OffsetY);
    }
}
