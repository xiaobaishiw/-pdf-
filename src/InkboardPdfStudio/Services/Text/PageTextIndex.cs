using System.Text;
using System.Windows;

namespace InkboardPdfStudio.Services.Text;

/// <summary>One immutable source of truth for hit tests, selection paint and clipboard.</summary>
public sealed class PageTextIndex
{
    public PageCoordinates Space { get; }
    public IReadOnlyList<TextLine> Lines { get; }

    public PageTextIndex(PageCoordinates space, IEnumerable<TextLine> lines)
    {
        Space = space;
        Lines = Ordered(lines.Where(l => l.Atoms.Count > 0 && l.Bounds.IntersectsWith(space.Bounds)));
    }

    public static IReadOnlyList<TextLine> Ordered(IEnumerable<TextLine> lines)
    {
        var input = lines.ToList();
        if (input.Count < 2) return input;
        // Sort sideways/upsidedown scans in their reading frame, leaving all hit geometry in page space.
        static int Quarter(TextLine l)
        {
            var d = l.Atoms[0].Quad.Direction;
            return Math.Abs(d.X) >= Math.Abs(d.Y) ? (d.X > 0 ? 0 : 2) : (d.Y > 0 ? 1 : 3);
        }
        var dominant = input.GroupBy(Quarter).MaxBy(g => g.Sum(l => l.Atoms.Count))!;
        if (dominant.Key == 0 || dominant.Count() * 2 < input.Count)
            return ReadingOrder(input, 0).ToArray();
        Point Rotate(Point p) => dominant.Key switch
        {
            1 => new(p.Y, -p.X),
            2 => new(-p.X, -p.Y),
            _ => new(-p.Y, p.X)
        };
        var rotated = input.ToDictionary(l => l.Map(Rotate), l => l);
        return ReadingOrder(rotated.Keys.ToList(), 0).Select(l => rotated[l]).ToArray();
    }

    private static IEnumerable<TextLine> ReadingOrder(List<TextLine> input, int depth)
    {
        if (input.Count < 2) return input;
        if (depth > 12) return RowPeers(input.OrderBy(l => l.Bounds.Top).ToList());
        var typical = input.Select(l => Math.Min(l.Bounds.Height, l.Bounds.Width)).Order().ElementAt(input.Count / 2);
        var ordered = input.OrderBy(l => l.Bounds.Left).ToList();
        var right = ordered[0].Bounds.Right;
        for (var i = 1; i < ordered.Count; i++)
        {
            var r = ordered[i].Bounds;
            if (r.Left - right > Math.Max(5, typical * 1.25) && i >= 2 && input.Count - i >= 2)
                return ReadingOrder(ordered[..i], depth + 1).Concat(ReadingOrder(ordered[i..], depth + 1));
            right = Math.Max(right, r.Right);
        }

        ordered = input.OrderBy(l => l.Bounds.Top).ThenBy(l => l.Bounds.Left).ToList();
        // A full-width heading often bridges otherwise independent columns.
        var bottom = ordered[0].Bounds.Bottom;
        var largest = Math.Max(2, typical * .62);
        var split = -1;
        for (var i = 1; i < ordered.Count; i++)
        {
            var r = ordered[i].Bounds;
            if (r.Top - bottom > largest)
            {
                largest = r.Top - bottom;
                split = i;
            }
            bottom = Math.Max(bottom, r.Bottom);
        }
        if (split > 0) return ReadingOrder(ordered[..split], depth + 1).Concat(ReadingOrder(ordered[split..], depth + 1));
        if (ordered.Count >= 5)
        {
            var overall = ordered.Aggregate(Rect.Empty, (r, l) => Rect.Union(r, l.Bounds));
            var row = ordered[0].Bounds;
            if (row.Width >= overall.Width * .65 && row.Bottom <= ordered[1].Bounds.Top + .1 * typical)
                return ordered.Take(1).Concat(ReadingOrder(ordered[1..], depth + 1));
        }
        return RowPeers(ordered);
    }

    // Small differences in detected ascents must not put the page number before
    // the left-hand heading. Resolve horizontal neighbours only after splitting columns.
    private static IEnumerable<TextLine> RowPeers(List<TextLine> rows)
    {
        var first = 0;
        while (first < rows.Count)
        {
            var anchor = rows[first].Bounds;
            var end = first + 1;
            while (end < rows.Count)
            {
                var next = rows[end].Bounds;
                var overlap = Math.Min(anchor.Bottom, next.Bottom) - Math.Max(anchor.Top, next.Top);
                if (overlap < Math.Min(anchor.Height, next.Height) * .63 ||
                    Math.Min(anchor.Right, next.Right) - Math.Max(anchor.Left, next.Left) > 0) break;
                end++;
            }
            if (first + 1 == end) yield return rows[first];
            else foreach (var item in rows[first..end].OrderBy(l => l.Bounds.Left)) yield return item;
            first = end;
        }
    }

    public bool Hit(Point point, double tolerance) => Lines.Any(l =>
        Near(l.Bounds, point, tolerance) && l.Atoms.Any(a => !a.IsSpace && a.Quad.Contains(point, tolerance)));

    private static bool Near(Rect rect, Point p, double tolerance)
    {
        rect.Inflate(tolerance, tolerance);
        return rect.Contains(p);
    }

    private TextAnchor Closest(Point p, bool end)
    {
        var closest = new TextAnchor(0, 0);
        var best = double.PositiveInfinity;
        for (var row = 0; row < Lines.Count; row++)
        {
            var line = Lines[row];
            var lineDistance = Distance(line.Bounds, p);
            if (lineDistance > best) continue;
            for (var j = 0; j < line.Atoms.Count; j++)
            {
                var q = line.Atoms[j].Quad;
                var d = Distance(q.Bounds, p);
                if (d >= best) continue;
                best = d;
                var pos = q.Projection(p);
                closest = new(row, j + (pos > (end ? .18 : .82) ? 1 : 0));
                if (best == 0 && q.Contains(p)) return closest;
            }
        }
        return closest;
    }

    private static double Distance(Rect bounds, Point p)
    {
        var dx = Math.Max(0, Math.Max(bounds.Left - p.X, p.X - bounds.Right));
        var dy = Math.Max(0, Math.Max(bounds.Top - p.Y, p.Y - bounds.Bottom));
        return dx * dx + dy * dy;
    }

    public PageTextRange? Select(int page, Point start, Point end)
    {
        if (Lines.Count == 0) return null;
        var a = Closest(start, false);
        var b = Closest(end, true);
        if (a.Line > b.Line || a.Line == b.Line &&
            Vector.Multiply(end - start, Lines[a.Line].Atoms[0].Quad.Direction) < 0)
        {
            a = Closest(end, false);
            b = Closest(start, true);
        }
        return Between(page, a, b);
    }

    internal PageTextRange? Between(int page, TextAnchor a, TextAnchor b) =>
        MakeRange(page, Enumerable.Range(a.Line, Math.Max(0, b.Line - a.Line + 1)).Select(i =>
            (i, Lines[i].Atoms.Skip(i == a.Line ? a.Offset : 0)
                .Take(i == b.Line ? Math.Max(0, b.Offset - (a.Line == i ? a.Offset : 0)) : int.MaxValue))));

    public PageTextRange? Within(int page, Rect area) => MakeRange(page, Lines.Select((l, i) =>
        (i, l.Atoms.Where(a => area.Contains(a.Quad.Center)))));

    public PageTextRange? WholeLine(int page, int index) =>
        MakeRange(page, [(index, Lines[index].Atoms.AsEnumerable())]);

    private static PageTextRange? MakeRange(int page, IEnumerable<(int Row, IEnumerable<TextAtom> Values)> selected)
    {
        var text = new StringBuilder();
        var geometry = new List<TextQuad>();
        var atoms = new List<TextAtom>();
        var rows = new List<int>();
        foreach (var (row, values) in selected)
        {
            var part = values.ToList();
            var first = part.FindIndex(a => !a.IsSpace);
            if (first < 0) continue;
            var last = part.FindLastIndex(a => !a.IsSpace);
            var start = part[first].Quad;
            if (text.Length > 0)
            {
                var prior = atoms[^1].Quad;
                var advance = prior.Direction;
                advance.Normalize();
                var delta = start.Center - prior.Center;
                var gap = Vector.Multiply(delta, advance) - (prior.Width + start.Width) / 2;
                var height = Math.Min(prior.Height, start.Height);
                if (gap >= 0 && Math.Abs(Vector.CrossProduct(delta, advance)) < .36 * height &&
                    Vector.Multiply(start.Direction, advance) > .93 * start.Width)
                    text.Append(gap > 2.6 * height ? '\t' : ' ');
                else text.AppendLine();
            }
            rows.Add(row);
            var finish = start;
            for (var i = first; i <= last; i++)
            {
                var a = part[i];
                text.Append(a.Value);
                atoms.Add(a);
                if ((a.Quad.TopLeft - finish.TopRight).Length > Math.Max(2, finish.Height * .87) && i > first)
                {
                    geometry.Add(Joined(start, finish));
                    start = a.Quad;
                }
                finish = a.Quad;
            }
            geometry.Add(Joined(start, finish));
        }
        return atoms.Count == 0 ? null : new(page, text.ToString(), geometry, atoms, rows);
    }

    private static TextQuad Joined(TextQuad first, TextQuad last) =>
        new(first.TopLeft, last.TopRight, first.BottomLeft, last.BottomRight);

    public static IEnumerable<TextLine> MergeRecognized(IEnumerable<TextLine> original, IEnumerable<TextLine> recognized)
    {
        var known = original.ToList();
        foreach (var line in known) yield return line;
        foreach (var line in recognized)
        {
            var candidates = known.Where(l => l.Bounds.IntersectsWith(line.Bounds)).ToList();
            if (candidates.Count == 0)
            {
                known.Add(line);
                yield return line;
                continue;
            }
            // Compare only neighbours at the same location. Repeated captions
            // in separate screenshots must both remain selectable.
            var retained = new List<TextAtom>();
            foreach (var a in line.Atoms)
            {
                if (candidates.Any(l => l.Atoms.Any(other => !other.IsSpace && OverlapsText(a, other))))
                {
                    if (retained.Any(x => !x.IsSpace)) yield return new TextLine(retained.ToArray());
                    retained.Clear();
                    continue;
                }
                retained.Add(a);
            }
            if (retained.Any(a => !a.IsSpace)) yield return new TextLine(retained);
            known.Add(line);
        }
    }

    internal static bool OverlapsText(TextAtom a, TextAtom b)
    {
        var r = a.Quad.Bounds;
        var s = b.Quad.Bounds;
        var overlap = Rect.Intersect(r, s);
        if (overlap.IsEmpty) return false;
        if (a.Quad.Contains(b.Quad.Center) || b.Quad.Contains(a.Quad.Center)) return true;
        return overlap.Width * overlap.Height > .45 * Math.Min(r.Width * r.Height, s.Width * s.Height);
    }
}
