using System.Windows;

namespace InkboardPdfStudio.Services.Text;

/// <summary>A highlighter path, copied into displayed crop-box coordinates on the UI thread.</summary>
internal sealed record HighlighterPath(Point[] Points, double Width, double Height);

public sealed partial class PageTextIndex
{
    // An ink stroke has no selection semantics. Accept one continuous run of
    // aligned glyphs under a single sweep. Never infer a word from a bounding
    // box around a circle, two columns, or the space between neighboring lines.
    internal PageTextRange? HighlightedText(int page, HighlighterPath stroke, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Sweep.Create(stroke, token) is not { } sweep) return null;
        var matches = new List<(int Row, int First, int Last)>();
        double covered = 0, min = double.MaxValue, max = double.MinValue;
        var glyphs = 0;
        for (var row = 0; row < Lines.Count; row++)
        {
            if ((row & 31) == 0) token.ThrowIfCancellationRequested();
            var line = Lines[row];
            if (line.Excluded || !line.Bounds.IntersectsWith(sweep.Bounds)) continue;
            int first = -1, last = -1;
            bool gap = false;
            for (var i = 0; i < line.Atoms.Count; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var atom = line.Atoms[i];
                if (atom.IsSpace) continue;
                var q = atom.Quad;
                if (!sweep.Touches(q, out var distance))
                {
                    if (first >= 0) gap = true;
                    continue;
                }
                if (gap || !Space.Bounds.Contains(q.Center) || atom.IsUncertain && !atom.Corrected ||
                    atom.Value.Contains('\uFFFD') || !sweep.Aligned(q)) return null;
                if (first < 0) first = i;
                last = i;
                min = Math.Min(min, distance - q.Width * .5);
                max = Math.Max(max, distance + q.Width * .5);
                covered += q.Width;
                glyphs++;
            }
            if (first >= 0) matches.Add((row, first, last));
        }
        if (glyphs < 2 || covered < .31 * sweep.Length || max - min < .48 * sweep.Length) return null;
        // A sloping label can consist of multiple PDF text runs whose top
        // edges sort in the opposite order. Use the text direction, not the
        // direction in which the pen was drawn, to stitch adjacent runs.
        var start = Lines[matches[0].Row].Atoms[matches[0].First].Quad;
        var axis = start.Direction / start.Width;
        var ordered = matches.OrderBy(m =>
            Vector.Multiply(Lines[m.Row].Atoms[m.First].Quad.Center - start.Center, axis)).ToArray();
        TextQuad? previous = null;
        foreach (var fragment in ordered)
        {
            for (int i = fragment.First; i <= fragment.Last; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var atom = Lines[fragment.Row].Atoms[i];
                if (atom.IsSpace) continue;
                var q = atom.Quad;
                if (previous is { } prior)
                {
                    var along = prior.Direction / prior.Width;
                    var delta = q.Center - prior.Center;
                    var advance = Vector.Multiply(delta, along);
                    var em = Math.Min(q.Height, prior.Height);
                    if (advance <= 0 || Vector.Multiply(q.Direction, along) < .94 * q.Width ||
                        Math.Abs(Vector.CrossProduct(along, delta)) > .39 * em ||
                        advance - (q.Width + prior.Width) * .5 > 1.45 * em) return null;
                }
                previous = q;
            }
        }
        return MakeRange(page, ordered.Select(m =>
            (m.Row, Lines[m.Row].Atoms.Skip(m.First).Take(m.Last - m.First + 1))));
    }

    private sealed class Sweep
    {
        private readonly Point _start;
        private readonly Vector _axis;
        private readonly double _radius;
        private readonly double[] _along;
        private readonly double[] _across;
        private int _count;
        internal Rect Bounds { get; private set; }
        internal double Length { get; }

        private Sweep(HighlighterPath stroke, Vector axis, double length)
        {
            _start = stroke.Points[0];
            _axis = axis;
            Length = length;
            var x = axis.Y * stroke.Width;
            var y = axis.X * stroke.Height;
            _radius = Math.Sqrt(x * x + y * y) * .5;
            _along = new double[stroke.Points.Length];
            _across = new double[stroke.Points.Length];
        }

        internal static Sweep? Create(HighlighterPath stroke, CancellationToken token)
        {
            var points = stroke.Points;
            if (points.Length < 2 || !(stroke.Width > 0 && stroke.Height > 0) ||
                !double.IsFinite(stroke.Width + stroke.Height)) return null;
            var vector = points[^1] - points[0];
            var length = vector.Length;
            if (!double.IsFinite(length) || length < 2) return null;
            var sweep = new Sweep(stroke, vector / length, length);
            if (length < sweep._radius * 1.5) return null;

            var bounds = new Rect(points[0], points[^1]);
            double reverse = 0, furthest = 0, previous = 0;
            for (var i = 0; i < points.Length; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var delta = points[i] - sweep._start;
                var along = Vector.Multiply(delta, sweep._axis);
                var across = Vector.CrossProduct(sweep._axis, delta);
                if (!double.IsFinite(along + across) ||
                    Math.Abs(across) > Math.Min(.22 * length, 1.2 * sweep._radius + .042 * length)) return null;
                reverse += Math.Max(0, previous - along);
                if (reverse > .15 * length || furthest - along > .10 * length) return null;
                previous = along;
                bounds.Union(points[i]);
                if (i != 0 && along <= furthest) continue;
                sweep._along[sweep._count] = along;
                sweep._across[sweep._count++] = across;
                furthest = along;
            }
            if (sweep._count < 2) return null;
            bounds.Inflate(sweep._radius + 1, sweep._radius + 1);
            sweep.Bounds = bounds;
            return sweep;
        }

        internal bool Aligned(TextQuad q) =>
            q.Width > 0 && q.Height >= _radius && Math.Abs(Vector.Multiply(q.Direction, _axis)) >= .94 * q.Width;

        internal bool Touches(TextQuad q, out double along)
        {
            var delta = q.Center - _start;
            along = Vector.Multiply(delta, _axis);
            var cap = Math.Min(q.Width * .15, _radius * .32);
            if (!(along >= -cap && along <= Length + cap)) return false;
            // Interpolate along the actual stroke, including a slight bow.
            var hit = Array.BinarySearch(_along, 0, _count, along);
            var j = Math.Clamp(hit < 0 ? ~hit : hit, 1, _count - 1);
            var t = Math.Clamp((along - _along[j - 1]) / (_along[j] - _along[j - 1]), 0, 1);
            var offset = _across[j - 1] * (1 - t) + _across[j] * t;
            var distance = Math.Abs(Vector.CrossProduct(_axis, delta) - offset);
            return distance <= Math.Min(q.Height * .54, _radius + q.Height * .13);
        }
    }
}
