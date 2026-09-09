using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public enum StrokePredictionKind
{
    Line,
    Rectangle,
    Ellipse,
    Triangle,
    Diamond,
    Arrow,
    Pentagon,
    Hexagon,
    Star,
}

public sealed record StrokePredictionResult(
    StrokePredictionKind Kind,
    IReadOnlyList<Point> Points);

public static class StrokePrediction
{
    public static bool ShouldPreserveCorners(StrokePredictionKind kind)
        => kind is StrokePredictionKind.Rectangle
            or StrokePredictionKind.Triangle
            or StrokePredictionKind.Diamond
            or StrokePredictionKind.Arrow
            or StrokePredictionKind.Pentagon
            or StrokePredictionKind.Hexagon
            or StrokePredictionKind.Star;

    public static StrokePredictionResult? TryPredict(IReadOnlyList<Point> points)
    {
        if (points is null || points.Count < 4)
        {
            return null;
        }

        var bounds = GetBounds(points);
        if (bounds.Width < 6 && bounds.Height < 6)
        {
            return null;
        }

        if (TryPredictLine(points, out var line))
        {
            return line;
        }

        if (TryPredictArrow(points, out var arrow))
        {
            return arrow;
        }

        if (!IsClosedPath(points, bounds))
        {
            return null;
        }

        if (TryPredictRectangle(points, bounds, out var rectangle))
        {
            return rectangle;
        }

        if (TryPredictPolygon(points, bounds, out var polygon))
        {
            return polygon;
        }

        return TryPredictEllipse(points, bounds, out var ellipse) ? ellipse : null;
    }

    private static bool TryPredictLine(IReadOnlyList<Point> points, out StrokePredictionResult? result)
    {
        result = null;
        var start = points[0];
        var end = points[^1];
        var directDistance = Distance(start, end);
        if (directDistance < 12)
        {
            return false;
        }

        var pathLength = 0.0;
        var maximumDeviation = 0.0;
        for (var index = 1; index < points.Count; index++)
        {
            pathLength += Distance(points[index - 1], points[index]);
            maximumDeviation = Math.Max(
                maximumDeviation,
                DistanceToSegment(points[index], start, end));
        }

        var tolerance = Math.Max(7.0, directDistance * 0.12);
        if (maximumDeviation > tolerance || pathLength / directDistance > 1.28)
        {
            return false;
        }

        result = new StrokePredictionResult(
            StrokePredictionKind.Line,
            new[] { start, end });
        return true;
    }

    private static bool TryPredictArrow(
        IReadOnlyList<Point> points,
        out StrokePredictionResult? result)
    {
        result = null;
        if (points.Count < 6)
        {
            return false;
        }

        var tail = points[0];
        var tipIndex = 1;
        var shaftLength = 0.0;
        for (var index = 1; index < points.Count; index++)
        {
            var distance = Distance(tail, points[index]);
            if (distance > shaftLength)
            {
                shaftLength = distance;
                tipIndex = index;
            }
        }

        if (shaftLength < 24 || tipIndex < 2 || points.Count - tipIndex < 3)
        {
            return false;
        }

        var tip = points[tipIndex];
        var maximumShaftDeviation = 0.0;
        var shaftPathLength = 0.0;
        for (var index = 1; index <= tipIndex; index++)
        {
            shaftPathLength += Distance(points[index - 1], points[index]);
            maximumShaftDeviation = Math.Max(
                maximumShaftDeviation,
                DistanceToSegment(points[index], tail, tip));
        }

        if (maximumShaftDeviation > Math.Max(7.0, shaftLength * 0.11) ||
            shaftPathLength / shaftLength > 1.25)
        {
            return false;
        }

        var directionX = (tip.X - tail.X) / shaftLength;
        var directionY = (tip.Y - tail.Y) / shaftLength;
        var backX = -directionX;
        var backY = -directionY;
        Point? positiveWing = null;
        Point? negativeWing = null;
        var positiveScore = 0.0;
        var negativeScore = 0.0;

        for (var index = tipIndex + 1; index < points.Count; index++)
        {
            var deltaX = points[index].X - tip.X;
            var deltaY = points[index].Y - tip.Y;
            var backwardDistance = (deltaX * backX) + (deltaY * backY);
            var sideDistance = (backX * deltaY) - (backY * deltaX);
            if (backwardDistance < shaftLength * 0.08 ||
                backwardDistance > shaftLength * 0.62 ||
                Math.Abs(sideDistance) < shaftLength * 0.035)
            {
                continue;
            }

            var score = backwardDistance + Math.Abs(sideDistance);
            if (sideDistance > 0 && score > positiveScore)
            {
                positiveWing = points[index];
                positiveScore = score;
            }
            else if (sideDistance < 0 && score > negativeScore)
            {
                negativeWing = points[index];
                negativeScore = score;
            }
        }

        if (positiveWing is null || negativeWing is null)
        {
            return false;
        }

        var positiveBack = ProjectBackward(positiveWing.Value, tip, backX, backY);
        var negativeBack = ProjectBackward(negativeWing.Value, tip, backX, backY);
        var headLength = (positiveBack + negativeBack) / 2;
        var positiveSide = Math.Abs(ProjectSideways(positiveWing.Value, tip, backX, backY));
        var negativeSide = Math.Abs(ProjectSideways(negativeWing.Value, tip, backX, backY));
        var headHalfWidth = (positiveSide + negativeSide) / 2;
        if (headLength < 4 || headHalfWidth < 3 ||
            headLength > shaftLength * 0.62 || headHalfWidth > shaftLength * 0.5)
        {
            return false;
        }

        var normalX = -directionY;
        var normalY = directionX;
        var firstWing = new Point(
            tip.X + (backX * headLength) + (normalX * headHalfWidth),
            tip.Y + (backY * headLength) + (normalY * headHalfWidth));
        var secondWing = new Point(
            tip.X + (backX * headLength) - (normalX * headHalfWidth),
            tip.Y + (backY * headLength) - (normalY * headHalfWidth));

        result = new StrokePredictionResult(
            StrokePredictionKind.Arrow,
            new[] { tail, tip, firstWing, tip, secondWing });
        return true;
    }

    private static double ProjectBackward(Point point, Point tip, double backX, double backY)
        => ((point.X - tip.X) * backX) + ((point.Y - tip.Y) * backY);

    private static double ProjectSideways(Point point, Point tip, double backX, double backY)
        => (backX * (point.Y - tip.Y)) - (backY * (point.X - tip.X));

    private static bool TryPredictRectangle(
        IReadOnlyList<Point> points,
        Rect bounds,
        out StrokePredictionResult? result)
    {
        result = null;
        var perimeter = 2 * (bounds.Width + bounds.Height);
        var pathLength = GetPathLength(points);
        var tolerance = Math.Max(8.0, Math.Min(bounds.Width, bounds.Height) * 0.18);
        var edgeHits = new bool[4];
        var cornerHits = new bool[4];
        var cornerTolerance = Math.Max(12.0, Math.Min(bounds.Width, bounds.Height) * 0.22);
        var corners = new[]
        {
            new Point(bounds.Left, bounds.Top),
            new Point(bounds.Right, bounds.Top),
            new Point(bounds.Right, bounds.Bottom),
            new Point(bounds.Left, bounds.Bottom),
        };

        foreach (var point in points)
        {
            var distanceToEdge = Math.Min(
                Math.Min(Math.Abs(point.X - bounds.Left), Math.Abs(point.X - bounds.Right)),
                Math.Min(Math.Abs(point.Y - bounds.Top), Math.Abs(point.Y - bounds.Bottom)));

            if (distanceToEdge > tolerance)
            {
                return false;
            }

            if (Math.Abs(point.X - bounds.Left) <= tolerance)
            {
                edgeHits[0] = true;
            }

            if (Math.Abs(point.X - bounds.Right) <= tolerance)
            {
                edgeHits[1] = true;
            }

            if (Math.Abs(point.Y - bounds.Top) <= tolerance)
            {
                edgeHits[2] = true;
            }

            if (Math.Abs(point.Y - bounds.Bottom) <= tolerance)
            {
                edgeHits[3] = true;
            }

            for (var cornerIndex = 0; cornerIndex < corners.Length; cornerIndex++)
            {
                if (Distance(point, corners[cornerIndex]) <= cornerTolerance)
                {
                    cornerHits[cornerIndex] = true;
                }
            }
        }

        if (edgeHits.Any(hit => !hit) ||
            cornerHits.Any(hit => !hit) ||
            pathLength < perimeter * 0.62 ||
            pathLength > perimeter * 1.65)
        {
            return false;
        }

        result = new StrokePredictionResult(
            StrokePredictionKind.Rectangle,
            new[]
            {
                new Point(bounds.Left, bounds.Top),
                new Point(bounds.Right, bounds.Top),
                new Point(bounds.Right, bounds.Bottom),
                new Point(bounds.Left, bounds.Bottom),
                new Point(bounds.Left, bounds.Top),
            });
        return true;
    }

    private static bool TryPredictEllipse(
        IReadOnlyList<Point> points,
        Rect bounds,
        out StrokePredictionResult? result)
    {
        result = null;
        if (bounds.Width < 12 || bounds.Height < 12)
        {
            return false;
        }

        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        var radiusX = bounds.Width / 2;
        var radiusY = bounds.Height / 2;
        var totalError = 0.0;
        var maximumError = 0.0;

        foreach (var point in points)
        {
            var normalizedX = (point.X - center.X) / radiusX;
            var normalizedY = (point.Y - center.Y) / radiusY;
            var error = Math.Abs(Math.Sqrt((normalizedX * normalizedX) + (normalizedY * normalizedY)) - 1.0);
            totalError += error;
            maximumError = Math.Max(maximumError, error);
        }

        var averageError = totalError / points.Count;
        if (averageError > 0.28 || maximumError > 0.55)
        {
            return false;
        }

        var startAngle = Math.Atan2(
            (points[0].Y - center.Y) / radiusY,
            (points[0].X - center.X) / radiusX);
        var predictedPoints = new List<Point>(49);
        for (var index = 0; index <= 48; index++)
        {
            var angle = startAngle + (Math.PI * 2 * index / 48);
            predictedPoints.Add(new Point(
                center.X + (Math.Cos(angle) * radiusX),
                center.Y + (Math.Sin(angle) * radiusY)));
        }

        result = new StrokePredictionResult(StrokePredictionKind.Ellipse, predictedPoints);
        return true;
    }

    private static bool TryPredictPolygon(
        IReadOnlyList<Point> points,
        Rect bounds,
        out StrokePredictionResult? result)
    {
        result = null;
        var diagonal = Math.Sqrt((bounds.Width * bounds.Width) + (bounds.Height * bounds.Height));
        foreach (var toleranceRatio in new[] { 0.025, 0.04, 0.06, 0.08 })
        {
            var vertices = ExtractPolygonVertices(points, Math.Max(2.5, diagonal * toleranceRatio));
            if (vertices.Count < 3 || vertices.Count > 12 ||
                !TryClassifyPolygon(vertices, bounds, out var kind) ||
                !PathFollowsPolygon(points, vertices, diagonal))
            {
                continue;
            }

            var predictedPoints = vertices.Concat(new[] { vertices[0] }).ToArray();
            result = new StrokePredictionResult(kind, predictedPoints);
            return true;
        }

        return false;
    }

    private static IReadOnlyList<Point> ExtractPolygonVertices(
        IReadOnlyList<Point> points,
        double tolerance)
    {
        var loop = new List<Point>(points.Count + 1);
        foreach (var point in points)
        {
            if (loop.Count == 0 || Distance(loop[^1], point) >= 0.75)
            {
                loop.Add(point);
            }
        }

        if (loop.Count < 3)
        {
            return Array.Empty<Point>();
        }

        if (Distance(loop[0], loop[^1]) > 0.5)
        {
            loop.Add(loop[0]);
        }
        else
        {
            loop[^1] = loop[0];
        }

        var simplified = SimplifyPolyline(loop, tolerance).ToList();
        if (simplified.Count > 1 && Distance(simplified[0], simplified[^1]) <= tolerance * 2)
        {
            simplified.RemoveAt(simplified.Count - 1);
        }

        RemoveWeakCyclicCorners(simplified);
        return simplified;
    }

    private static IReadOnlyList<Point> SimplifyPolyline(IReadOnlyList<Point> points, double tolerance)
    {
        if (points.Count <= 2)
        {
            return points.ToArray();
        }

        var keep = new bool[points.Count];
        keep[0] = true;
        keep[^1] = true;
        SimplifySection(points, 0, points.Count - 1, tolerance, keep);
        return points.Where((_, index) => keep[index]).ToArray();
    }

    private static void SimplifySection(
        IReadOnlyList<Point> points,
        int startIndex,
        int endIndex,
        double tolerance,
        bool[] keep)
    {
        if (endIndex <= startIndex + 1)
        {
            return;
        }

        var farthestIndex = -1;
        var farthestDistance = 0.0;
        for (var index = startIndex + 1; index < endIndex; index++)
        {
            var distance = DistanceToSegment(points[index], points[startIndex], points[endIndex]);
            if (distance > farthestDistance)
            {
                farthestDistance = distance;
                farthestIndex = index;
            }
        }

        if (farthestIndex < 0 || farthestDistance <= tolerance)
        {
            return;
        }

        keep[farthestIndex] = true;
        SimplifySection(points, startIndex, farthestIndex, tolerance, keep);
        SimplifySection(points, farthestIndex, endIndex, tolerance, keep);
    }

    private static void RemoveWeakCyclicCorners(List<Point> vertices)
    {
        var removed = true;
        while (removed && vertices.Count > 3)
        {
            removed = false;
            for (var index = 0; index < vertices.Count; index++)
            {
                var previous = vertices[(index - 1 + vertices.Count) % vertices.Count];
                var current = vertices[index];
                var next = vertices[(index + 1) % vertices.Count];
                if (GetInteriorAngleDegrees(previous, current, next) < 166)
                {
                    continue;
                }

                vertices.RemoveAt(index);
                removed = true;
                break;
            }
        }
    }

    private static bool TryClassifyPolygon(
        IReadOnlyList<Point> vertices,
        Rect bounds,
        out StrokePredictionKind kind)
    {
        kind = default;
        var area = Math.Abs(GetSignedArea(vertices));
        if (area < Math.Max(24, bounds.Width * bounds.Height * 0.2))
        {
            return false;
        }

        if (IsStar(vertices))
        {
            kind = StrokePredictionKind.Star;
            return true;
        }

        if (!IsConvex(vertices) || !HasReasonableSides(vertices))
        {
            return false;
        }

        if (vertices.Count == 3)
        {
            kind = StrokePredictionKind.Triangle;
            return true;
        }

        if (vertices.Count == 4)
        {
            if (IsDiamond(vertices))
            {
                kind = StrokePredictionKind.Diamond;
                return true;
            }

            if (IsRectangle(vertices))
            {
                kind = StrokePredictionKind.Rectangle;
                return true;
            }

            return false;
        }

        if (vertices.Count == 5)
        {
            kind = StrokePredictionKind.Pentagon;
            return true;
        }

        if (vertices.Count == 6)
        {
            kind = StrokePredictionKind.Hexagon;
            return true;
        }

        return false;
    }

    private static bool PathFollowsPolygon(
        IReadOnlyList<Point> points,
        IReadOnlyList<Point> vertices,
        double diagonal)
    {
        var maximumAllowed = Math.Max(7.0, diagonal * 0.085);
        var averageAllowed = Math.Max(2.5, diagonal * 0.035);
        var totalDistance = 0.0;
        var maximumDistance = 0.0;
        foreach (var point in points)
        {
            var distance = double.MaxValue;
            for (var index = 0; index < vertices.Count; index++)
            {
                distance = Math.Min(
                    distance,
                    DistanceToSegment(point, vertices[index], vertices[(index + 1) % vertices.Count]));
            }

            totalDistance += distance;
            maximumDistance = Math.Max(maximumDistance, distance);
        }

        var polygonPerimeter = GetClosedPerimeter(vertices);
        var pathLength = GetPathLength(points);
        return maximumDistance <= maximumAllowed &&
               totalDistance / points.Count <= averageAllowed &&
               pathLength >= polygonPerimeter * 0.68 &&
               pathLength <= polygonPerimeter * 1.55;
    }

    private static bool IsStar(IReadOnlyList<Point> vertices)
    {
        if (vertices.Count == 5 && CountSelfIntersections(vertices) >= 3)
        {
            return true;
        }

        if (vertices.Count < 8 || vertices.Count > 12)
        {
            return false;
        }

        var center = new Point(vertices.Average(point => point.X), vertices.Average(point => point.Y));
        var radii = vertices.Select(point => Distance(point, center)).ToArray();
        var sorted = radii.OrderBy(value => value).ToArray();
        var split = sorted.Length / 2;
        var innerAverage = sorted.Take(split).Average();
        var outerAverage = sorted.Skip(split).Average();
        if (innerAverage <= 0 || outerAverage / innerAverage < 1.28)
        {
            return false;
        }

        var alternatingChanges = 0;
        var threshold = (innerAverage + outerAverage) / 2;
        for (var index = 0; index < radii.Length; index++)
        {
            var currentOuter = radii[index] >= threshold;
            var nextOuter = radii[(index + 1) % radii.Length] >= threshold;
            if (currentOuter != nextOuter)
            {
                alternatingChanges++;
            }
        }

        return alternatingChanges >= vertices.Count - 2 && CountConcaveCorners(vertices) >= 3;
    }

    private static int CountConcaveCorners(IReadOnlyList<Point> vertices)
    {
        var orientation = Math.Sign(GetSignedArea(vertices));
        var count = 0;
        for (var index = 0; index < vertices.Count; index++)
        {
            var cross = Cross(
                vertices[index],
                vertices[(index + 1) % vertices.Count],
                vertices[(index + 2) % vertices.Count]);
            if (Math.Sign(cross) != 0 && Math.Sign(cross) != orientation)
            {
                count++;
            }
        }

        return count;
    }

    private static int CountSelfIntersections(IReadOnlyList<Point> vertices)
    {
        var intersections = 0;
        for (var first = 0; first < vertices.Count; first++)
        {
            var firstNext = (first + 1) % vertices.Count;
            for (var second = first + 2; second < vertices.Count; second++)
            {
                var secondNext = (second + 1) % vertices.Count;
                if (first == secondNext || firstNext == second)
                {
                    continue;
                }

                if (SegmentsIntersect(
                    vertices[first], vertices[firstNext], vertices[second], vertices[secondNext]))
                {
                    intersections++;
                }
            }
        }

        return intersections;
    }

    private static bool SegmentsIntersect(Point a, Point b, Point c, Point d)
    {
        var first = Cross(a, b, c);
        var second = Cross(a, b, d);
        var third = Cross(c, d, a);
        var fourth = Cross(c, d, b);
        return Math.Sign(first) != Math.Sign(second) && Math.Sign(third) != Math.Sign(fourth);
    }

    private static bool IsConvex(IReadOnlyList<Point> vertices)
    {
        var sign = 0;
        for (var index = 0; index < vertices.Count; index++)
        {
            var cross = Cross(
                vertices[index],
                vertices[(index + 1) % vertices.Count],
                vertices[(index + 2) % vertices.Count]);
            if (Math.Abs(cross) < 0.001)
            {
                continue;
            }

            var currentSign = Math.Sign(cross);
            if (sign != 0 && sign != currentSign)
            {
                return false;
            }

            sign = currentSign;
        }

        return sign != 0;
    }

    private static bool HasReasonableSides(IReadOnlyList<Point> vertices)
    {
        var lengths = Enumerable.Range(0, vertices.Count)
            .Select(index => Distance(vertices[index], vertices[(index + 1) % vertices.Count]))
            .ToArray();
        var minimum = lengths.Min();
        return minimum >= 3 && lengths.Max() / minimum <= 3.4;
    }

    private static bool IsDiamond(IReadOnlyList<Point> vertices)
    {
        var lengths = Enumerable.Range(0, vertices.Count)
            .Select(index => Distance(vertices[index], vertices[(index + 1) % vertices.Count]))
            .ToArray();
        return lengths.Max() / Math.Max(0.001, lengths.Min()) <= 1.45;
    }

    private static bool IsRectangle(IReadOnlyList<Point> vertices)
        => vertices.Count == 4 && Enumerable.Range(0, vertices.Count)
            .Select(index => GetInteriorAngleDegrees(
                vertices[(index - 1 + vertices.Count) % vertices.Count],
                vertices[index],
                vertices[(index + 1) % vertices.Count]))
            .All(angle => angle is >= 68 and <= 112);

    private static double GetSignedArea(IReadOnlyList<Point> vertices)
    {
        var area = 0.0;
        for (var index = 0; index < vertices.Count; index++)
        {
            var next = (index + 1) % vertices.Count;
            area += (vertices[index].X * vertices[next].Y) - (vertices[next].X * vertices[index].Y);
        }

        return area / 2;
    }

    private static double GetClosedPerimeter(IReadOnlyList<Point> vertices)
    {
        var length = 0.0;
        for (var index = 0; index < vertices.Count; index++)
        {
            length += Distance(vertices[index], vertices[(index + 1) % vertices.Count]);
        }

        return length;
    }

    private static double GetInteriorAngleDegrees(Point previous, Point current, Point next)
    {
        var firstX = previous.X - current.X;
        var firstY = previous.Y - current.Y;
        var secondX = next.X - current.X;
        var secondY = next.Y - current.Y;
        var denominator = Math.Sqrt((firstX * firstX) + (firstY * firstY)) *
                          Math.Sqrt((secondX * secondX) + (secondY * secondY));
        if (denominator <= double.Epsilon)
        {
            return 180;
        }

        var cosine = Math.Clamp(((firstX * secondX) + (firstY * secondY)) / denominator, -1, 1);
        return Math.Acos(cosine) * 180 / Math.PI;
    }

    private static double Cross(Point a, Point b, Point c)
        => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static bool IsClosedPath(IReadOnlyList<Point> points, Rect bounds)
        => Distance(points[0], points[^1]) <= Math.Max(24, Math.Max(bounds.Width, bounds.Height) * 0.22);

    private static Rect GetBounds(IReadOnlyList<Point> points)
    {
        var minX = points.Min(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxX = points.Max(point => point.X);
        var maxY = points.Max(point => point.Y);
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static double GetPathLength(IReadOnlyList<Point> points)
    {
        var length = 0.0;
        for (var index = 1; index < points.Count; index++)
        {
            length += Distance(points[index - 1], points[index]);
        }

        return length;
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
        var projectedPoint = new Point(
            start.X + (segmentX * clampedProjection),
            start.Y + (segmentY * clampedProjection));
        return Distance(point, projectedPoint);
    }
}
