using System.Windows;
using System.Windows.Ink;

namespace InkboardPdfStudio.Editor.Ink;

public static class InkLassoSelection
{
    public static StrokeCollection SelectStrokes(StrokeCollection strokes, IReadOnlyList<Point> lassoPoints, int percentageWithinLasso = 80)
    {
        if (strokes is null || lassoPoints is null || lassoPoints.Count < 3)
        {
            return new StrokeCollection();
        }

        return strokes.HitTest(lassoPoints, percentageWithinLasso);
    }
}
