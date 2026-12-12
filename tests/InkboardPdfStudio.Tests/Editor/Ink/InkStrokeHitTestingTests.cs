using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class InkStrokeHitTestingTests
{
    public static void Run()
    {
        IsHit_ShouldMatchAnEndpoint();
        IsHit_ShouldMatchTheMiddleOfASparseSegment();
        IsHit_ShouldRespectStrokeAndEraserRadius();
        IsHit_ShouldRejectDistantPointsAndInvalidCoordinates();
    }

    private static void IsHit_ShouldMatchAnEndpoint()
    {
        var stroke = CreateStroke(new Point(10, 10), new Point(40, 10));

        TestAssert.True(InkStrokeHitTesting.IsHit(stroke, new Point(10, 10), 4));
    }

    private static void IsHit_ShouldMatchTheMiddleOfASparseSegment()
    {
        var stroke = CreateStroke(new Point(0, 0), new Point(100, 0));

        TestAssert.True(
            InkStrokeHitTesting.IsHit(stroke, new Point(50, 2), 4),
            "A sparse stroke must be hittable along its segment, not only at stored points.");
    }

    private static void IsHit_ShouldRespectStrokeAndEraserRadius()
    {
        var stroke = CreateStroke(new Point(0, 0), new Point(100, 0));
        stroke.DrawingAttributes.Width = 10;
        stroke.DrawingAttributes.Height = 10;

        TestAssert.True(InkStrokeHitTesting.IsHit(stroke, new Point(50, 6), 4));
        TestAssert.True(!InkStrokeHitTesting.IsHit(stroke, new Point(50, 20), 4));
    }

    private static void IsHit_ShouldRejectDistantPointsAndInvalidCoordinates()
    {
        var stroke = CreateStroke(new Point(0, 0), new Point(10, 0));

        TestAssert.True(!InkStrokeHitTesting.IsHit(stroke, new Point(100, 100), 4));
        TestAssert.True(!InkStrokeHitTesting.IsHit(stroke, new Point(double.NaN, 0), 4));
    }

    private static Stroke CreateStroke(params Point[] points)
    {
        var stylusPoints = new StylusPointCollection();
        foreach (var point in points)
        {
            stylusPoints.Add(new StylusPoint(point.X, point.Y));
        }

        var stroke = new Stroke(stylusPoints);
        stroke.DrawingAttributes.Width = 2;
        stroke.DrawingAttributes.Height = 2;
        return stroke;
    }
}
