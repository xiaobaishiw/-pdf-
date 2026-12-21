using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.Text;

internal static partial class PdfScanTextEditor
{
    private readonly record struct ColumnCut(bool OtherAtRight, Rect Neighbour, bool Below = false, bool Detached = false);

    // A proofing proposal still refers to the raw row. If it exactly
    // spans the visible label, verify the same pixels as an inline edit.
    internal static TextLine? ProofLabel(TextLine raw, int start, int count, IReadOnlyList<TextLine> source)
    {
        if (start is < 0 or > 1 || count < 2 || count != raw.Atoms.Count - 1) return null;
        var visible = new TextLine(raw.Atoms.Skip(start).Take(count).ToArray());
        return HasDuplicateEdge(visible, raw, source, out _) ? visible : null;
    }

    // MergeRecognized can leave only a prefix or suffix of a raw detector
    // row visible. Never treat that same row as a separate graphic. Accept
    // only one discarded edge atom and prove who suppressed it, in the
    // original merge order. The raw pixel boundary is checked separately.
    private static bool HasDuplicateEdge(TextLine line, TextLine raw, IReadOnlyList<TextLine> source,
        out ColumnCut boundary)
    {
        boundary = default;
        int n = line.Atoms.Count;
        if (n is < 2 or > 24 || raw.Atoms.Count != n + 1 || raw.Excluded || line.Excluded ||
            raw.Confidence < .94 || !line.Bounds.Contains(Center(raw.Bounds)) ||
            raw.Atoms.Any(a => a.Origin != TextOrigin.Recognized || a.IsSpace ||
                a.Quad.Direction.X <= 0 || Math.Abs(a.Quad.Direction.Y) > .06 * a.Quad.Width) ||
            line.Text.Count(char.IsAsciiLetterOrDigit) < 1 ||
            !line.Text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or ')')) return false;

        bool right = line.Atoms.SequenceEqual(raw.Atoms.Take(n));
        if (!right && !line.Atoms.SequenceEqual(raw.Atoms.Skip(1))) return false;
        var extra = raw.Atoms[right ? n : 0];
        // A correction may apply to the complete visible selection. The
        // suppressed edge itself must never contain a reviewed character.
        if (extra.Corrected || line.Atoms.Any(t => t.Corrected) && !line.Atoms.All(t => t.Corrected))
            return false;
        var a = line.Bounds;
        if (right ? extra.Quad.Center.X <= a.Right : extra.Quad.Center.X >= a.Left) return false;

        TextLine? owner = null;
        bool seen = false;
        foreach (var other in source)
        {
            if (ReferenceEquals(other, raw))
            {
                seen = true;
                continue;
            }
            var b = other.Bounds;
            if (!b.IntersectsWith(raw.Bounds)) continue;
            if (b.IntersectsWith(a) || other.Excluded || seen || owner != null || other.Confidence < .94 ||
                other.Atoms.Count < 2 || other.Atoms.Any(t => t.Corrected || t.Origin != TextOrigin.Recognized))
                return false;
            double space = right ? b.Left - a.Right : a.Left - b.Right;
            var first = other.Atoms[right ? 0 : other.Atoms.Count - 1];
            if (space < .38 * a.Height || Math.Abs(Center(a).Y - Center(b).Y) > .32 * a.Height ||
                first.IsSpace || first.Confidence < .90 || first.Quad.Direction.X <= 0 ||
                Math.Abs(first.Quad.Direction.Y) > .06 * first.Quad.Width ||
                !PageTextIndex.OverlapsText(extra, first)) return false;
            owner = other;
        }
        if (!seen || owner == null) return false;
        boundary = new(right, owner.Bounds, Detached: true);
        return true;
    }

    // Short captions sometimes contain a large detector margin on one side.
    // A proposed seam becomes usable only after a separate check of the
    // original pixels at the edge of the sample. Never cut connected ink.
    internal static bool CanTestColumn(TextLine row, TextLine other, double xOverlap)
    {
        var a = row.Bounds;
        var b = other.Bounds;
        static bool Clear(TextLine l) => l.Confidence >= .94 && l.Text.Length is >=2 and <=16 &&
            l.Text.All(char.IsAsciiLetterOrDigit) && l.Atoms.All(a =>
                a.Origin == TextOrigin.Recognized && a.Quad.Direction.X > 0 &&
                Math.Abs(a.Quad.Direction.Y) <= .07*a.Quad.Width);
        return Clear(row) && Clear(other) && xOverlap <= .41*Math.Min(a.Width,b.Width) &&
            Math.Min(a.Height,b.Height) >= .72*Math.Max(a.Height,b.Height) &&
            Math.Abs(Center(a).Y-Center(b).Y) < .33*Math.Min(a.Height,b.Height);
    }

    private static ScanInkSeparation.Result CheckColumns(ScanInkSeparation.Result result,
        Color[] pixels, IReadOnlyList<ColumnCut> limits, bool jpeg)
    {
        var map=result.Map;
        var w=map.Width;
        var h=map.Height;
        if (result.UprightScore > .1 || !double.IsFinite(result.UprightScore) ||
            result.Underline || map.HasShadow || w<16 || h<15)
            throw Restricted("两列标签靠得太近，无法确认全部字形");
        var guarded = result.GuardedInk.ToList();
        foreach(var cut in limits)
        {
            var gap=jpeg?4:3;
            if (cut.Below) gap = jpeg ? 3 : 2;
            for (int n=0;n<(cut.Below?w:h);n++)
            for (int i=0;i<gap;i++)
            {
                int x=cut.Below?n:cut.OtherAtRight?w-1-i:i;
                int y=cut.Below?h-1-i:n;
                var color=pixels[y*w+x];
                var expected=map.At(x,y);
                if (map.Mask[y*w+x] is 1 or 4 ||
                    Math.Max(Math.Abs(color.R-expected.R), Math.Max(Math.Abs(color.G-expected.G),
                        Math.Abs(color.B-expected.B))) > (jpeg ? 23 : 10))
                    throw Restricted("文字与邻列之间没有连续的纸面空隙");
                // This strip belongs to the protected neighbour, including
                // anti-aliasing halos in the same compression block.
                map.Mask[y*w+x]=0;
            }
            var r=cut.Neighbour;
            if (cut.Detached)
            {
                // This neighbour has its own complete block. Keep it editable.
                // Reserve the verified edge in the gap, not its whole line.
                double edge = cut.OtherAtRight ? map.Area.Right : map.Area.Left;
                double distance = cut.OtherAtRight ? r.Left - edge : edge - r.Right;
                if (distance <= 0) throw Restricted("无法核对相邻文字的位置");
                var stripe = Math.Min(distance / 2, map.Area.Width / map.Width * gap);
                guarded.Add(new(cut.OtherAtRight ? edge : edge - stripe, map.Area.Top, stripe, map.Area.Height));
                continue;
            }
            if (cut.Below)
            {
                if (map.Area.Bottom>=r.Bottom) throw Restricted("无法确定相邻文字的边界");
                guarded.Add(new(r.Left,map.Area.Bottom,r.Width,r.Bottom-map.Area.Bottom));
                continue;
            }
            double a=cut.OtherAtRight?map.Area.Right:Math.Min(map.Area.Left,r.Left);
            double b=cut.OtherAtRight?Math.Max(map.Area.Right,r.Right):map.Area.Left;
            if (!(b>a)) throw Restricted("无法核对相邻标签的位置");
            guarded.Add(new(a,r.Top,b-a,r.Height));
        }
        return result with {GuardedInk=guarded};
    }
}
