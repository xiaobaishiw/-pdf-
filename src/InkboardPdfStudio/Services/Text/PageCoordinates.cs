using System.Windows;
using iText.Kernel.Pdf;
using PdfRect = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Top-left, rotated crop box in page units. Only this boundary converts PDF y-up coordinates.</summary>
public readonly record struct PageCoordinates(double X, double Y, double Width, double Height, int Rotation, double UserUnit = 1)
{
    public static PageCoordinates FromPage(PdfPage page)
    {
        var crop = page.GetCropBox();
        var media = page.GetMediaBox();
        var x = Math.Max(crop.GetLeft(), media.GetLeft());
        var y = Math.Max(crop.GetBottom(), media.GetBottom());
        var right = Math.Min(crop.GetRight(), media.GetRight());
        var top = Math.Min(crop.GetTop(), media.GetTop());
        if (right <= x || top <= y)
            return new(media.GetLeft(), media.GetBottom(), media.GetWidth(), media.GetHeight(), 0);

        var unit = page.GetPdfObject().GetAsNumber(PdfName.UserUnit)?.DoubleValue() ?? 1d;
        return new(x, y, right - x, top - y, (page.GetRotation() % 360 + 360) % 360, unit > 0 ? unit : 1);
    }

    public Size Size => Rotation is 90 or 270 ? new(Height, Width) : new(Width, Height);
    public Rect Bounds => new(new Point(), Size);
    public Point FromPdf(double x, double y)
    {
        var u = x - X;
        var v = y - Y;
        return Rotation switch
        {
            90 => new(v, u),
            180 => new(Width - u, v),
            270 => new(Height - v, Width - u),
            _ => new(u, Height - v)
        };
    }

    public Point ToPdf(Point p) => Rotation switch
    {
        90 => new(X + p.Y, Y + p.X),
        180 => new(X + Width - p.X, Y + p.Y),
        270 => new(X + Width - p.Y, Y + Height - p.X),
        _ => new(X + p.X, Y + Height - p.Y)
    };

    public Point FromView(Point p, Size view) => new(
        p.X * Size.Width / Math.Max(0.001, view.Width), p.Y * Size.Height / Math.Max(0.001, view.Height));
    public Rect FromView(Rect r, Size view) => new(FromView(r.TopLeft, view), FromView(r.BottomRight, view));
    public Point ToView(Point p, Size view) => new(p.X * view.Width / Size.Width, p.Y * view.Height / Size.Height);
    public Rect ToView(Rect r, Size view) => new(ToView(r.TopLeft, view), ToView(r.BottomRight, view));
    public PdfRect ToPdfBounds(Rect rect)
    {
        var box = new Rect(ToPdf(rect.TopLeft), ToPdf(rect.BottomRight));
        return new((float)box.Left, (float)box.Top, (float)box.Width, (float)box.Height);
    }
}

public readonly record struct TextQuad(Point TopLeft, Point TopRight, Point BottomLeft, Point BottomRight)
{
    public static TextQuad FromRect(Rect bounds) => new(bounds.TopLeft, bounds.TopRight, bounds.BottomLeft, bounds.BottomRight);
    public Rect Bounds => Rect.Union(new Rect(TopLeft, BottomRight), new Rect(TopRight, BottomLeft));
    public Point Center => TopLeft + (BottomRight - TopLeft) * .5;
    public Vector Direction => TopRight - TopLeft;
    public double Height => (BottomLeft - TopLeft).Length;
    public double Width => Direction.Length;
    public TextQuad Map(Func<Point, Point> map) => new(map(TopLeft), map(TopRight), map(BottomLeft), map(BottomRight));
    public TextQuad Slice(double start, double end) => new(
        TopLeft + Direction * start, TopLeft + Direction * end,
        BottomLeft + (BottomRight - BottomLeft) * start, BottomLeft + (BottomRight - BottomLeft) * end);
    public double Projection(Point point) => Vector.Multiply(point - TopLeft, Direction) / Math.Max(0.0001, Direction.LengthSquared);
    // Bounding rectangles of sloping lines often contain unrelated labels.
    // Clip convex quadrilaterals in their own axes before suppressing a hit.
    internal double SharedFraction(TextQuad other)
    {
        var a = Bounds;
        var b = other.Bounds;
        var cover = Rect.Intersect(a, b);
        if (cover.IsEmpty || cover.Width <= 0 || cover.Height <= 0) return 0;
        static bool Straight(TextQuad q) => Math.Abs(q.Direction.X * q.Direction.Y) < .00001 &&
            Math.Abs((q.BottomLeft.X-q.TopLeft.X) * (q.BottomLeft.Y-q.TopLeft.Y)) < .00001;
        if (Straight(this) && Straight(other))
            return cover.Width * cover.Height / Math.Min(a.Width * a.Height,b.Width * b.Height);
        var areaA = Math.Abs(Vector.CrossProduct(Direction, BottomLeft - TopLeft));
        var areaB = Vector.CrossProduct(other.Direction, other.BottomLeft - other.TopLeft);
        var limit = Math.Min(areaA, Math.Abs(areaB));
        if (!(limit > .0001)) return 0;
        var sign = Math.Sign(areaB);
        Span<Point> points = stackalloc Point[12];
        Span<Point> output = stackalloc Point[12];
        points[0] = TopLeft; points[1] = TopRight; points[2] = BottomRight; points[3] = BottomLeft;
        Span<Point> rim = stackalloc Point[] { other.TopLeft,other.TopRight,other.BottomRight,other.BottomLeft };
        int count = 4;
        for (int i = 0; i < rim.Length; i++)
        {
            var edge = rim[(i+1)%4] - rim[i];
            var last = points[count-1];
            var before = sign * Vector.CrossProduct(edge, last-rim[i]);
            int n = 0;
            for (int j = 0; j < count; j++)
            {
                var p = points[j];
                var side = sign * Vector.CrossProduct(edge,p-rim[i]);
                if ((before < 0) != (side < 0)) output[n++] = last + (p - last) * (before / (before-side));
                if (side >= 0) output[n++] = p;
                last = p;
                before = side;
            }
            if (n < 3) return 0;
            output[..n].CopyTo(points);
            count = n;
        }
        double twice = 0;
        for (int i = 2; i < count; i++)
            twice += Vector.CrossProduct(points[i-1]-points[0],points[i]-points[0]);
        return Math.Min(1, Math.Abs(twice) / (2*limit));
    }

    public bool Contains(Point point, double tolerance = 0)
    {
        var u = Direction;
        var v = BottomLeft - TopLeft;
        var d = point - TopLeft;
        var determinant = Vector.CrossProduct(u, v);
        if (Math.Abs(determinant) < .0001) return false;
        var x = Vector.CrossProduct(d, v) / determinant;
        var y = Vector.CrossProduct(u, d) / determinant;
        var dx = tolerance / Math.Max(.01, u.Length);
        var dy = tolerance / Math.Max(.01, v.Length);
        return x >= -dx && x <= 1 + dx && y >= -dy && y <= 1 + dy;
    }
}
