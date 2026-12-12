using System.Windows;
using System.Windows.Ink;

namespace InkboardPdfStudio.Editor.Ink;

public static class InkStrokeHitTesting
{
    public static bool IsHit(Stroke stroke, Point point, double eraserDiameter)
    {
        if (stroke.StylusPoints.Count == 0 || !IsFinite(point))
        {
            return false;
        }

        var eraserRadius = Math.Max(0.25, eraserDiameter * 0.5);
        var drawingRadius = Math.Max(
            0.25,
            Math.Max(stroke.DrawingAttributes.Width, stroke.DrawingAttributes.Height) * 0.5);
        var hitRadiusSquared = Math.Pow(eraserRadius + drawingRadius, 2);
        var previous = new Point(stroke.StylusPoints[0].X, stroke.StylusPoints[0].Y);

        if (DistanceSquared(previous, point) <= hitRadiusSquared)
        {
            return true;
        }

        for (var index = 1; index < stroke.StylusPoints.Count; index++)
        {
            var current = new Point(stroke.StylusPoints[index].X, stroke.StylusPoints[index].Y);
            if (DistanceToSegmentSquared(point, previous, current) <= hitRadiusSquared)
            {
                return true;
            }

            previous = current;
        }

        return false;
    }

    private static bool IsFinite(Point point)
        => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static double DistanceToSegmentSquared(Point point, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= double.Epsilon)
        {
            return DistanceSquared(point, start);
        }

        var projection = ((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared;
        projection = Math.Clamp(projection, 0, 1);
        var nearest = new Point(start.X + projection * dx, start.Y + projection * dy);
        return DistanceSquared(point, nearest);
    }

    private static double DistanceSquared(Point left, Point right)
    {
        var dx = left.X - right.X;
        var dy = left.Y - right.Y;
        return dx * dx + dy * dy;
    }
}
