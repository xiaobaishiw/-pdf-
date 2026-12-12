using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class HoldToShapeRecognizerTests
{
    public static void Run()
    {
        RecognizesStraightLineWithDiagnostics();
        RecognizesArrow();
        RecognizesRotatedRectangle();
        RecognizesEllipse();
        RecognizesTriangle();
        RecognizesArc();
        RecognitionDoesNotDependOnTimingMetadata();
        ReportsRejectionReasonAndCandidateGap();
        AdjusterUsesFrozenBaselineAndShapeSpecificAnchors();
    }

    private static void RecognizesStraightLineWithDiagnostics()
    {
        var result = Recognize(new[]
        {
            new Point(10, 20),
            new Point(30, 25),
            new Point(55, 31),
            new Point(80, 36),
            new Point(115, 43),
        });

        TestAssert.True(result.IsRecognized);
        TestAssert.Equal(HoldToShapeKind.Line, result.Geometry!.Kind);
        TestAssert.True(result.Confidence >= 0.68);
        TestAssert.True(result.SecondCandidateGap >= 0);
        TestAssert.Equal(HoldToShapeRejectionReason.None, result.RejectionReason);
        var line = (HoldToShapeLineGeometry)result.Geometry;
        TestAssert.Equal(new Point(10, 20), line.Start);
        TestAssert.Equal(new Point(115, 43), line.End);
    }

    private static void RecognizesArrow()
    {
        var result = Recognize(new[]
        {
            new Point(10, 80),
            new Point(55, 79),
            new Point(105, 81),
            new Point(160, 80),
            new Point(126, 53),
            new Point(160, 80),
            new Point(127, 108),
        });

        TestAssert.True(result.IsRecognized, $"Expected arrow, got {result.RejectionReason}.");
        TestAssert.Equal(HoldToShapeKind.Arrow, result.Geometry!.Kind);
        var arrow = (HoldToShapeArrowGeometry)result.Geometry;
        TestAssert.Equal(new Point(10, 80), arrow.Tail);
        TestAssert.Equal(new Point(160, 80), arrow.Tip);
        TestAssert.True(result.SecondCandidateGap >= 0);
    }

    private static void RecognizesRotatedRectangle()
    {
        var center = new Point(150, 110);
        var rotation = 0.34;
        var corners = new HoldToShapeRotatedRectangleGeometry(center, 120, 64, rotation).Corners;
        var result = Recognize(SampleClosedShape(corners, samplesPerSide: 9));

        TestAssert.True(result.IsRecognized, $"Expected rotated rectangle, got {result.RejectionReason}.");
        TestAssert.Equal(HoldToShapeKind.RotatedRectangle, result.Geometry!.Kind);
        var rectangle = (HoldToShapeRotatedRectangleGeometry)result.Geometry;
        AssertClose(120, rectangle.Width, 2.0);
        AssertClose(64, rectangle.Height, 2.0);
        AssertClose(rotation, rectangle.RotationRadians, 0.05);
    }

    private static void RecognizesEllipse()
    {
        var center = new Point(180, 130);
        var rotation = -0.27;
        var points = Enumerable.Range(0, 33)
            .Select(index =>
            {
                var angle = Math.PI * 2 * index / 32;
                var local = new Vector(Math.Cos(angle) * 75, Math.Sin(angle) * 42);
                return Rotate(local, center, rotation);
            })
            .ToArray();

        var result = Recognize(points);

        TestAssert.True(result.IsRecognized, $"Expected ellipse, got {result.RejectionReason}.");
        TestAssert.Equal(HoldToShapeKind.Ellipse, result.Geometry!.Kind);
        var ellipse = (HoldToShapeEllipseGeometry)result.Geometry;
        AssertClose(75, ellipse.RadiusX, 3.0);
        AssertClose(42, ellipse.RadiusY, 3.0);
    }

    private static void RecognizesTriangle()
    {
        var vertices = new[]
        {
            new Point(150, 25),
            new Point(235, 155),
            new Point(65, 155),
        };
        var result = Recognize(SampleClosedShape(vertices, samplesPerSide: 8));

        TestAssert.True(result.IsRecognized, $"Expected triangle, got {result.RejectionReason}.");
        TestAssert.Equal(HoldToShapeKind.Triangle, result.Geometry!.Kind);
        TestAssert.Equal(3, ((HoldToShapeTriangleGeometry)result.Geometry).Vertices.Count);
    }

    private static void RecognizesArc()
    {
        var center = new Point(120, 100);
        var radius = 72.0;
        var startAngle = 0.2;
        var sweep = 1.55;
        var points = Enumerable.Range(0, 25)
            .Select(index =>
            {
                var angle = startAngle + (sweep * index / 24);
                return new Point(
                    center.X + (Math.Cos(angle) * radius),
                    center.Y + (Math.Sin(angle) * radius));
            })
            .ToArray();

        var result = Recognize(points);

        TestAssert.True(result.IsRecognized, $"Expected arc, got {result.RejectionReason}.");
        TestAssert.Equal(HoldToShapeKind.Arc, result.Geometry!.Kind);
        var arc = (HoldToShapeArcGeometry)result.Geometry;
        AssertClose(radius, arc.Radius, 2.0);
        AssertClose(sweep, arc.SweepAngleRadians, 0.08);
    }

    private static void RecognitionDoesNotDependOnTimingMetadata()
    {
        var points = new[]
        {
            new Point(12, 24),
            new Point(42, 29),
            new Point(76, 35),
            new Point(112, 42),
        };
        var baseline = points
            .Select((point, index) => new HoldToShapeSample(
                point,
                Pressure: 0.2 + (index * 0.1),
                Timestamp: TimeSpan.FromMilliseconds(index * 16)))
            .ToArray();
        var changedMetadata = points
            .Select((point, index) => new HoldToShapeSample(
                point,
                Pressure: 0.9 - (index * 0.2),
                Timestamp: TimeSpan.FromHours(index + 2)))
            .ToArray();

        var first = new HoldToShapeRecognizer().Recognize(baseline);
        var second = new HoldToShapeRecognizer().Recognize(changedMetadata);

        TestAssert.True(first.IsRecognized && second.IsRecognized);
        TestAssert.Equal(first.Geometry, second.Geometry);
        AssertClose(first.Confidence, second.Confidence, 0.0001);
    }

    private static void ReportsRejectionReasonAndCandidateGap()
    {
        var tooSmall = new HoldToShapeRecognizer().Recognize(new[]
        {
            new Point(0, 0),
            new Point(1, 0),
            new Point(2, 0),
            new Point(3, 0),
        });
        TestAssert.True(!tooSmall.IsRecognized);
        TestAssert.Equal(HoldToShapeRejectionReason.TooSmall, tooSmall.RejectionReason);
        TestAssert.Equal(0.0, tooSmall.SecondCandidateGap);

        var noisy = new HoldToShapeRecognizer(new HoldToShapeRecognizerOptions
        {
            MinimumConfidence = 0.95,
            MinimumSecondCandidateGap = 0.95,
        }).Recognize(new[]
        {
            new Point(10, 10),
            new Point(38, 72),
            new Point(70, 18),
            new Point(100, 80),
            new Point(130, 30),
        });
        TestAssert.True(!noisy.IsRecognized);
        TestAssert.True(noisy.RejectionReason is
            HoldToShapeRejectionReason.LowConfidence or
            HoldToShapeRejectionReason.AmbiguousCandidates);
        TestAssert.True(noisy.SecondCandidateGap >= 0);
    }

    private static void AdjusterUsesFrozenBaselineAndShapeSpecificAnchors()
    {
        var lineAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeLineGeometry(new Point(10, 20), new Point(80, 20)));
        TestAssert.Equal(2, lineAdjuster.GetAnchors().Count);
        var firstLine = (HoldToShapeLineGeometry)lineAdjuster.Adjust(
            HoldToShapeAnchorKind.LineEnd,
            new Point(120, 30));
        var secondLine = (HoldToShapeLineGeometry)lineAdjuster.Adjust(
            HoldToShapeAnchorKind.LineEnd,
            new Point(160, 40));
        TestAssert.Equal(new Point(10, 20), firstLine.Start);
        TestAssert.Equal(new Point(10, 20), secondLine.Start);
        TestAssert.Equal(new Point(160, 40), secondLine.End);

        var arrowAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeArrowGeometry(
                new Point(0, 0),
                new Point(100, 0),
                new Point(75, 20),
                new Point(75, -20)));
        TestAssert.Equal(2, arrowAdjuster.GetAnchors().Count);
        var arrow = (HoldToShapeArrowGeometry)arrowAdjuster.Adjust(
            HoldToShapeAnchorKind.ArrowTip,
            new Point(200, 0));
        TestAssert.Equal(new Point(0, 0), arrow.Tail);
        TestAssert.Equal(new Point(150, 40), arrow.FirstWing);
        TestAssert.Equal(new Point(150, -40), arrow.SecondWing);

        var rectangleAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeRotatedRectangleGeometry(new Point(100, 100), 80, 40, 0.25));
        TestAssert.Equal(9, rectangleAdjuster.GetAnchors().Count);
        var resized = (HoldToShapeRotatedRectangleGeometry)rectangleAdjuster.Adjust(
            HoldToShapeAnchorKind.RectangleTopRight,
            new Point(160, 60));
        TestAssert.True(resized.Width > 0 && resized.Height > 0);
        AssertClose(0.25, resized.RotationRadians, 0.0001);

        var ellipseAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeEllipseGeometry(new Point(80, 90), 40, 25, 0));
        TestAssert.Equal(3, ellipseAdjuster.GetAnchors().Count);
        var ellipse = (HoldToShapeEllipseGeometry)ellipseAdjuster.Adjust(
            HoldToShapeAnchorKind.EllipseRadiusX,
            new Point(150, 90));
        AssertClose(70, ellipse.RadiusX, 0.0001);
        AssertClose(25, ellipse.RadiusY, 0.0001);

        var triangleAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeTriangleGeometry(
                new Point(50, 10),
                new Point(90, 80),
                new Point(10, 80)));
        TestAssert.Equal(3, triangleAdjuster.GetAnchors().Count);
        var triangle = (HoldToShapeTriangleGeometry)triangleAdjuster.Adjust(
            HoldToShapeAnchorKind.TriangleThird,
            new Point(0, 100));
        TestAssert.Equal(new Point(50, 10), triangle.First);
        TestAssert.Equal(new Point(90, 80), triangle.Second);
        TestAssert.Equal(new Point(0, 100), triangle.Third);

        var arcAdjuster = new HoldToShapeAdjuster(
            new HoldToShapeArcGeometry(new Point(50, 50), 30, 0, Math.PI));
        TestAssert.Equal(3, arcAdjuster.GetAnchors().Count);
        var adjustedArc = (HoldToShapeArcGeometry)arcAdjuster.Adjust(
            HoldToShapeAnchorKind.ArcMidpoint,
            new Point(50, 20));
        TestAssert.True(adjustedArc.Radius > 0);
        TestAssert.True(Math.Abs(adjustedArc.SweepAngleRadians) > 0.1);
    }

    private static HoldToShapeRecognitionResult Recognize(IReadOnlyList<Point> points)
        => new HoldToShapeRecognizer().Recognize(points);

    private static Point[] SampleClosedShape(
        IReadOnlyList<Point> vertices,
        int samplesPerSide)
    {
        var points = new List<Point>();
        for (var index = 0; index < vertices.Count; index++)
        {
            var start = vertices[index];
            var end = vertices[(index + 1) % vertices.Count];
            for (var sample = 0; sample < samplesPerSide; sample++)
            {
                var progress = sample / (double)samplesPerSide;
                points.Add(new Point(
                    start.X + ((end.X - start.X) * progress),
                    start.Y + ((end.Y - start.Y) * progress)));
            }
        }

        points.Add(vertices[0]);
        return points.ToArray();
    }

    private static Point Rotate(Vector local, Point center, double rotation)
        => new(
            center.X + (local.X * Math.Cos(rotation)) - (local.Y * Math.Sin(rotation)),
            center.Y + (local.X * Math.Sin(rotation)) + (local.Y * Math.Cos(rotation)));

    private static void AssertClose(double expected, double actual, double tolerance)
    {
        TestAssert.True(
            Math.Abs(expected - actual) <= tolerance,
            $"Expected {expected} within {tolerance}, got {actual}.");
    }
}
