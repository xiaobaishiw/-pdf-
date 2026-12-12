using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public enum HoldToShapeRejectionReason
{
    None,
    NotEnoughSamples,
    InvalidSamples,
    TooSmall,
    LowConfidence,
    AmbiguousCandidates,
}

public sealed record HoldToShapeRecognizerOptions
{
    public int MinimumSampleCount { get; init; } = 4;

    public int MaximumSampleCount { get; init; } = 256;

    public double MinimumShapeSize { get; init; } = 12;

    public double MinimumConfidence { get; init; } = 0.68;

    public double MinimumSecondCandidateGap { get; init; } = 0.08;

    public double MaximumClosureDistanceRatio { get; init; } = 0.2;

    public double MinimumArcSweepRadians { get; init; } = Math.PI / 3;

    public double MaximumArcSweepRadians { get; init; } = Math.PI * 1.8;
}

public sealed record HoldToShapeRecognitionResult(
    HoldToShapeGeometry? Geometry,
    double Confidence,
    double SecondCandidateGap,
    HoldToShapeRejectionReason RejectionReason,
    HoldToShapeKind? BestCandidateKind = null,
    HoldToShapeKind? SecondCandidateKind = null)
{
    public bool IsRecognized => Geometry is not null && RejectionReason == HoldToShapeRejectionReason.None;
}

public sealed class HoldToShapeRecognizer
{
    private const double Epsilon = 1e-9;
    private readonly HoldToShapeRecognizerOptions _options;

    public HoldToShapeRecognizer(HoldToShapeRecognizerOptions? options = null)
    {
        _options = options ?? new HoldToShapeRecognizerOptions();
        ValidateOptions(_options);
    }

    public HoldToShapeRecognitionResult Recognize(IReadOnlyList<HoldToShapeSample>? samples)
    {
        if (samples is null || samples.Count < _options.MinimumSampleCount)
        {
            return Reject(HoldToShapeRejectionReason.NotEnoughSamples);
        }

        if (samples.Any(sample =>
                !IsFinite(sample.Position.X) ||
                !IsFinite(sample.Position.Y)))
        {
            return Reject(HoldToShapeRejectionReason.InvalidSamples);
        }

        var points = PreparePoints(samples.Select(sample => sample.Position).ToArray());
        if (points.Count < _options.MinimumSampleCount)
        {
            return Reject(HoldToShapeRejectionReason.NotEnoughSamples);
        }

        var bounds = GetBounds(points);
        var diagonal = GetDiagonal(bounds);
        var pathLength = GetPathLength(points);
        if (diagonal < _options.MinimumShapeSize || pathLength < _options.MinimumShapeSize)
        {
            return Reject(HoldToShapeRejectionReason.TooSmall);
        }

        var candidates = new List<Candidate>(6);
        AddCandidate(candidates, FitLine(points, diagonal, pathLength));
        AddCandidate(candidates, FitArrow(points, diagonal));
        AddCandidate(candidates, FitRectangle(points, diagonal));
        AddCandidate(candidates, FitEllipse(points, diagonal));
        AddCandidate(candidates, FitTriangle(points, diagonal));
        AddCandidate(candidates, FitArc(points, diagonal));

        if (candidates.Count == 0)
        {
            return Reject(HoldToShapeRejectionReason.LowConfidence);
        }

        var ranked = candidates
            .OrderByDescending(candidate => candidate.Confidence)
            .ThenBy(candidate => candidate.Geometry.Kind)
            .ToArray();
        var best = ranked[0];
        var second = ranked.Length > 1 ? ranked[1] : null;
        var secondConfidence = second?.Confidence ?? 0;
        var gap = Math.Clamp(best.Confidence - secondConfidence, 0, 1);

        if (best.Confidence < _options.MinimumConfidence)
        {
            return new HoldToShapeRecognitionResult(
                null,
                best.Confidence,
                gap,
                HoldToShapeRejectionReason.LowConfidence,
                best.Geometry.Kind,
                second?.Geometry.Kind);
        }

        if (gap < _options.MinimumSecondCandidateGap)
        {
            return new HoldToShapeRecognitionResult(
                null,
                best.Confidence,
                gap,
                HoldToShapeRejectionReason.AmbiguousCandidates,
                best.Geometry.Kind,
                second?.Geometry.Kind);
        }

        return new HoldToShapeRecognitionResult(
            best.Geometry,
            best.Confidence,
            gap,
            HoldToShapeRejectionReason.None,
            best.Geometry.Kind,
            second?.Geometry.Kind);
    }

    public HoldToShapeRecognitionResult Recognize(IReadOnlyList<Point>? points)
        => Recognize(points?.Select(point => new HoldToShapeSample(point)).ToArray());

    private static void ValidateOptions(HoldToShapeRecognizerOptions options)
    {
        if (options.MinimumSampleCount < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MinimumSampleCount must be at least two.");
        }

        if (options.MaximumSampleCount < options.MinimumSampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaximumSampleCount must not be smaller than MinimumSampleCount.");
        }

        if (options.MinimumShapeSize <= 0 ||
            options.MinimumConfidence is < 0 or > 1 ||
            options.MinimumSecondCandidateGap is < 0 or > 1 ||
            options.MaximumClosureDistanceRatio <= 0 ||
            options.MinimumArcSweepRadians <= 0 ||
            options.MaximumArcSweepRadians <= options.MinimumArcSweepRadians ||
            options.MaximumArcSweepRadians >= Math.PI * 2)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Hold-to-shape thresholds are outside their supported ranges.");
        }
    }

    private static HoldToShapeRecognitionResult Reject(HoldToShapeRejectionReason reason)
        => new(null, 0, 0, reason);

    private static void AddCandidate(ICollection<Candidate> candidates, Candidate? candidate)
    {
        if (candidate is not null && IsFinite(candidate.Confidence))
        {
            candidates.Add(candidate with { Confidence = Math.Clamp(candidate.Confidence, 0, 1) });
        }
    }

    private IReadOnlyList<Point> PreparePoints(IReadOnlyList<Point> source)
    {
        var distinct = new List<Point>(source.Count);
        foreach (var point in source)
        {
            if (distinct.Count == 0 || Distance(distinct[^1], point) >= 0.25)
            {
                distinct.Add(point);
            }
        }

        if (distinct.Count <= _options.MaximumSampleCount)
        {
            return distinct;
        }

        var sampled = new List<Point>(_options.MaximumSampleCount);
        for (var index = 0; index < _options.MaximumSampleCount; index++)
        {
            var sourceIndex = (int)Math.Round(
                index * (distinct.Count - 1.0) / (_options.MaximumSampleCount - 1.0));
            sampled.Add(distinct[sourceIndex]);
        }

        return sampled;
    }

    private static Candidate? FitLine(
        IReadOnlyList<Point> points,
        double diagonal,
        double pathLength)
    {
        var start = points[0];
        var end = points[^1];
        var directDistance = Distance(start, end);
        if (directDistance < diagonal * 0.65 || pathLength <= Epsilon)
        {
            return null;
        }

        var totalDeviation = 0.0;
        var maximumDeviation = 0.0;
        foreach (var point in points)
        {
            var deviation = DistanceToSegment(point, start, end);
            totalDeviation += deviation;
            maximumDeviation = Math.Max(maximumDeviation, deviation);
        }

        var averageDeviation = totalDeviation / points.Count;
        var pathExcess = Math.Max(0, (pathLength / directDistance) - 1);
        if (maximumDeviation / diagonal > 0.22 || pathExcess > 0.55)
        {
            return null;
        }

        var confidence = 1 -
                         (averageDeviation / diagonal * 4.5) -
                         (maximumDeviation / diagonal * 1.6) -
                         (pathExcess * 1.5);
        return new Candidate(new HoldToShapeLineGeometry(start, end), confidence);
    }

    private static Candidate? FitArrow(IReadOnlyList<Point> points, double diagonal)
    {
        if (points.Count < 6)
        {
            return null;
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

        if (shaftLength < diagonal * 0.55 || tipIndex < 2 || points.Count - tipIndex < 3)
        {
            return null;
        }

        var tip = points[tipIndex];
        var shaftPathLength = GetPathLength(points, 0, tipIndex);
        if (shaftPathLength <= Epsilon)
        {
            return null;
        }

        var shaftTotalDeviation = 0.0;
        var shaftMaximumDeviation = 0.0;
        for (var index = 0; index <= tipIndex; index++)
        {
            var deviation = DistanceToSegment(points[index], tail, tip);
            shaftTotalDeviation += deviation;
            shaftMaximumDeviation = Math.Max(shaftMaximumDeviation, deviation);
        }

        var shaftAverageDeviation = shaftTotalDeviation / (tipIndex + 1);
        var shaftExcess = Math.Max(0, (shaftPathLength / shaftLength) - 1);
        if (shaftMaximumDeviation > shaftLength * 0.16 || shaftExcess > 0.35)
        {
            return null;
        }

        var direction = tip - tail;
        direction.Normalize();
        var backward = -direction;
        var normal = new Vector(-direction.Y, direction.X);
        Point? positiveWing = null;
        Point? negativeWing = null;
        var positiveSide = 0.0;
        var negativeSide = 0.0;
        var positiveBack = 0.0;
        var negativeBack = 0.0;
        var nearestReturnToTip = double.MaxValue;

        for (var index = tipIndex + 1; index < points.Count; index++)
        {
            var offset = points[index] - tip;
            var backDistance = Vector.Multiply(offset, backward);
            var sideDistance = Vector.Multiply(offset, normal);
            if (index < points.Count - 1)
            {
                nearestReturnToTip = Math.Min(nearestReturnToTip, offset.Length);
            }

            if (backDistance < shaftLength * 0.08 ||
                backDistance > shaftLength * 0.65 ||
                Math.Abs(sideDistance) < shaftLength * 0.04 ||
                Math.Abs(sideDistance) > shaftLength * 0.55)
            {
                continue;
            }

            if (sideDistance > positiveSide)
            {
                positiveWing = points[index];
                positiveSide = sideDistance;
                positiveBack = backDistance;
            }
            else if (sideDistance < -negativeSide)
            {
                negativeWing = points[index];
                negativeSide = -sideDistance;
                negativeBack = backDistance;
            }
        }

        if (positiveWing is null || negativeWing is null)
        {
            return null;
        }

        var headLength = (positiveBack + negativeBack) / 2;
        var headHalfWidth = (positiveSide + negativeSide) / 2;
        var backSymmetry = RelativeSimilarity(positiveBack, negativeBack);
        var sideSymmetry = RelativeSimilarity(positiveSide, negativeSide);
        var shaftScore = Clamp01(
            1 -
            (shaftAverageDeviation / shaftLength * 4) -
            (shaftMaximumDeviation / shaftLength * 1.5) -
            (shaftExcess * 1.4));
        var headRatio = headLength / shaftLength;
        var widthRatio = headHalfWidth / shaftLength;
        var proportionScore = IntervalScore(headRatio, 0.12, 0.42, 0.65) *
                              IntervalScore(widthRatio, 0.06, 0.24, 0.52);
        var returnScore = nearestReturnToTip <= shaftLength * 0.14 ? 1 : 0.65;
        var confidence = (shaftScore * 0.45) +
                         (((backSymmetry + sideSymmetry) / 2) * 0.25) +
                         (proportionScore * 0.2) +
                         (returnScore * 0.1);

        var firstWing = tip + (backward * headLength) + (normal * headHalfWidth);
        var secondWing = tip + (backward * headLength) - (normal * headHalfWidth);
        return new Candidate(
            new HoldToShapeArrowGeometry(tail, tip, firstWing, secondWing),
            confidence);
    }

    private Candidate? FitRectangle(IReadOnlyList<Point> points, double diagonal)
    {
        if (!IsClosed(points, diagonal))
        {
            return null;
        }

        Candidate? best = null;
        foreach (var vertices in ExtractPolygonCandidates(points, diagonal, 4))
        {
            var lengths = GetSideLengths(vertices);
            if (lengths.Min() < _options.MinimumShapeSize * 0.35)
            {
                continue;
            }

            var rightAngleError = 0.0;
            for (var index = 0; index < 4; index++)
            {
                var incoming = vertices[index] - vertices[(index + 3) % 4];
                var outgoing = vertices[(index + 1) % 4] - vertices[index];
                incoming.Normalize();
                outgoing.Normalize();
                rightAngleError += Math.Abs(Vector.Multiply(incoming, outgoing));
            }

            rightAngleError /= 4;
            var oppositeSimilarity = (
                RelativeSimilarity(lengths[0], lengths[2]) +
                RelativeSimilarity(lengths[1], lengths[3])) / 2;
            var fitScore = GetPolygonFitScore(points, vertices, diagonal);
            var closureScore = GetClosureScore(points, diagonal);
            var angleScore = Clamp01(1 - (rightAngleError / 0.42));
            if (angleScore < 0.25 || oppositeSimilarity < 0.35 || fitScore < 0.25)
            {
                continue;
            }

            var confidence = (fitScore * 0.38) +
                             (angleScore * 0.34) +
                             (oppositeSimilarity * 0.18) +
                             (closureScore * 0.1);
            var center = new Point(
                vertices.Average(point => point.X),
                vertices.Average(point => point.Y));
            var geometry = new HoldToShapeRotatedRectangleGeometry(
                center,
                (lengths[0] + lengths[2]) / 2,
                (lengths[1] + lengths[3]) / 2,
                Math.Atan2(
                    vertices[1].Y - vertices[0].Y,
                    vertices[1].X - vertices[0].X));
            best = PickBetter(best, new Candidate(geometry, confidence));
        }

        return best;
    }

    private Candidate? FitTriangle(IReadOnlyList<Point> points, double diagonal)
    {
        if (!IsClosed(points, diagonal))
        {
            return null;
        }

        Candidate? best = null;
        foreach (var vertices in ExtractPolygonCandidates(points, diagonal, 3))
        {
            var lengths = GetSideLengths(vertices);
            var area = Math.Abs(Cross(vertices[0], vertices[1], vertices[2])) / 2;
            if (lengths.Min() < _options.MinimumShapeSize * 0.35 ||
                area < diagonal * diagonal * 0.06)
            {
                continue;
            }

            var minimumAngle = Enumerable.Range(0, 3)
                .Select(index => GetInteriorAngle(
                    vertices[(index + 2) % 3],
                    vertices[index],
                    vertices[(index + 1) % 3]))
                .Min();
            var cornerScore = IntervalScore(minimumAngle, Math.PI / 18, Math.PI / 5, Math.PI / 2);
            var fitScore = GetPolygonFitScore(points, vertices, diagonal);
            var closureScore = GetClosureScore(points, diagonal);
            if (fitScore < 0.25 || cornerScore < 0.25)
            {
                continue;
            }

            var confidence = (fitScore * 0.65) +
                             (closureScore * 0.2) +
                             (cornerScore * 0.15);
            var geometry = new HoldToShapeTriangleGeometry(vertices[0], vertices[1], vertices[2]);
            best = PickBetter(best, new Candidate(geometry, confidence));
        }

        return best;
    }

    private Candidate? FitEllipse(IReadOnlyList<Point> points, double diagonal)
    {
        if (!IsClosed(points, diagonal))
        {
            return null;
        }

        var mean = new Point(points.Average(point => point.X), points.Average(point => point.Y));
        var covarianceX = 0.0;
        var covarianceY = 0.0;
        var covarianceXY = 0.0;
        foreach (var point in points)
        {
            var x = point.X - mean.X;
            var y = point.Y - mean.Y;
            covarianceX += x * x;
            covarianceY += y * y;
            covarianceXY += x * y;
        }

        var rotation = 0.5 * Math.Atan2(2 * covarianceXY, covarianceX - covarianceY);
        var axisX = new Vector(Math.Cos(rotation), Math.Sin(rotation));
        var axisY = new Vector(-axisX.Y, axisX.X);
        var localX = points.Select(point => Vector.Multiply(point - new Point(), axisX)).ToArray();
        var localY = points.Select(point => Vector.Multiply(point - new Point(), axisY)).ToArray();
        var minimumX = localX.Min();
        var maximumX = localX.Max();
        var minimumY = localY.Min();
        var maximumY = localY.Max();
        var radiusX = (maximumX - minimumX) / 2;
        var radiusY = (maximumY - minimumY) / 2;
        if (Math.Min(radiusX, radiusY) < _options.MinimumShapeSize * 0.25)
        {
            return null;
        }

        var centerLocalX = (minimumX + maximumX) / 2;
        var centerLocalY = (minimumY + maximumY) / 2;
        var centerVector = (axisX * centerLocalX) + (axisY * centerLocalY);
        var center = new Point(centerVector.X, centerVector.Y);
        var totalError = 0.0;
        var maximumError = 0.0;
        foreach (var point in points)
        {
            var offset = point - center;
            var normalizedX = Vector.Multiply(offset, axisX) / radiusX;
            var normalizedY = Vector.Multiply(offset, axisY) / radiusY;
            var error = Math.Abs(Math.Sqrt(
                (normalizedX * normalizedX) +
                (normalizedY * normalizedY)) - 1);
            totalError += error;
            maximumError = Math.Max(maximumError, error);
        }

        var averageError = totalError / points.Count;
        if (averageError > 0.34 || maximumError > 0.75)
        {
            return null;
        }

        var closureScore = GetClosureScore(points, diagonal);
        var confidence = Clamp01(
            1 -
            (averageError * 2.2) -
            (maximumError * 0.35) -
            ((1 - closureScore) * 0.15));
        return new Candidate(
            new HoldToShapeEllipseGeometry(center, radiusX, radiusY, rotation),
            confidence);
    }

    private Candidate? FitArc(IReadOnlyList<Point> points, double diagonal)
    {
        if (IsClosed(points, diagonal) || !TryFitCircle(points, out var center, out var radius))
        {
            return null;
        }

        if (radius < _options.MinimumShapeSize * 0.45 || radius > diagonal * 12)
        {
            return null;
        }

        var angles = points
            .Select(point => Math.Atan2(point.Y - center.Y, point.X - center.X))
            .ToArray();
        var sweep = 0.0;
        var reversedDistance = 0.0;
        var primaryDirection = 0;
        for (var index = 1; index < angles.Length; index++)
        {
            var delta = NormalizeSignedAngle(angles[index] - angles[index - 1]);
            if (Math.Abs(delta) < 0.002)
            {
                continue;
            }

            primaryDirection = primaryDirection == 0 ? Math.Sign(delta) : primaryDirection;
            if (Math.Sign(delta) != primaryDirection)
            {
                reversedDistance += Math.Abs(delta);
            }

            sweep += delta;
        }

        var absoluteSweep = Math.Abs(sweep);
        if (absoluteSweep < _options.MinimumArcSweepRadians ||
            absoluteSweep > _options.MaximumArcSweepRadians)
        {
            return null;
        }

        var totalRadialError = 0.0;
        var maximumRadialError = 0.0;
        foreach (var point in points)
        {
            var error = Math.Abs(Distance(point, center) - radius) / radius;
            totalRadialError += error;
            maximumRadialError = Math.Max(maximumRadialError, error);
        }

        var averageRadialError = totalRadialError / points.Count;
        var reversalRatio = reversedDistance / Math.Max(absoluteSweep, Epsilon);
        if (averageRadialError > 0.16 || maximumRadialError > 0.38 || reversalRatio > 0.2)
        {
            return null;
        }

        var sweepCoverageScore = IntervalScore(
            absoluteSweep,
            _options.MinimumArcSweepRadians,
            Math.PI,
            _options.MaximumArcSweepRadians);
        var confidence = Clamp01(
            1 -
            (averageRadialError * 3.2) -
            (maximumRadialError * 0.7) -
            (reversalRatio * 1.5) -
            ((1 - sweepCoverageScore) * 0.12));
        return new Candidate(
            new HoldToShapeArcGeometry(center, radius, angles[0], sweep),
            confidence);
    }

    private IEnumerable<IReadOnlyList<Point>> ExtractPolygonCandidates(
        IReadOnlyList<Point> points,
        double diagonal,
        int expectedVertexCount)
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ratio in new[] { 0.012, 0.02, 0.032, 0.05, 0.075, 0.1 })
        {
            var vertices = SimplifyClosedPath(points, Math.Max(1.5, diagonal * ratio));
            RemoveWeakCorners(vertices);
            if (vertices.Count != expectedVertexCount)
            {
                continue;
            }

            var key = string.Join(
                ";",
                vertices.Select(point => $"{point.X:F3},{point.Y:F3}"));
            if (yielded.Add(key))
            {
                yield return vertices;
            }
        }
    }

    private static List<Point> SimplifyClosedPath(IReadOnlyList<Point> points, double tolerance)
    {
        var loop = new List<Point>(points.Count + 1);
        foreach (var point in points)
        {
            if (loop.Count == 0 || Distance(loop[^1], point) >= 0.5)
            {
                loop.Add(point);
            }
        }

        if (loop.Count < 3)
        {
            return loop;
        }

        if (Distance(loop[0], loop[^1]) > Epsilon)
        {
            loop.Add(loop[0]);
        }
        else
        {
            loop[^1] = loop[0];
        }

        var keep = new bool[loop.Count];
        keep[0] = true;
        keep[^1] = true;
        SimplifySection(loop, 0, loop.Count - 1, tolerance, keep);
        var simplified = loop.Where((_, index) => keep[index]).ToList();
        if (simplified.Count > 1 && Distance(simplified[0], simplified[^1]) <= tolerance)
        {
            simplified.RemoveAt(simplified.Count - 1);
        }

        return simplified;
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

    private static void RemoveWeakCorners(List<Point> vertices)
    {
        var removed = true;
        while (removed && vertices.Count > 3)
        {
            removed = false;
            for (var index = 0; index < vertices.Count; index++)
            {
                var angle = GetInteriorAngle(
                    vertices[(index - 1 + vertices.Count) % vertices.Count],
                    vertices[index],
                    vertices[(index + 1) % vertices.Count]);
                if (angle < Math.PI * 0.92)
                {
                    continue;
                }

                vertices.RemoveAt(index);
                removed = true;
                break;
            }
        }
    }

    private static double GetPolygonFitScore(
        IReadOnlyList<Point> points,
        IReadOnlyList<Point> vertices,
        double diagonal)
    {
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

        var averageDistance = totalDistance / points.Count;
        return Clamp01(1 -
                       (averageDistance / diagonal * 6) -
                       (maximumDistance / diagonal * 2));
    }

    private static bool TryFitCircle(
        IReadOnlyList<Point> points,
        out Point center,
        out double radius)
    {
        var meanX = points.Average(point => point.X);
        var meanY = points.Average(point => point.Y);
        var sumXX = 0.0;
        var sumYY = 0.0;
        var sumXY = 0.0;
        var sumXR = 0.0;
        var sumYR = 0.0;
        foreach (var point in points)
        {
            var x = point.X - meanX;
            var y = point.Y - meanY;
            var squaredRadius = (x * x) + (y * y);
            sumXX += x * x;
            sumYY += y * y;
            sumXY += x * y;
            sumXR += x * squaredRadius;
            sumYR += y * squaredRadius;
        }

        var determinant = (sumXX * sumYY) - (sumXY * sumXY);
        if (Math.Abs(determinant) <= Epsilon)
        {
            center = default;
            radius = 0;
            return false;
        }

        var offsetX = ((sumXR * sumYY) - (sumYR * sumXY)) / (2 * determinant);
        var offsetY = ((sumYR * sumXX) - (sumXR * sumXY)) / (2 * determinant);
        center = new Point(meanX + offsetX, meanY + offsetY);
        var fittedCenter = center;
        radius = points.Average(point => Distance(point, fittedCenter));
        return IsFinite(center.X) && IsFinite(center.Y) && IsFinite(radius) && radius > Epsilon;
    }

    private bool IsClosed(IReadOnlyList<Point> points, double diagonal)
        => Distance(points[0], points[^1]) <= diagonal * _options.MaximumClosureDistanceRatio;

    private double GetClosureScore(IReadOnlyList<Point> points, double diagonal)
        => Clamp01(1 -
                   (Distance(points[0], points[^1]) /
                    (diagonal * _options.MaximumClosureDistanceRatio)));

    private static double[] GetSideLengths(IReadOnlyList<Point> vertices)
        => Enumerable.Range(0, vertices.Count)
            .Select(index => Distance(vertices[index], vertices[(index + 1) % vertices.Count]))
            .ToArray();

    private static Candidate PickBetter(Candidate? current, Candidate candidate)
        => current is null || candidate.Confidence > current.Confidence ? candidate : current;

    private static double RelativeSimilarity(double first, double second)
        => Math.Min(first, second) / Math.Max(Math.Max(first, second), Epsilon);

    private static double IntervalScore(double value, double minimum, double ideal, double maximum)
    {
        if (value < minimum || value > maximum)
        {
            return 0;
        }

        if (value <= ideal)
        {
            return (value - minimum) / Math.Max(ideal - minimum, Epsilon);
        }

        return (maximum - value) / Math.Max(maximum - ideal, Epsilon);
    }

    private static double GetInteriorAngle(Point previous, Point current, Point next)
    {
        var incoming = previous - current;
        var outgoing = next - current;
        if (incoming.LengthSquared <= Epsilon || outgoing.LengthSquared <= Epsilon)
        {
            return Math.PI;
        }

        incoming.Normalize();
        outgoing.Normalize();
        return Math.Acos(Math.Clamp(Vector.Multiply(incoming, outgoing), -1, 1));
    }

    private static double Cross(Point first, Point second, Point third)
        => ((second.X - first.X) * (third.Y - first.Y)) -
           ((second.Y - first.Y) * (third.X - first.X));

    private static Rect GetBounds(IReadOnlyList<Point> points)
    {
        var minimumX = points.Min(point => point.X);
        var minimumY = points.Min(point => point.Y);
        var maximumX = points.Max(point => point.X);
        var maximumY = points.Max(point => point.Y);
        return new Rect(
            minimumX,
            minimumY,
            maximumX - minimumX,
            maximumY - minimumY);
    }

    private static double GetDiagonal(Rect bounds)
        => Math.Sqrt((bounds.Width * bounds.Width) + (bounds.Height * bounds.Height));

    private static double GetPathLength(IReadOnlyList<Point> points)
        => GetPathLength(points, 0, points.Count - 1);

    private static double GetPathLength(IReadOnlyList<Point> points, int startIndex, int endIndex)
    {
        var length = 0.0;
        for (var index = startIndex + 1; index <= endIndex; index++)
        {
            length += Distance(points[index - 1], points[index]);
        }

        return length;
    }

    private static double Distance(Point first, Point second)
        => (first - second).Length;

    private static double DistanceToSegment(Point point, Point start, Point end)
    {
        var segment = end - start;
        if (segment.LengthSquared <= Epsilon)
        {
            return Distance(point, start);
        }

        var projection = Vector.Multiply(point - start, segment) / segment.LengthSquared;
        var projected = start + (segment * Math.Clamp(projection, 0, 1));
        return Distance(point, projected);
    }

    private static double NormalizeSignedAngle(double angle)
    {
        while (angle <= -Math.PI)
        {
            angle += Math.PI * 2;
        }

        while (angle > Math.PI)
        {
            angle -= Math.PI * 2;
        }

        return angle;
    }

    private static double Clamp01(double value)
        => Math.Clamp(value, 0, 1);

    private static bool IsFinite(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value);

    private sealed record Candidate(HoldToShapeGeometry Geometry, double Confidence);
}
