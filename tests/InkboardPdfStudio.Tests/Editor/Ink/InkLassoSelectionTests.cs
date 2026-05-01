using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class InkLassoSelectionTests
{
    public static void Run()
    {
        SelectStrokes_ShouldReturnOnlyStrokesInsideTheFreeformLasso();
    }

    private static void SelectStrokes_ShouldReturnOnlyStrokesInsideTheFreeformLasso()
    {
        var insideStroke = CreateStroke(new[]
        {
            new Point(32, 42),
            new Point(74, 58),
            new Point(108, 72),
        });
        var outsideStroke = CreateStroke(new[]
        {
            new Point(240, 220),
            new Point(280, 240),
            new Point(320, 260),
        });

        var strokes = new StrokeCollection { insideStroke, outsideStroke };
        var lasso = new[]
        {
            new Point(10, 10),
            new Point(160, 10),
            new Point(160, 140),
            new Point(10, 140),
            new Point(10, 10),
        };

        var selected = InkLassoSelection.SelectStrokes(strokes, lasso, 80);

        TestAssert.Equal(1, selected.Count);
        TestAssert.Same(insideStroke, selected[0]);
    }

    private static Stroke CreateStroke(IEnumerable<Point> points)
    {
        var stylusPoints = new StylusPointCollection();
        foreach (var point in points)
        {
            stylusPoints.Add(new StylusPoint(point.X, point.Y));
        }

        var stroke = new Stroke(stylusPoints);
        stroke.DrawingAttributes.Width = 4;
        stroke.DrawingAttributes.Height = 4;
        stroke.DrawingAttributes.FitToCurve = true;
        return stroke;
    }
}
