using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public enum HoldToShapeAnchorKind
{
    LineStart,
    LineEnd,
    ArrowTail,
    ArrowTip,
    RectangleTopLeft,
    RectangleTopRight,
    RectangleBottomRight,
    RectangleBottomLeft,
    RectangleTopEdge,
    RectangleRightEdge,
    RectangleBottomEdge,
    RectangleLeftEdge,
    RectangleRotation,
    EllipseRadiusX,
    EllipseRadiusY,
    EllipseRotation,
    TriangleFirst,
    TriangleSecond,
    TriangleThird,
    ArcStart,
    ArcMidpoint,
    ArcEnd,
}

public sealed record HoldToShapeAnchor(HoldToShapeAnchorKind Kind, Point Position);

public sealed class HoldToShapeAdjuster
{
    private const double MinimumDimension = 1;
    private const double Epsilon = 1e-9;
    private readonly HoldToShapeGeometry _baseline;

    public HoldToShapeAdjuster(HoldToShapeGeometry baseline)
    {
        _baseline = baseline ?? throw new ArgumentNullException(nameof(baseline));
    }

    public HoldToShapeGeometry Baseline => _baseline;

    public IReadOnlyList<HoldToShapeAnchor> GetAnchors()
        => _baseline switch
        {
            HoldToShapeLineGeometry line =>
            [
                new(HoldToShapeAnchorKind.LineStart, line.Start),
                new(HoldToShapeAnchorKind.LineEnd, line.End),
            ],
            HoldToShapeArrowGeometry arrow =>
            [
                new(HoldToShapeAnchorKind.ArrowTail, arrow.Tail),
                new(HoldToShapeAnchorKind.ArrowTip, arrow.Tip),
            ],
            HoldToShapeRotatedRectangleGeometry rectangle => GetRectangleAnchors(rectangle),
            HoldToShapeEllipseGeometry ellipse => GetEllipseAnchors(ellipse),
            HoldToShapeTriangleGeometry triangle =>
            [
                new(HoldToShapeAnchorKind.TriangleFirst, triangle.First),
                new(HoldToShapeAnchorKind.TriangleSecond, triangle.Second),
                new(HoldToShapeAnchorKind.TriangleThird, triangle.Third),
            ],
            HoldToShapeArcGeometry arc =>
            [
                new(HoldToShapeAnchorKind.ArcStart, arc.Start),
                new(HoldToShapeAnchorKind.ArcMidpoint, arc.Midpoint),
                new(HoldToShapeAnchorKind.ArcEnd, arc.End),
            ],
            _ => throw new NotSupportedException($"Unsupported hold-to-shape geometry '{_baseline.GetType().Name}'."),
        };

    public HoldToShapeGeometry Adjust(HoldToShapeAnchorKind anchor, Point position)
    {
        if (!IsFinite(position.X) || !IsFinite(position.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(position), "The adjustment point must be finite.");
        }

        return _baseline switch
        {
            HoldToShapeLineGeometry line => AdjustLine(line, anchor, position),
            HoldToShapeArrowGeometry arrow => AdjustArrow(arrow, anchor, position),
            HoldToShapeRotatedRectangleGeometry rectangle => AdjustRectangle(rectangle, anchor, position),
            HoldToShapeEllipseGeometry ellipse => AdjustEllipse(ellipse, anchor, position),
            HoldToShapeTriangleGeometry triangle => AdjustTriangle(triangle, anchor, position),
            HoldToShapeArcGeometry arc => AdjustArc(arc, anchor, position),
            _ => throw new NotSupportedException($"Unsupported hold-to-shape geometry '{_baseline.GetType().Name}'."),
        };
    }

    private static HoldToShapeGeometry AdjustLine(
        HoldToShapeLineGeometry line,
        HoldToShapeAnchorKind anchor,
        Point position)
        => anchor switch
        {
            HoldToShapeAnchorKind.LineStart => line with { Start = position },
            HoldToShapeAnchorKind.LineEnd => line with { End = position },
            _ => InvalidAnchor(line, anchor),
        };

    private static HoldToShapeGeometry AdjustArrow(
        HoldToShapeArrowGeometry arrow,
        HoldToShapeAnchorKind anchor,
        Point position)
    {
        return anchor switch
        {
            HoldToShapeAnchorKind.ArrowTip => TransformArrow(
                arrow,
                arrow.Tail,
                arrow.Tip,
                position,
                movingTip: true),
            HoldToShapeAnchorKind.ArrowTail => TransformArrow(
                arrow,
                arrow.Tip,
                arrow.Tail,
                position,
                movingTip: false),
            _ => InvalidAnchor(arrow, anchor),
        };
    }

    private static HoldToShapeArrowGeometry TransformArrow(
        HoldToShapeArrowGeometry arrow,
        Point pivot,
        Point originalMovingPoint,
        Point newMovingPoint,
        bool movingTip)
    {
        var originalVector = originalMovingPoint - pivot;
        var nextVector = newMovingPoint - pivot;
        if (originalVector.LengthSquared <= Epsilon || nextVector.LengthSquared <= Epsilon)
        {
            return arrow;
        }

        var scale = nextVector.Length / originalVector.Length;
        var angle = Math.Atan2(nextVector.Y, nextVector.X) -
                    Math.Atan2(originalVector.Y, originalVector.X);
        var firstWing = TransformPoint(arrow.FirstWing, pivot, scale, angle);
        var secondWing = TransformPoint(arrow.SecondWing, pivot, scale, angle);
        return movingTip
            ? new HoldToShapeArrowGeometry(pivot, newMovingPoint, firstWing, secondWing)
            : new HoldToShapeArrowGeometry(newMovingPoint, pivot, firstWing, secondWing);
    }

    private static HoldToShapeGeometry AdjustRectangle(
        HoldToShapeRotatedRectangleGeometry rectangle,
        HoldToShapeAnchorKind anchor,
        Point position)
    {
        var corners = rectangle.Corners;
        return anchor switch
        {
            HoldToShapeAnchorKind.RectangleTopLeft => ResizeRectangleFromCorner(rectangle, corners[2], position),
            HoldToShapeAnchorKind.RectangleTopRight => ResizeRectangleFromCorner(rectangle, corners[3], position),
            HoldToShapeAnchorKind.RectangleBottomRight => ResizeRectangleFromCorner(rectangle, corners[0], position),
            HoldToShapeAnchorKind.RectangleBottomLeft => ResizeRectangleFromCorner(rectangle, corners[1], position),
            HoldToShapeAnchorKind.RectangleTopEdge => ResizeRectangleFromEdge(rectangle, Midpoint(corners[2], corners[3]), position, resizeWidth: false),
            HoldToShapeAnchorKind.RectangleRightEdge => ResizeRectangleFromEdge(rectangle, Midpoint(corners[3], corners[0]), position, resizeWidth: true),
            HoldToShapeAnchorKind.RectangleBottomEdge => ResizeRectangleFromEdge(rectangle, Midpoint(corners[0], corners[1]), position, resizeWidth: false),
            HoldToShapeAnchorKind.RectangleLeftEdge => ResizeRectangleFromEdge(rectangle, Midpoint(corners[1], corners[2]), position, resizeWidth: true),
            HoldToShapeAnchorKind.RectangleRotation => rectangle with
            {
                RotationRadians = Math.Atan2(
                    position.Y - rectangle.Center.Y,
                    position.X - rectangle.Center.X) + (Math.PI / 2),
            },
            _ => InvalidAnchor(rectangle, anchor),
        };
    }

    private static HoldToShapeRotatedRectangleGeometry ResizeRectangleFromCorner(
        HoldToShapeRotatedRectangleGeometry rectangle,
        Point oppositeCorner,
        Point position)
    {
        var axisX = GetAxisX(rectangle.RotationRadians);
        var axisY = GetAxisY(rectangle.RotationRadians);
        var diagonal = position - oppositeCorner;
        return rectangle with
        {
            Center = Midpoint(oppositeCorner, position),
            Width = Math.Max(MinimumDimension, Math.Abs(Vector.Multiply(diagonal, axisX))),
            Height = Math.Max(MinimumDimension, Math.Abs(Vector.Multiply(diagonal, axisY))),
        };
    }

    private static HoldToShapeRotatedRectangleGeometry ResizeRectangleFromEdge(
        HoldToShapeRotatedRectangleGeometry rectangle,
        Point oppositeEdge,
        Point position,
        bool resizeWidth)
    {
        var axis = resizeWidth
            ? GetAxisX(rectangle.RotationRadians)
            : GetAxisY(rectangle.RotationRadians);
        var signedDistance = Vector.Multiply(position - oppositeEdge, axis);
        var projected = oppositeEdge + (axis * signedDistance);
        var dimension = Math.Max(MinimumDimension, Math.Abs(signedDistance));
        return resizeWidth
            ? rectangle with
            {
                Center = Midpoint(oppositeEdge, projected),
                Width = dimension,
            }
            : rectangle with
            {
                Center = Midpoint(oppositeEdge, projected),
                Height = dimension,
            };
    }

    private static HoldToShapeGeometry AdjustEllipse(
        HoldToShapeEllipseGeometry ellipse,
        HoldToShapeAnchorKind anchor,
        Point position)
    {
        var axisX = GetAxisX(ellipse.RotationRadians);
        var axisY = GetAxisY(ellipse.RotationRadians);
        return anchor switch
        {
            HoldToShapeAnchorKind.EllipseRadiusX => ellipse with
            {
                RadiusX = Math.Max(
                    MinimumDimension / 2,
                    Math.Abs(Vector.Multiply(position - ellipse.Center, axisX))),
            },
            HoldToShapeAnchorKind.EllipseRadiusY => ellipse with
            {
                RadiusY = Math.Max(
                    MinimumDimension / 2,
                    Math.Abs(Vector.Multiply(position - ellipse.Center, axisY))),
            },
            HoldToShapeAnchorKind.EllipseRotation => ellipse with
            {
                RotationRadians = Math.Atan2(
                    position.Y - ellipse.Center.Y,
                    position.X - ellipse.Center.X) + (Math.PI / 2),
            },
            _ => InvalidAnchor(ellipse, anchor),
        };
    }

    private static HoldToShapeGeometry AdjustTriangle(
        HoldToShapeTriangleGeometry triangle,
        HoldToShapeAnchorKind anchor,
        Point position)
        => anchor switch
        {
            HoldToShapeAnchorKind.TriangleFirst => triangle with { First = position },
            HoldToShapeAnchorKind.TriangleSecond => triangle with { Second = position },
            HoldToShapeAnchorKind.TriangleThird => triangle with { Third = position },
            _ => InvalidAnchor(triangle, anchor),
        };

    private static HoldToShapeGeometry AdjustArc(
        HoldToShapeArcGeometry arc,
        HoldToShapeAnchorKind anchor,
        Point position)
    {
        var first = arc.Start;
        var middle = arc.Midpoint;
        var last = arc.End;
        var adjusted = anchor switch
        {
            HoldToShapeAnchorKind.ArcStart => TryCreateArc(position, middle, last),
            HoldToShapeAnchorKind.ArcMidpoint => TryCreateArc(first, position, last),
            HoldToShapeAnchorKind.ArcEnd => TryCreateArc(first, middle, position),
            _ => throw new ArgumentException(
                $"Anchor '{anchor}' does not apply to {arc.Kind} geometry.",
                nameof(anchor)),
        };
        return adjusted ?? arc;
    }

    private static HoldToShapeArcGeometry? TryCreateArc(Point start, Point through, Point end)
    {
        var determinant = 2 *
                          ((start.X * (through.Y - end.Y)) +
                           (through.X * (end.Y - start.Y)) +
                           (end.X * (start.Y - through.Y)));
        if (Math.Abs(determinant) <= Epsilon)
        {
            return null;
        }

        var startSquared = (start.X * start.X) + (start.Y * start.Y);
        var throughSquared = (through.X * through.X) + (through.Y * through.Y);
        var endSquared = (end.X * end.X) + (end.Y * end.Y);
        var center = new Point(
            ((startSquared * (through.Y - end.Y)) +
             (throughSquared * (end.Y - start.Y)) +
             (endSquared * (start.Y - through.Y))) / determinant,
            ((startSquared * (end.X - through.X)) +
             (throughSquared * (start.X - end.X)) +
             (endSquared * (through.X - start.X))) / determinant);
        var radius = (start - center).Length;
        if (!IsFinite(center.X) || !IsFinite(center.Y) || !IsFinite(radius) || radius <= Epsilon)
        {
            return null;
        }

        var startAngle = Math.Atan2(start.Y - center.Y, start.X - center.X);
        var throughAngle = Math.Atan2(through.Y - center.Y, through.X - center.X);
        var endAngle = Math.Atan2(end.Y - center.Y, end.X - center.X);
        var counterClockwiseSweep = NormalizePositive(endAngle - startAngle);
        var counterClockwiseThrough = NormalizePositive(throughAngle - startAngle);
        var sweep = counterClockwiseThrough <= counterClockwiseSweep
            ? counterClockwiseSweep
            : -(Math.PI * 2 - counterClockwiseSweep);
        return new HoldToShapeArcGeometry(center, radius, startAngle, sweep);
    }

    private static IReadOnlyList<HoldToShapeAnchor> GetRectangleAnchors(
        HoldToShapeRotatedRectangleGeometry rectangle)
    {
        var corners = rectangle.Corners;
        var axisY = GetAxisY(rectangle.RotationRadians);
        var rotationOffset = Math.Max(16, Math.Max(rectangle.Width, rectangle.Height) * 0.2);
        return
        [
            new(HoldToShapeAnchorKind.RectangleTopLeft, corners[0]),
            new(HoldToShapeAnchorKind.RectangleTopRight, corners[1]),
            new(HoldToShapeAnchorKind.RectangleBottomRight, corners[2]),
            new(HoldToShapeAnchorKind.RectangleBottomLeft, corners[3]),
            new(HoldToShapeAnchorKind.RectangleTopEdge, Midpoint(corners[0], corners[1])),
            new(HoldToShapeAnchorKind.RectangleRightEdge, Midpoint(corners[1], corners[2])),
            new(HoldToShapeAnchorKind.RectangleBottomEdge, Midpoint(corners[2], corners[3])),
            new(HoldToShapeAnchorKind.RectangleLeftEdge, Midpoint(corners[3], corners[0])),
            new(
                HoldToShapeAnchorKind.RectangleRotation,
                rectangle.Center - (axisY * ((rectangle.Height / 2) + rotationOffset))),
        ];
    }

    private static IReadOnlyList<HoldToShapeAnchor> GetEllipseAnchors(
        HoldToShapeEllipseGeometry ellipse)
    {
        var axisX = GetAxisX(ellipse.RotationRadians);
        var axisY = GetAxisY(ellipse.RotationRadians);
        var rotationOffset = Math.Max(16, Math.Max(ellipse.RadiusX, ellipse.RadiusY) * 0.4);
        return
        [
            new(HoldToShapeAnchorKind.EllipseRadiusX, ellipse.Center + (axisX * ellipse.RadiusX)),
            new(HoldToShapeAnchorKind.EllipseRadiusY, ellipse.Center + (axisY * ellipse.RadiusY)),
            new(
                HoldToShapeAnchorKind.EllipseRotation,
                ellipse.Center - (axisY * (ellipse.RadiusY + rotationOffset))),
        ];
    }

    private static Point TransformPoint(Point point, Point pivot, double scale, double angle)
    {
        var offset = point - pivot;
        var cosine = Math.Cos(angle);
        var sine = Math.Sin(angle);
        return new Point(
            pivot.X + (scale * ((offset.X * cosine) - (offset.Y * sine))),
            pivot.Y + (scale * ((offset.X * sine) + (offset.Y * cosine))));
    }

    private static Vector GetAxisX(double rotationRadians)
        => new(Math.Cos(rotationRadians), Math.Sin(rotationRadians));

    private static Vector GetAxisY(double rotationRadians)
        => new(-Math.Sin(rotationRadians), Math.Cos(rotationRadians));

    private static Point Midpoint(Point first, Point second)
        => new((first.X + second.X) / 2, (first.Y + second.Y) / 2);

    private static T InvalidAnchor<T>(T geometry, HoldToShapeAnchorKind anchor)
        where T : HoldToShapeGeometry
        => throw new ArgumentException(
            $"Anchor '{anchor}' does not apply to {geometry.Kind} geometry.",
            nameof(anchor));

    private static double NormalizePositive(double angle)
    {
        var normalized = angle % (Math.PI * 2);
        return normalized < 0 ? normalized + (Math.PI * 2) : normalized;
    }

    private static bool IsFinite(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value);
}
