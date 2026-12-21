using System.Windows;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Only the geometry of the selected glyphs. Coordinates are fractions
/// of the displayed, rotated crop box, shared by the study view and its exercises.</summary>
internal sealed class RecallMask
{
    internal IReadOnlyList<TextQuad> Bands { get; }
    internal bool Uncertain { get; }
    internal Point Focus => Bands[0].Center;

    internal bool IsArea { get; }

    // Only explicit, editable on-page rectangles. There is no inferred
    // transcript and no need to inspect the page pixels or launch OCR.
    internal static RecallMask? Box(Rect bounds, Size page)
    {
        if (page.IsEmpty || bounds.IsEmpty || !double.IsFinite(page.Width + page.Height) ||
            !double.IsFinite(bounds.Left + bounds.Top + bounds.Right + bounds.Bottom) ||
            page.Width <= 0 || page.Height <= 0 || bounds.Left < -.01 || bounds.Top < -.01 ||
            bounds.Right > page.Width + .01 || bounds.Bottom > page.Height + .01) return null;
        bounds.Intersect(new Rect(page));
        var minimum = Math.Max(6, Math.Max(page.Width, page.Height) * .004);
        if (bounds.Width < minimum || bounds.Height < minimum) return null;
        var quad = TextQuad.FromRect(bounds).Map(p => ReviewItem.Relative(p, page));
        return new([quad], false, true);
    }

    private RecallMask(List<TextQuad> bands, bool uncertain, bool area = false)
    {
        Bands = bands.AsReadOnly();
        Uncertain = uncertain;
        IsArea = area;
    }

    internal static RecallMask? From(PageTextRange range, Size page)
    {
        if (!double.IsFinite(page.Width + page.Height) || page.Width <= 0 || page.Height <= 0 ||
            range.Atoms.Count is 0 or > 512 || !range.Text.Any(char.IsLetterOrDigit)) return null;
        var bands = new List<TextQuad>();
        var along = new Vector();
        var down = new Vector();
        var extent = Rect.Empty;
        bool uncertain = false;
        foreach (var atom in range.Atoms)
        {
            if (atom.IsSpace) continue;
            var q = atom.Quad;
            var em = q.Height;
            var length = q.Width;
            if (!double.IsFinite(em + length + q.BottomRight.X + q.BottomRight.Y) ||
                length <= .01 || em <= .01 || em > Math.Max(page.Width, page.Height) * .45 ||
                q.Bounds.Left < -em * .3 || q.Bounds.Top < -em * .3 ||
                q.Bounds.Right > page.Width + em * .3 || q.Bounds.Bottom > page.Height + em * .3 ||
                Math.Abs(Vector.CrossProduct(q.Direction, q.BottomLeft - q.TopLeft)) < .5 * length * em) return null;
            uncertain |= atom.IsUncertain && !atom.Corrected;
            var direction = q.Direction / length;
            if (!extent.IsEmpty && Vector.Multiply(direction, along) > .985)
            {
                var next = q.Map(Project).Bounds;
                var unit = Math.Min(extent.Height, next.Height);
                var gap = next.Left - extent.Right;
                if (unit > 0 && gap >= -.75 * unit && gap <= .42 * unit &&
                    Math.Abs(next.Top + next.Height / 2 - extent.Top - extent.Height / 2) <= .43 * unit)
                {
                    extent.Union(next);
                    continue;
                }
            }
            if (!extent.IsEmpty) Finish();
            if (bands.Count >= 64) return null;
            along = direction;
            down = new(-along.Y, along.X);
            extent = q.Map(Project).Bounds;
        }
        if (extent.IsEmpty) return null;
        Finish();
        return new(bands, uncertain);

        Point Project(Point p) => new(p.X * along.X + p.Y * along.Y, p.X * down.X + p.Y * down.Y);
        Point Fraction(Point p) => new((p.X * along.X + p.Y * down.X) / page.Width,
            (p.X * along.Y + p.Y * down.Y) / page.Height);

        void Finish()
        {
            // Ink may extend slightly beyond the font box. Pad in the baseline's
            // own axes. The surface clips the result at the paper edge.
            extent.Inflate(extent.Height * .085, extent.Height * .115);
            bands.Add(TextQuad.FromRect(extent).Map(Fraction));
        }
    }

    internal bool SameAs(RecallMask? other) => other != null && IsArea == other.IsArea &&
        Uncertain == other.Uncertain && Bands.SequenceEqual(other.Bands);
}

/// <summary>Question order is the filtered reading order. All other answers
/// in this set stay covered, including on adjacent continuous pages.</summary>
internal sealed class RecallSet
{
    internal ReviewItem[] Questions { get; }
    private readonly Dictionary<int, ReviewItem[]> _pages;
    internal IReadOnlyList<ReviewItem> OnPage(int number) =>
        _pages.TryGetValue(number, out var items) ? items : Array.Empty<ReviewItem>();

    internal RecallSet(IEnumerable<ReviewItem> items)
    {
        Questions = items.Where(Eligible).ToArray();
        _pages = Questions.GroupBy(item => item.PageNumber).ToDictionary(g => g.Key, g => g.ToArray());
    }

    internal static bool Eligible(ReviewItem item) => item is { Mask: not null, Partial: false } &&
        (item.IsArea
            ? item is { Kind: ReviewKind.Mark, External: false, Quads.Length: 1 }
            : item.Quote.Length > 0 && (item.Kind == ReviewKind.Mark || item is { Kind: ReviewKind.Ink, Highlighter: true }));
}

internal sealed record RecallFrame(int Document, RecallSet Set, ReviewItem Active, bool Revealed);
