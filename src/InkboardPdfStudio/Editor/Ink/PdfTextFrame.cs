using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

// Page coordinates are measured down from the top. Positive angles run
// clockwise. Keep exact quarter turns exact, including after save/reopen.
internal readonly struct TextAxes
{
    internal readonly double C, S;
    internal TextAxes(double degrees)
    {
        (C,S) = degrees switch
        {
            0 => (1d, 0d), 90 => (0d, 1d), -90 => (0d, -1d),
            -180 or 180 => (-1d, 0d),
            _ => (Math.Cos(degrees*Math.PI/180), Math.Sin(degrees*Math.PI/180))
        };
    }

    internal Point Project(Point p) => new(C*p.X - S*p.Y, S*p.X + C*p.Y);
    internal Point Align(Point p) => new(C*p.X + S*p.Y, C*p.Y - S*p.X);
    internal Vector Align(Vector p) => new(C*p.X + S*p.Y, C*p.Y - S*p.X);

    internal Rect Project(Rect r) => Envelope(r, C, S);
    internal Rect Align(Rect r) => Envelope(r, C, -S);
    private static Rect Envelope(Rect r, double c, double s)
    {
        if (r.IsEmpty) return r;
        return new(c*r.X - s*r.Y + Math.Min(c*r.Width,0) + Math.Min(-s*r.Height,0),
            s*r.X + c*r.Y + Math.Min(s*r.Width,0) + Math.Min(c*r.Height,0),
            Math.Abs(c*r.Width)+Math.Abs(s*r.Height), Math.Abs(s*r.Width)+Math.Abs(c*r.Height));
    }
}

public sealed partial record PdfTextBox
{
    // Width and Height are in the script's own frame. X,Y always refer to
    // the page-aligned bounding rectangle, including during drag and undo.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Rotation { get; init; }
    internal bool IsOblique => Rotation % 90 != 0;
    internal TextAxes Axes => new(Rotation);
    internal Rect LocalBounds => new(0,0,Width,Height);
    internal Point Origin
    {
        get
        {
            if (Rotation == 0) return new(X,Y);
            var frame = Axes.Project(LocalBounds);
            return new(X-frame.Left,Y-frame.Top);
        }
    }
    internal Point PagePoint(Point point) => Origin + (Vector)Axes.Project(point);
    internal Point LocalPoint(Point page) => (Point)Axes.Align(page-Origin);
    internal Rect PageArea(Rect area)
    {
        var bounds = Axes.Project(area);
        var origin = Origin;
        bounds.Offset(origin.X, origin.Y);
        return bounds;
    }
    internal PdfTextBox Reframe(Rect local)
    {
        var page = PageArea(local);
        return this with { X=page.X, Y=page.Y, Width=local.Width, Height=local.Height };
    }
}
