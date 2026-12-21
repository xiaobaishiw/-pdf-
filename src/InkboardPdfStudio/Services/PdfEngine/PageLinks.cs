using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.PdfEngine;

internal sealed class PageLink(Rect bounds, LocalDestination target, Point[][]? regions)
{
    internal Rect Bounds { get; } = bounds;
    internal LocalDestination Target { get; } = target;

    internal bool Contains(Point point)
    {
        if (!Bounds.Contains(point)) return false;
        if (regions == null) return true;
        foreach (var corners in regions)
        {
            var inside = true;
            for (var i = 0; i < 4; i++)
            {
                if (Vector.CrossProduct(corners[(i+1)%4] - corners[i], point - corners[i]) >= -.0001) continue;
                inside = false;
                break;
            }
            if (inside) return true;
        }
        return false;
    }
}

/// <summary>Collect links during the existing annotation pass. Keep only view
/// rectangles and page numbers once the PDF reader closes.</summary>
internal sealed class PageLinks
{
    private readonly Dictionary<int, List<PdfDictionary>> _items = [];
    private int _remaining = 16384;

    internal void Collect(int number, PdfDictionary item)
    {
        if (_remaining == 0) return;
        if (!_items.TryGetValue(number, out var items)) _items.Add(number, items = []);
        if (items.Count >= 512) return;
        items.Add(item);
        _remaining--;
    }

    internal void Attach(PdfDocument pdf, PdfEnginePageLayout[] layouts)
    {
        if (_items.Count == 0) return;
        var destinations = new LocalDestinations(pdf, layouts, default);
        var limited = false;
        foreach (var (page, items) in _items)
        {
            var layout = layouts[page - 1];
            var links = new List<PageLink>();
            foreach (var item in items)
            {
                try
                {
                    if (Bounds(item, layout.Coordinates) is { } area &&
                        destinations.Read(item, ref limited, link: true) is { } target &&
                        ReadRegions(item, layout.Coordinates, out var regions))
                        links.Add(new(area, target, regions));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A damaged link cannot make its page unreadable.
                }
            }
            if (links.Count != 0) layouts[page - 1] = layout with { Links = links.ToArray() };
        }
    }

    // Some writers list the corners in perimeter order, others in two rows.
    // Sort about the center, require a convex shape, and keep multi-line gaps inert.
    private static bool ReadRegions(PdfDictionary item, PageCoordinates page, out Point[][]? regions)
    {
        regions = null;
        if (!item.ContainsKey(PdfName.QuadPoints)) return true;
        if (item.GetAsArray(PdfName.QuadPoints) is not { } points ||
            points.Size() is 0 or > 128 || points.Size() % 8 != 0) return false;
        regions = new Point[points.Size() / 8][];
        for (var n = 0; n < regions.Length; n++)
        {
            var corners = regions[n] = new Point[4];
            var center = new Point();
            for (var j = 0; j < 4; j++)
            {
                if (points.GetAsNumber(8*n+2*j) is not { } x || points.GetAsNumber(8*n+2*j+1) is not { } y)
                    return false;
                var point = corners[j] = page.FromPdf(x.DoubleValue(), y.DoubleValue());
                if (!double.IsFinite(point.X + point.Y)) return false;
                center.X += point.X / 4;
                center.Y += point.Y / 4;
            }
            double Angle(Point p) => Math.Atan2(p.Y - center.Y, p.X - center.X);
            Array.Sort(corners, (a,b) => Angle(a).CompareTo(Angle(b)));
            for (var i = 0; i < 4; i++)
                if (!(Vector.CrossProduct(corners[(i+1)%4] - corners[i],
                    corners[(i+2)%4] - corners[i]) > .0001)) return false;
        }
        return true;
    }

    private static Rect? Bounds(PdfDictionary item, PageCoordinates page)
    {
        // Skip hidden, optional or view-dependent annotations.
        if (item.ContainsKey(PdfName.OC) ||
            item.ContainsKey(PdfName.F) && (item.GetAsNumber(PdfName.F) is not { } flags ||
                (flags.IntValue() & (1 | 2 | 8 | 16 | 32 | 256)) != 0) ||
            item.GetAsArray(PdfName.Rect) is not { } rect || rect.Size() != 4) return null;
        Span<double> xy = stackalloc double[4];
        for (var i = 0; i < 4; i++)
        {
            if (rect.GetAsNumber(i) is not { } value || !double.IsFinite(xy[i] = value.DoubleValue())) return null;
        }
        var bounds = new Rect(page.FromPdf(xy[0], xy[1]), page.FromPdf(xy[2], xy[3]));
        bounds.Intersect(page.Bounds);
        return bounds.Width > 0 && bounds.Height > 0 ? bounds : null;
    }
}
