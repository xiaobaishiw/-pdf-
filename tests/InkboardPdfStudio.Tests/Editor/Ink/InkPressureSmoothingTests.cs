using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class InkPressureSmoothingTests
{
    public static void Run()
    {
        Apply_ShouldKeepEndpointsAndSoftenMiddlePoint();
        Apply_ShouldIgnoreUniformPressure();
        Apply_ShouldIgnoreHighlighterStrokes();
    }

    private static void Apply_ShouldKeepEndpointsAndSoftenMiddlePoint()
    {
        var stroke = CreateStroke(0.1f, 0.9f, 0.1f, 1.0f);

        var changed = InkPressureSmoothing.Apply(stroke);

        TestAssert.True(changed, "A varying pen stroke should be smoothed.");
        TestAssert.True(Math.Abs(stroke.StylusPoints[0].PressureFactor - 0.1f) < 0.0001);
        TestAssert.True(Math.Abs(stroke.StylusPoints[^1].PressureFactor - 1.0f) < 0.0001);
        TestAssert.True(
            stroke.StylusPoints[1].PressureFactor < 0.9f &&
            stroke.StylusPoints[1].PressureFactor > 0.1f,
            "The isolated pressure spike should be softened by the centered window.");
    }

    private static void Apply_ShouldIgnoreUniformPressure()
    {
        var stroke = CreateStroke(0.5f, 0.5f, 0.5f, 0.5f);

        TestAssert.True(!InkPressureSmoothing.Apply(stroke), "Uniform pressure has nothing to smooth.");
    }

    private static void Apply_ShouldIgnoreHighlighterStrokes()
    {
        var stroke = CreateStroke(0.1f, 0.9f, 0.2f, 0.8f);
        stroke.DrawingAttributes.IsHighlighter = true;

        TestAssert.True(!InkPressureSmoothing.Apply(stroke), "Highlighter strokes should keep their original pressure.");
    }

    private static Stroke CreateStroke(params float[] pressures)
    {
        var points = new StylusPointCollection();
        for (var index = 0; index < pressures.Length; index++)
        {
            points.Add(new StylusPoint(index * 10, 10, pressures[index]));
        }

        return new Stroke(points)
        {
            DrawingAttributes = new DrawingAttributes
            {
                Width = 4,
                Height = 4,
                IgnorePressure = false,
            },
        };
    }
}
