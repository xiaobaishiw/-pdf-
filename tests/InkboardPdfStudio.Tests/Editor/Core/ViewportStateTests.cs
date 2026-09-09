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
