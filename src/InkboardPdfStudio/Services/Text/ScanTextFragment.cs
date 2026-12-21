using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal readonly record struct ScanRowLimit(bool Above, double Cut, Rect Neighbour);

/// <summary>A contiguous selection in one recognized row. Boundaries are measured
/// on the source raster, not estimated by dividing a line into equal-width characters.</summary>
internal sealed record ScanTextFragment(TextLine Source, int First, int End)
{
    internal TextLine Selected { get; } = new(Source.Atoms.Skip(First).Take(End - First).ToArray());
    internal Rect[] ProtectedInk { get; init; } = [];
    internal bool SharesRowBoundary { get; init; }

    internal static ScanTextFragment? Create(TextLine source, IReadOnlyList<TextAtom> selected)
    {
        if (selected.Count == 0 || selected[0].Origin is not (TextOrigin.Recognized or TextOrigin.EmbeddedOcr) ||
            source.Atoms.Any(a => a.Origin != selected[0].Origin))
            return null;
        var first = source.Atoms.ToList().IndexOf(selected[0]);
        var end = first + selected.Count;
        if (first < 0 || end > source.Atoms.Count ||
            !selected.SequenceEqual(source.Atoms.Skip(first).Take(selected.Count))) return null;
        return new(source, first, end);
    }

    internal TextLine[] Remaining()
    {
        var parts = new List<TextLine>();
        void Add(IEnumerable<TextAtom> atoms)
        {
            var values = atoms.ToList();
            var start = values.FindIndex(a => !a.IsSpace);
            var end = values.FindLastIndex(a => !a.IsSpace);
            if (start >= 0) parts.Add(new(values.GetRange(start, end - start + 1).ToArray()));
        }
        Add(Source.Atoms.Take(First));
        Add(Source.Atoms.Skip(End));
        return parts.ToArray();
    }

    // Only a space-delimited word may use independent local inspection. If a
    // different part of the same row touches a diagram, its pixels should not
    // prevent moving this word. An ambiguous boundary inside a word stays locked.
    internal bool HasWordGaps => Selected.Atoms.Count(a => !a.IsSpace) >= 3 &&
        (First == 0 || Source.Atoms[First - 1].IsSpace) &&
        (End == Source.Atoms.Count || Source.Atoms[End].IsSpace);

    internal (ScanInkSeparation.Result Result, ScanTextFragment Fragment) VerifyWord(
        ScanInkSeparation.Result result, Color[] pixels, bool jpeg, CancellationToken token)
    {
        if (!HasWordGaps || result.UprightScore > .14 || result.Underline || result.Map.HasShadow)
            throw Unclear();
        var map = result.Map;
        var low = Math.Max(0, (int)Math.Floor((Selected.Bounds.Top - map.Area.Top) * map.Height / map.Area.Height));
        var high = Math.Min(map.Height, (int)Math.Ceiling((Selected.Bounds.Bottom - map.Area.Top) * map.Height / map.Area.Height));
        int Margin(bool left)
        {
            var guard = Math.Max(2, (int)Math.Ceiling((high - low) * .045));
            var limit = Math.Min(map.Width / 4, Math.Max(guard, (int)Math.Ceiling((high - low) * .40)));
            int streak = 0;
            for (int j = 0; j < limit; j++)
            {
                if ((j & 31) == 0) token.ThrowIfCancellationRequested();
                int x = left ? j : map.Width - 1 - j;
                bool clear = true;
                for (int y = low; y < high; y++)
                {
                    int k = y * map.Width + x;
                    if (map.Mask[k] == 1) throw Unclear();
                    var c = pixels[k];
                    var paper = map.At(x, y);
                    var distance = Math.Max(Math.Abs(c.R - paper.R),
                        Math.Max(Math.Abs(c.G - paper.G), Math.Abs(c.B - paper.B)));
                    if (distance > (jpeg ? 30 : 16)) clear = false;
                }
                streak = clear ? streak + 1 : 0;
                if (streak >= guard) return left ? x + 1 - guard / 2 : x + guard / 2;
            }
            throw Unclear();
        }
        var start = First > 0 ? Margin(true) : 0;
        var end = End < Source.Atoms.Count ? Margin(false) : map.Width;
        var protectedInk = Remaining().Select(l => l.Bounds).ToArray();
        if (protectedInk.Any(b => b.IntersectsWith(result.Ink))) throw Unclear();

        // An antialias halo can be wider than the measured gap on a JPEG.
        // Never restore pixels on the far side of the confirmed whitespace.
        var mask = (byte[])map.Mask.Clone();
        for (int y = 0; y < map.Height; y++)
        {
            var row = mask.AsSpan(y * map.Width, map.Width);
            if (row[..start].Contains((byte)1) || row[end..].Contains((byte)1)) throw Unclear();
            row[..start].Clear();
            row[end..].Clear();
        }
        return (result with { Map = map with { Mask = mask } }, this with { ProtectedInk = protectedInk });
    }

    internal (ScanInkSeparation.Result Result, ScanTextFragment Fragment) VerifyRows(ScanInkSeparation.Result result, Color[] pixels,
        IReadOnlyList<ScanRowLimit> limits, bool jpeg, CancellationToken token)
    {
        if (!(result.UprightScore <= .12) || result.Map.HasShadow || result.Underline) throw Unclear();
        var map = result.Map;
        var sx = map.Width / map.Area.Width;
        var sy = map.Height / map.Area.Height;
        // Use the same peak tolerance as the word-gap test on compressed
        // stock, but require a thicker corridor, a low average error and
        // near-uniform samples throughout its width.
        var clearance = jpeg ? Math.Max(5, (int)Math.Ceiling(result.Ink.Height * sy * .12))
            : Math.Max(2, (int)Math.Ceiling(result.Ink.Height * sy * .05));
        var left = Math.Max(0, (int)Math.Floor((result.Ink.Left - map.Area.Left) * sx) - 1);
        var right = Math.Min(map.Width, (int)Math.Ceiling((result.Ink.Right - map.Area.Left) * sx) + 1);
        var guards = ProtectedInk.ToList();
        var verified = (byte[])map.Mask.Clone();
        foreach (var limit in limits)
        {
            token.ThrowIfCancellationRequested();
            // The OCR midpoint is only a starting estimate. Look for a
            // continuous band of untouched paper on the facing side of the
            // ink, within a small fraction of the two rows' heights.
            var mid = (int)Math.Round((limit.Cut-map.Area.Top)*sy);
            var radius = (int)Math.Ceiling(Math.Min(limit.Neighbour.Height*.12, result.Ink.Height*.18)*sy);
            var inkTop = (int)Math.Floor((result.Ink.Top-map.Area.Top)*sy);
            var inkBottom = (int)Math.Ceiling((result.Ink.Bottom-map.Area.Top)*sy);
            var start = Math.Max(0,Math.Max(mid-radius,limit.Above ? 0 : inkBottom));
            var stop = Math.Min(map.Height,Math.Min(mid+radius,limit.Above ? inkTop : map.Height));
            if (stop-start < clearance || right <= left) throw Unclear();
            int streak = 0, edge = -1;
            for (int y=start; y<stop; y++)
            {
                bool clean = true;
                int sum = 0, noisy = 0;
                for (int x=left; x<right; x++)
                {
                    var i = y*map.Width+x;
                    var c = pixels[i];
                    var p = map.At(x,y);
                    // The JPEG cleanup fringe (2) can extend 16 samples,
                    // even across blank stock. Test the original colour and
                    // reject every foreground pixel (1) at the boundary.
                    var difference = Math.Max(Math.Abs(c.R-p.R),Math.Max(Math.Abs(c.G-p.G),Math.Abs(c.B-p.B)));
                    if (map.Mask[i] == 1 || difference > (jpeg ? 30 : 12))
                    { clean = false; break; }
                    sum += difference;
                    if (difference > 22) noisy++;
                }
                if (jpeg && (sum > 11*(right-left) || noisy*20 > right-left)) clean = false;
                streak = clean ? streak + 1 : 0;
                if (streak >= clearance)
                {
                    var center = y+1-clearance/2;
                    if (edge < 0 || Math.Abs(center-mid) < Math.Abs(edge-mid)) edge = center;
                }
            }
            if (edge < 0) throw Unclear();
            // Never crop actual glyphs. Clip only the background blend
            // outside the verified band so JPEG halos cannot cross it.
            var exterior = limit.Above ? verified.AsSpan(0,edge*map.Width) : verified.AsSpan(edge*map.Width);
            if (exterior.Contains((byte)1)) throw Unclear();
            exterior.Clear();
            // Keep the neighbouring line protected even if the replacement
            // grows or the draft is moved before the next OCR pass.
            var b = limit.Neighbour;
            var bound = map.Area.Top + edge/sy;
            var top = limit.Above ? b.Top : Math.Max(b.Top, bound);
            var bottom = limit.Above ? Math.Min(b.Bottom, bound) : b.Bottom;
            if (bottom <= top) throw Unclear();
            guards.Add(new Rect(b.Left,top,b.Width,bottom-top));
        }
        return (result with { Map = map with { Mask = verified } }, this with { ProtectedInk = guards.ToArray(), SharesRowBoundary = true });
    }

    // The full row and the selected word have both passed the orientation
    // check. Verify the boundary in script coordinates, before mapping the
    // mask back to the original sample grid. A projected OCR gap alone never
    // grants permission to remove pixels.
    internal (ScanInkSeparation.Result Result, ScanTextFragment Fragment) IsolateRotated(
        ScanInkSeparation.Result full, TextAxes axes, Color[] pixels, bool jpeg, CancellationToken token)
    {
        if (!HasWordGaps || !(full.UprightScore <= .14) || full.Underline || full.Map.HasShadow)
            throw Unclear();
        var local = new ScanTextFragment(Source.Map(axes.Align), First, End);
        var (selected, fragment) = local.Isolate(full, token, rotatedWord: true);
        var map = full.Map;
        var sx = map.Width / map.Area.Width;
        var sy = map.Height / map.Area.Height;
        var neighbours = fragment.ProtectedInk;
        if (neighbours.Length != fragment.Remaining().Length) throw Unclear();
        var guards = new List<Rect>();
        foreach (var other in neighbours)
        {
            var from = Math.Min(other.Right, selected.Ink.Right);
            var to = Math.Max(other.Left, selected.Ink.Left);
            int begin = Math.Max(0, (int)Math.Round((from-map.Area.Left) * sx));
            int end = Math.Min(map.Width, (int)Math.Round((to-map.Area.Left) * sx));
            var top = Math.Max(0, (int)Math.Floor((full.Ink.Top-map.Area.Top) * sy));
            var bottom = Math.Min(map.Height, (int)Math.Ceiling((full.Ink.Bottom-map.Area.Top) * sy));
            var minimum = Math.Max(2, (int)Math.Ceiling((bottom-top)*.065));
            int streak = 0;
            for (var x = begin; x < end && streak < minimum; x++)
            {
                token.ThrowIfCancellationRequested();
                bool clear = true;
                for (var y = top; y < bottom; y++)
                {
                    var i = y * map.Width + x;
                    var paper = map.At(x,y);
                    var c = pixels[i];
                    if (map.Mask[i] == 1 || Math.Max(Math.Abs(c.R-paper.R), Math.Max(
                        Math.Abs(c.G-paper.G), Math.Abs(c.B-paper.B))) > (jpeg ? 30 : 16))
                    { clear = false; break; }
                }
                streak = clear ? streak + 1 : 0;
            }
            if (streak < minimum) throw Unclear();

            // Use thin bands on a diagonal. A single axis-aligned envelope
            // can cover much of the whitespace in a long tilted label.
            var count = axes.C == 0 || axes.S == 0 ? 1 :
                Math.Clamp((int)Math.Ceiling(other.Height * sy / 2), 1, 256);
            var height = other.Height / count;
            for (int i=0; i<count; i++)
                guards.Add(axes.Project(new Rect(other.X, other.Y + i*height, other.Width, height)));
        }
        return (selected, this with { ProtectedInk = guards.ToArray() });
    }

    private static InvalidDataException Unclear() =>
        new("选中字词和邻字的笔画分界不清。请扩大选区，或点“编辑文字”编辑整行。已保留原图。");

    internal (ScanInkSeparation.Result Result, ScanTextFragment Fragment) Isolate(
        ScanInkSeparation.Result full, CancellationToken token, IReadOnlyList<ScanLineChange>? jpegTiles = null,
        bool rotatedWord = false)
    {
        var map = full.Map;
        var width = map.Width;
        var sx = width / map.Area.Width;
        var sy = map.Height / map.Area.Height;
        var occupied = new bool[width];
        for (int i = 0; i < map.Mask.Length; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            // A verified text underline links every word, even across a wide
            // space. Only its own band can be ignored when finding letter gaps.
            if (map.Mask[i] == 1 && !full.IsUnderline(i / width)) occupied[i % width] = true;
        }

        // The OCR alignment is a hint only. Require a genuine paper column between
        // the adjacent glyphs. A connected cursive pair or an uncertain gap is unsafe.
        int[] Cut(int left, int right)
        {
            while (left >= 0 && Source.Atoms[left].IsSpace) left--;
            while (right < Source.Atoms.Count && Source.Atoms[right].IsSpace) right++;
            if (left < 0) return new int[map.Height];
            if (right >= Source.Atoms.Count) return Enumerable.Repeat(width, map.Height).ToArray();
            var a = Source.Atoms[left].Quad.Bounds;
            var b = Source.Atoms[right].Quad.Bounds;
            var low = (a.Left + a.Width * .58 - map.Area.Left) * sx;
            var high = (b.Left + b.Width * .42 - map.Area.Left) * sx;
            var middle = ((a.Right + b.Left) * .5 - map.Area.Left) * sx;
            var tolerance = Math.Max(1.5, Math.Min(a.Width, b.Width) * sx * .34 + Math.Max(0, b.Left - a.Right) * sx * .5);
            var minGap = right - left > 1 ? Math.Max(2, Source.Bounds.Height * sy * .06) : 1;
            var best = double.PositiveInfinity;
            var second = double.PositiveInfinity;
            var position = -1;
            for (int x = 0; x < width;)
            {
                if (occupied[x]) { x++; continue; }
                var start = x;
                while (x < width && !occupied[x]) x++;
                if (start == 0 || x == width || x - start < minGap) continue;
                var center = (start + x) / 2d;
                if (center < low || center > high || Math.Abs(center - middle) > tolerance) continue;
                var score = Math.Abs(center - middle) - Math.Min(tolerance, x - start) * .38;
                if (score >= best) { second = Math.Min(second, score); continue; }
                second = best;
                best = score;
                position = (int)Math.Round(center);
            }
            if (position < 0)
            {
                // Staggered strokes often overlap in their horizontal projection. A very
                // narrow, connected path through paper can still separate those glyphs.
                var radius = Math.Min(20, Math.Min(a.Width, b.Width) * sx * .19);
                return TraceGap(full, middle, radius, token);
            }
            if (second - best < Math.Max(.8, tolerance * .13)) throw Unclear();
            return Enumerable.Repeat(position, map.Height).ToArray();
        }

        var left = Cut(First - 1, First);
        var right = Cut(End - 1, End);
        var mask = (byte[])map.Mask.Clone();
        var bounds = new[] { Rect.Empty, Rect.Empty, Rect.Empty };
        for (int y = 0; y < map.Height; y++)
        {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
            if (right[y] <= left[y]) throw Unclear();
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if (mask[i] == 0) continue;
                int part = x < left[y] ? 0 : x >= right[y] ? 2 : 1;
                if (mask[i] == 1 && !full.IsUnderline(y)) bounds[part].Union(new Rect(x, y, 1, 1));
                if (part != 1) mask[i] = 0;
            }
        }
        if (bounds[1].IsEmpty || left[0] > 0 && bounds[0].IsEmpty || right[0] < width && bounds[2].IsEmpty)
            throw Unclear();

        Rect PageBounds(Rect pixels) => new(map.Area.Left + pixels.Left / sx, map.Area.Top + pixels.Top / sy,
            pixels.Width / sx, pixels.Height / sy);
        if (full.Underline)
        {
            var span = bounds[1];
            // Preserve underlined spaces on either side. The PDF writer draws a
            // new underline under the converted word, including when it moves.
            // Include the side bearings of the selected word. Stopping at
            // the outermost painted pixel leaves short dark stubs where the
            // word used to be. Cut inside the verified whitespace only.
            int start = First == 0 ? 0 : Math.Min((int)span.Left,
                (int)Math.Floor((Selected.Bounds.Left - map.Area.Left) * sx));
            int end = End == Source.Atoms.Count ? width : Math.Max((int)span.Right,
                (int)Math.Ceiling((Selected.Bounds.Right - map.Area.Left) * sx));
            // JPEGs commonly share one chroma sample between two columns.
            // Snap a verified cut away from the word by at most one pixel,
            // only within the measured inter-word gap. Keep other ink intact.
            if (jpegTiles != null && full.UnderlineTop >= 0 && full.UnderlineBottom > full.UnderlineTop)
            {
                int Snap(int value, int step)
                {
                    var tile = jpegTiles.FirstOrDefault(t => value > t.OffsetX && value < t.OffsetX + t.Pixels.Width &&
                        t.OffsetY <= full.UnderlineTop && full.UnderlineTop < t.OffsetY + t.Pixels.Height);
                    return tile != null && ((tile.Pixels.X + value - tile.OffsetX) & 1) != 0 ? value + step : value;
                }
                start = Math.Clamp(Snap(start, -1), 0, width);
                end = Math.Clamp(Snap(end, 1), start, width);
                for (int y = full.UnderlineTop; y < full.UnderlineBottom; y++)
                {
                    start = Math.Max(start, left[y]);
                    end = Math.Min(end, right[y]);
                }
                if (end <= start) throw Unclear();
                map = map with { UnderlineSegment = new Int32Rect(start, full.UnderlineTop, end - start,
                    full.UnderlineBottom - full.UnderlineTop) };
            }
            // The soft fringe of the preserved underline can extend above
            // the band, especially on JPEG. Keep pixels in the gap when
            // they are closer to that underline than to any selected glyph.
            int edge = jpegTiles != null ? 2 : 1;
            for (int y = 0; y < map.Height; y++)
            {
                int distance = full.UnderlineTop - y;
                int from = distance <= edge ? start : Math.Min(start, (int)span.Left - distance);
                int to = distance <= edge ? end : Math.Max(end, (int)span.Right + distance);
                for (int x = left[y]; x < from; x++) mask[y * width + x] = 0;
                for (int x = to; x < right[y]; x++) mask[y * width + x] = 0;
            }
            span.Height = Math.Max(span.Height, full.UnderlineBottom - span.Top);
            bounds[1] = span;
        }
        var ink = PageBounds(bounds[1]);
        var selection = Selected.Bounds;
        // The OCR rectangle is subpixel, but the two borders of a measured
        // word include whole source pixels. Account for their rounding only
        // after establishing true gaps on either side.
        var padding = Math.Max(1.5 / sx, selection.Height * .20 + (HasWordGaps ? 1 / sx : 0));
        if (ink.Right < selection.Left + selection.Width * .50 || ink.Left > selection.Right - selection.Width * .50)
            throw Unclear();

        var offset = Source.Atoms.Take(First).Sum(a => a.Value.Length);
        var limit = offset + Selected.Text.Length;
        if (ink.Left < selection.Left - padding || ink.Right > selection.Right + padding)
        {
            // Some OCR engines divide a title into equal-width cells. A wide M
            // after a narrow space can begin well left of that cell. Require a
            // separate match of both ink edges in the fitted typeface, plus
            // the actual paper corridor checked by IsolateRotated.
            if (!rotatedWord || full.UprightScore > .115 || full.Colors.Count != 0 ||
                Rect.Intersect(ink,selection).Width < Math.Max(ink.Width,selection.Width)*.84 ||
                !ScanFontMatch.ConfirmsWord(full.Face, full.Tracking, Source.Text, offset, limit, full.Ink,
                    ink, Math.Max(1.5/sx, full.Ink.Height*.075))) throw Unclear();
        }
        var spans = full.Colors.Where(s => s.Start < limit && s.Start + s.Length > offset)
            .Select(s => s with
            {
                Start = Math.Max(s.Start, offset) - offset,
                Length = Math.Min(s.Start + s.Length, limit) - Math.Max(s.Start, offset)
            }).ToArray();
        var single = spans.Length == 1 && spans[0].Length == Selected.Text.Length ? spans[0] : null;
        var result = full with
        {
            Map = map with { Mask = mask },
            Ink = ink,
            Foreground = single?.Color ?? full.Foreground,
            Face = single?.Face ?? full.Face,
            Colors = single is null ? spans : []
        };
        var protectedInk = new[] { bounds[0], bounds[2] }.Where(b => !b.IsEmpty).Select(PageBounds).ToArray();
        return (result, this with { ProtectedInk = protectedInk });
    }

    private static int[] TraceGap(ScanInkSeparation.Result full, double middle, double radius, CancellationToken token)
    {
        var map = full.Map;
        var first = Math.Max(1, (int)Math.Ceiling(middle - radius));
        var last = Math.Min(map.Width - 2, (int)Math.Floor(middle + radius));
        var count = last - first + 1;
        if (count < 3) throw Unclear();
        var path = new sbyte[map.Height * count];
        var previous = new double[count];
        var next = new double[count];
        bool Clear(int column, int row) => full.IsUnderline(row) || map.Mask[row * map.Width + first + column] != 1;
        for (int y = 0; y < map.Height; y++)
        {
            if ((y & 63) == 0) token.ThrowIfCancellationRequested();
            Array.Fill(next, double.PositiveInfinity);
            for (int i = 0; i < count; i++)
            {
                if (!Clear(i, y)) continue;
                var distance = Math.Abs(first + i + .5 - middle);
                var cost = distance / radius;
                if (!Clear(i - 1, y) || !Clear(i + 1, y)) cost += .35;
                for (int j = Math.Max(0, i - 1); j <= Math.Min(i + 1, count - 1); j++)
                {
                    // A diagonal jump must have an orthogonal paper bridge. Otherwise it
                    // could split two diagonally connected pixels of one thin stroke.
                    if (i != j && y > 0 && !Clear(j, y) && !Clear(i, y - 1)) continue;
                    var candidate = previous[j] + cost + (i == j ? 0 : .6);
                    if (candidate >= next[i]) continue;
                    next[i] = candidate;
                    path[y * count + i] = (sbyte)(j - i);
                }
            }
            (previous, next) = (next, previous);
        }
        var best = previous.Min();
        if (!double.IsFinite(best) || best > map.Height * .74) throw Unclear();
        var column = Array.IndexOf(previous, best);
        var result = new int[map.Height];
        for (int row = map.Height - 1; row >= 0; row--)
        {
            result[row] = first + column;
            column += path[row * count + column];
        }
        return result;
    }
}
