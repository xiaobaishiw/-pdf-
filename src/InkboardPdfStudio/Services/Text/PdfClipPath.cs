using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.Text;

// Only promote a path to a rectangle after checking every edge. Print drivers
// emit either "re" or a closed four-corner polyline, often after a Y flip.
internal sealed class PdfClipPath
{
    private readonly List<Point> _corners = new(5);
    private bool _other;

    public void Clear()
    {
        _corners.Clear();
        _other = false;
    }

    internal void Add(string op, Matrix transform, PageCoordinates space, Func<int, double> value)
    {
        if (_other) return;
        Point Map(double x, double y)
        {
            var pt = transform.Transform(new Point(x, y));
            return space.FromPdf(pt.X, pt.Y);
        }
        switch (op)
        {
            case "re" when _corners.Count == 0:
                var x = value(0);
                var y = value(1);
                var w = value(2);
                var h = value(3);
                _corners.Add(Map(x, y));
                _corners.Add(Map(x + w, y));
                _corners.Add(Map(x + w, y + h));
                _corners.Add(Map(x, y + h));
                break;
            case "m" when _corners.Count == 0:
            case "l" when _corners.Count is > 0 and < 5:
                _corners.Add(Map(value(0), value(1)));
                break;
            case "h" when _corners.Count is 4 or 5:
                break;
            default:
                _other = true;
                break;
        }
    }

    public Rect Bounds()
    {
        const double epsilon = .001;
        if (_other || _corners.Count is < 4 or > 5 ||
            _corners.Count == 5 && (_corners[4] - _corners[0]).Length > epsilon) return Rect.Empty;
        var bounds = new Rect(_corners[0], _corners[2]);
        if (bounds.Width <= epsilon || bounds.Height <= epsilon) return Rect.Empty;
        // Opposite corners must lie on opposite sides of both diagonals.
        var a = new Point(_corners[2].X, _corners[0].Y);
        var b = new Point(_corners[0].X, _corners[2].Y);
        if ((_corners[1] - a).Length <= epsilon && (_corners[3] - b).Length <= epsilon ||
            (_corners[1] - b).Length <= epsilon && (_corners[3] - a).Length <= epsilon)
            return bounds;
        return Rect.Empty;
    }
}
