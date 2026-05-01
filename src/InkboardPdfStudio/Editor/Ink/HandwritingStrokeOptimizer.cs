using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingStrokeOptimizer
{
    public static IReadOnlyList<HandwritingPoint> OptimizeForPersistence(IReadOnlyList<HandwritingPoint> points)
    {
        if (points.Count <= 2)
        {
            return points;
        }

        var optimized = new List<HandwritingPoint>(points.Count)
        {
            points[0],
        };

        for (var index = 1; index < points.Count - 1; index++)
        {
            var previous = points[index - 1];
            var current = points[index];
            var next = points[index + 1];

            if (ShouldKeepPoint(previous, current, next, index, points.Count))
            {
                optimized.Add(current);
            }
        }

        optimized.Add(points[^1]);
        return optimized;
    }

    private static bool ShouldKeepPoint(HandwritingPoint previous, HandwritingPoint current, HandwritingPoint next, int index, int totalCount)
    {
        if (index <= 1 || index >= totalCount - 2)
        {
            return true;
        }

        var previousPoint = new Point(previous.X, previous.Y);
        var currentPoint = new Point(current.X, current.Y);
        var nextPoint = new Point(next.X, next.Y);

        var distanceFromPrevious = Distance(previousPoint, currentPoint);
        var distanceToNext = Distance(currentPoint, nextPoint);
        if (distanceFromPrevious >= 3.2 || distanceToNext >= 3.2)
        {
            return true;
        }

        var pressureDelta = Math.Abs(current.Pressure - previous.Pressure) + Math.Abs(next.Pressure - current.Pressure);
        if (pressureDelta >= 0.16)
        {
            return true;
        }

        var deviation = DistanceToSegment(currentPoint, previousPoint, nextPoint);
        if (deviation >= 0.55)
        {
            return true;
        }

        var angleDelta = AngleDelta(previousPoint, currentPoint, nextPoint);
        return angleDelta >= 0.2;
    }

    private static double Distance(Point left, Point right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private static double DistanceToSegment(Point point, Point start, Point end)
    {
        var segmentX = end.X - start.X;
        var segmentY = end.Y - start.Y;
        var segmentLengthSquared = (segmentX * segmentX) + (segmentY * segmentY);
        if (segmentLengthSquared <= double.Epsilon)
        {
            return Distance(point, start);
        }

        var projection = ((point.X - start.X) * segmentX + (point.Y - start.Y) * segmentY) / segmentLengthSquared;
        var clampedProjection = Math.Clamp(projection, 0.0, 1.0);
        var projectedPoint = new Point(start.X + (segmentX * clampedProjection), start.Y + (segmentY * clampedProjection));
        return Distance(point, projectedPoint);
    }

    private static double AngleDelta(Point previous, Point current, Point next)
    {
        var incoming = new Vector(current.X - previous.X, current.Y - previous.Y);
        var outgoing = new Vector(next.X - current.X, next.Y - current.Y);
        if (incoming.LengthSquared < double.Epsilon || outgoing.LengthSquared < double.Epsilon)
        {
            return 0;
        }

        incoming.Normalize();
        outgoing.Normalize();
        var dot = Math.Clamp(Vector.Multiply(incoming, outgoing), -1.0, 1.0);
        return Math.Acos(dot);
    }
}
