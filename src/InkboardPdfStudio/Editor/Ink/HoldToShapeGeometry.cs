using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public enum HoldToShapeKind
{
    Line,
    Arrow,
    RotatedRectangle,
    Ellipse,
    Triangle,
    Arc,
}

public abstract record HoldToShapeGeometry(HoldToShapeKind Kind)
{
    public abstract Rect Bounds { get; }

    protected static Rect GetBounds(IEnumerable<Point> points)
    {
        using var enumerator = points.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return Rect.Empty;
        }

        var first = enumerator.Current;
        var left = first.X;
        var top = first.Y;
        var right = first.X;
        var bottom = first.Y;
        while (enumerator.MoveNext())
        {
            var point = enumerator.Current;
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }

        return new Rect(new Point(left, top), new Point(right, bottom));
    }

    protected static Point Rotate(Vector local, Point center, double rotationRadians)
    {
        var cosine = Math.Cos(rotationRadians);
        var sine = Math.Sin(rotationRadians);
        return new Point(
            center.X + (local.X * cosine) - (local.Y * sine),
            center.Y + (local.X * sine) + (local.Y * cosine));
    }
}

public sealed record HoldToShapeLineGeometry(Point Start, Point End)
    : HoldToShapeGeometry(HoldToShapeKind.Line)
{
    public override Rect Bounds => GetBounds([Start, End]);
}

public sealed record HoldToShapeArrowGeometry(
    Point Tail,
    Point Tip,
    Point FirstWing,
    Point SecondWing)
    : HoldToShapeGeometry(HoldToShapeKind.Arrow)
{
    public override Rect Bounds => GetBounds([Tail, Tip, FirstWing, SecondWing]);
}

public sealed record HoldToShapeRotatedRectangleGeometry(
    Point Center,
    double Width,
    double Height,
    double RotationRadians)
    : HoldToShapeGeometry(HoldToShapeKind.RotatedRectangle)
{
    public IReadOnlyList<Point> Corners
    {
        get
        {
            var halfWidth = Math.Max(0, Width) / 2;
            var halfHeight = Math.Max(0, Height) / 2;
            return
            [
                Rotate(new Vector(-halfWidth, -halfHeight), Center, RotationRadians),
                Rotate(new Vector(halfWidth, -halfHeight), Center, RotationRadians),
                Rotate(new Vector(halfWidth, halfHeight), Center, RotationRadians),
                Rotate(new Vector(-halfWidth, halfHeight), Center, RotationRadians),
            ];
        }
    }

    public override Rect Bounds => GetBounds(Corners);
}

public sealed record HoldToShapeEllipseGeometry(
    Point Center,
    double RadiusX,
    double RadiusY,
    double RotationRadians)
    : HoldToShapeGeometry(HoldToShapeKind.Ellipse)
{
    public override Rect Bounds
    {
        get
        {
            var cosine = Math.Cos(RotationRadians);
            var sine = Math.Sin(RotationRadians);
            var halfWidth = Math.Sqrt(
                (RadiusX * RadiusX * cosine * cosine) +
                (RadiusY * RadiusY * sine * sine));
            var halfHeight = Math.Sqrt(
                (RadiusX * RadiusX * sine * sine) +
                (RadiusY * RadiusY * cosine * cosine));
            return new Rect(
                Center.X - halfWidth,
                Center.Y - halfHeight,
                halfWidth * 2,
                halfHeight * 2);
        }
    }
}

public sealed record HoldToShapeTriangleGeometry(Point First, Point Second, Point Third)
    : HoldToShapeGeometry(HoldToShapeKind.Triangle)
{
    public IReadOnlyList<Point> Vertices => [First, Second, Third];

    public override Rect Bounds => GetBounds(Vertices);
}

public sealed record HoldToShapeArcGeometry(
    Point Center,
    double Radius,
    double StartAngleRadians,
    double SweepAngleRadians)
    : HoldToShapeGeometry(HoldToShapeKind.Arc)
{
    public Point Start => PointAt(StartAngleRadians);

    public Point End => PointAt(StartAngleRadians + SweepAngleRadians);

    public Point Midpoint => PointAt(StartAngleRadians + (SweepAngleRadians / 2));

    public override Rect Bounds
    {
        get
        {
            var points = new List<Point> { Start, End };
            foreach (var angle in new[] { 0.0, Math.PI / 2, Math.PI, Math.PI * 3 / 2 })
            {
                if (ContainsAngle(angle))
                {
                    points.Add(PointAt(angle));
                }
            }

            return GetBounds(points);
        }
    }

    public Point PointAt(double angleRadians)
        => new(
            Center.X + (Math.Cos(angleRadians) * Radius),
            Center.Y + (Math.Sin(angleRadians) * Radius));

    private bool ContainsAngle(double angle)
    {
        var sweep = SweepAngleRadians;
        if (Math.Abs(sweep) >= Math.PI * 2)
        {
            return true;
        }

        var distance = sweep >= 0
            ? NormalizePositive(angle - StartAngleRadians)
            : NormalizePositive(StartAngleRadians - angle);
        return distance <= Math.Abs(sweep) + 1e-9;
    }

    private static double NormalizePositive(double angle)
    {
        var normalized = angle % (Math.PI * 2);
        return normalized < 0 ? normalized + (Math.PI * 2) : normalized;
    }
}
