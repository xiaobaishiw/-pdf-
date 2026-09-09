using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class StrokePredictionTests
{
    public static void Run()
    {
        PredictsStraightLines();
        PredictsShorterStraightLines();
        PredictsRectangles();
        PredictsEllipses();
        PredictsTriangles();
        PredictsDiamonds();
        PredictsArrows();
        PredictsPentagons();
        PredictsHexagons();
        PredictsStars();
        CorneredPredictionsRequireExactGeometry();
        RejectsLooseFreehandPaths();
        RejectsOpenAlmostPolygons();
    }

    private static void PredictsStraightLines()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(10, 20),
            new Point(40, 26),
            new Point(70, 31),
            new Point(110, 38),
        });

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Line, result!.Kind);
        TestAssert.Equal(new Point(10, 20), result.Points[0]);
        TestAssert.Equal(new Point(110, 38), result.Points[^1]);
    }

    private static void PredictsRectangles()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(20, 20),
            new Point(120, 20),
            new Point(120, 80),
            new Point(20, 80),
            new Point(20, 20),
        });

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Rectangle, result!.Kind);
        TestAssert.Equal(5, result.Points.Count);
        TestAssert.Equal(new Point(120, 80), result.Points[2]);
    }

    private static void PredictsShorterStraightLines()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(14, 14),
            new Point(19, 15),
            new Point(24, 16),
            new Point(29, 17),
        });

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Line, result!.Kind);
    }

    private static void PredictsEllipses()
    {
        var points = Enumerable.Range(0, 25)
            .Select(index =>
            {
                var angle = Math.PI * 2 * index / 24;
                return new Point(
                    160 + Math.Cos(angle) * 70,
                    110 + Math.Sin(angle) * 40);
            })
            .ToArray();

        var result = StrokePrediction.TryPredict(points);

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Ellipse, result!.Kind);
        TestAssert.True(result.Points.Count > 20);
    }

    private static void PredictsTriangles()
    {
        var result = StrokePrediction.TryPredict(SampleClosedShape(new[]
        {
            new Point(80, 10),
            new Point(145, 120),
            new Point(15, 120),
        }));

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Triangle, result!.Kind);
        TestAssert.Equal(4, result.Points.Count);
    }

    private static void PredictsDiamonds()
    {
        var result = StrokePrediction.TryPredict(SampleClosedShape(new[]
        {
            new Point(90, 10),
            new Point(160, 75),
            new Point(90, 140),
            new Point(20, 75),
        }));

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Diamond, result!.Kind);
    }

    private static void PredictsArrows()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(10, 80),
            new Point(55, 79),
            new Point(105, 81),
            new Point(160, 80),
            new Point(126, 53),
            new Point(160, 80),
            new Point(127, 108),
        });

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Arrow, result!.Kind);
        TestAssert.Equal(new Point(10, 80), result.Points[0]);
        TestAssert.Equal(new Point(160, 80), result.Points[1]);
    }

    private static void PredictsPentagons()
    {
        var result = StrokePrediction.TryPredict(SampleClosedShape(CreateRegularPolygon(5, 90, 85, 70)));

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Pentagon, result!.Kind);
    }

    private static void PredictsHexagons()
    {
        var result = StrokePrediction.TryPredict(SampleClosedShape(CreateRegularPolygon(6, 90, 85, 70)));

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Hexagon, result!.Kind);
    }

    private static void PredictsStars()
    {
        var vertices = Enumerable.Range(0, 10)
            .Select(index =>
            {
                var radius = index % 2 == 0 ? 75 : 32;
                var angle = (-Math.PI / 2) + (Math.PI * 2 * index / 10);
                return new Point(100 + Math.Cos(angle) * radius, 95 + Math.Sin(angle) * radius);
            })
            .ToArray();
        var result = StrokePrediction.TryPredict(SampleClosedShape(vertices));

        TestAssert.True(result is not null);
        TestAssert.Equal(StrokePredictionKind.Star, result!.Kind);
    }

    private static void CorneredPredictionsRequireExactGeometry()
    {
        var corneredKinds = new[]
        {
            StrokePredictionKind.Rectangle,
            StrokePredictionKind.Triangle,
            StrokePredictionKind.Diamond,
            StrokePredictionKind.Arrow,
            StrokePredictionKind.Pentagon,
            StrokePredictionKind.Hexagon,
            StrokePredictionKind.Star,
        };

        foreach (var kind in corneredKinds)
        {
            TestAssert.True(
                StrokePrediction.ShouldPreserveCorners(kind),
                $"{kind} must be committed without WPF spline fitting.");
        }

        TestAssert.True(!StrokePrediction.ShouldPreserveCorners(StrokePredictionKind.Line));
        TestAssert.True(!StrokePrediction.ShouldPreserveCorners(StrokePredictionKind.Ellipse));
    }

    private static void RejectsLooseFreehandPaths()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(10, 10),
            new Point(40, 70),
            new Point(70, 20),
            new Point(100, 80),
        });

        TestAssert.True(result is null);
    }

    private static void RejectsOpenAlmostPolygons()
    {
        var result = StrokePrediction.TryPredict(new[]
        {
            new Point(10, 10),
            new Point(90, 15),
            new Point(120, 80),
            new Point(55, 130),
            new Point(12, 70),
        });

        TestAssert.True(result is null);
    }

    private static Point[] CreateRegularPolygon(
        int sideCount,
        double centerX,
        double centerY,
        double radius)
        => Enumerable.Range(0, sideCount)
            .Select(index =>
            {
                var angle = (-Math.PI / 2) + (Math.PI * 2 * index / sideCount);
                return new Point(centerX + Math.Cos(angle) * radius, centerY + Math.Sin(angle) * radius);
            })
            .ToArray();

    private static Point[] SampleClosedShape(IReadOnlyList<Point> vertices)
    {
        var points = new List<Point>();
        for (var index = 0; index < vertices.Count; index++)
        {
            var start = vertices[index];
            var end = vertices[(index + 1) % vertices.Count];
            for (var step = 0; step < 5; step++)
            {
                var progress = step / 5.0;
                points.Add(new Point(
                    start.X + ((end.X - start.X) * progress),
                    start.Y + ((end.Y - start.Y) * progress)));
            }
        }

        points.Add(vertices[0]);
        return points.ToArray();
    }
}
