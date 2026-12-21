using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// Recover a sheet's paper and individual ink components in source pixels.
/// A replacement may change the marked pixels only, even across image seams.
/// </summary>
internal static partial class ScanInkSeparation
{
    internal sealed record Result(ScanRestoration Map, Color Foreground, Rect Ink,
        IReadOnlyList<SpanStyle> Colors, ScanFontMatch.Choice Face, bool Underline)
    {
        internal Rect? AlignedInk { get; init; }
        internal double UprightScore { get; init; }
        internal double Tracking { get; init; }
        internal IReadOnlyList<Rect> GuardedInk { get; init; } = [];
        internal int UnderlineTop { get; init; } = -1;
        internal int UnderlineBottom { get; init; } = -1;
        internal bool IsUnderline(int y) => Underline && y >= UnderlineTop && y < UnderlineBottom;
    }
    internal sealed record SpanStyle(int Start, int Length, Color Color, ScanFontMatch.Choice Face);
    private sealed class Component(int minX, int minY, int maxX, int maxY, int count, Color ink)
    {
        internal readonly int Left = minX, Top = minY, Right = maxX, Bottom = maxY, Count = count;
        internal readonly Color Ink = ink;
        internal bool NarrowStem { get; init; }
    }
    private static InvalidDataException Reject(string reason) => new(reason + "。已保留原图。");
    // A clipped sample is inconclusive. Permit the caller to gather more
    // context once, without retrying a real overlap, colour or safety failure.
    private static readonly object AtWindowEdge = new();
    internal static bool NeedsContext(InvalidDataException error) => error.Data.Contains(AtWindowEdge);
    private static InvalidDataException Boundary(string reason)
    {
        var error = Reject(reason);
        error.Data[AtWindowEdge] = true;
        return error;
    }
    private static int Difference(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R),
        Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
    private static byte Clamp(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    internal static Result Analyze(Color[] data, int w, int h, Rect area, TextLine line,
        bool jpeg, CancellationToken token, bool verifyMargin = false)
    {
        if (verifyMargin) return AnalyzeInk(data, w, h, area, line, jpeg, token, new List<int>());
        try { return AnalyzeInk(data, w, h, area, line, jpeg, token); }
        catch (InvalidDataException ex) when (jpeg && ex.Data.Contains(MultipleInks))
        {
            var separation = SeparateShadow(data, w, h, area, line, token);
            if (separation == null) throw;
            return separation;
        }
    }

    private static Result AnalyzeInk(Color[] data, int w, int h, Rect area, TextLine line,
        bool jpeg, CancellationToken token, List<int>? guarded = null)
    {
        ScanRestoration map;
        bool[] ruled = [];
        try
        {
            map = Paper(data, w, h, area);
            // In an especially tight cell the rules themselves can be the
            // most frequent colour. Check for lighter stock between them.
            if (map.TL.G < 220 && RuledPaper(data, w, h, area, out ruled) is { } cell) map = cell;
            else if (MismatchedMargins(map, data) && ProfiledPaper(data, w, h, area, jpeg, token) is { } gradient)
                map = gradient;
        }
        catch (InvalidDataException ex) when (NeedsContext(ex))
        {
            if (RuledPaper(data, w, h, area, out ruled) is { } table) map = table;
            else if (ProfiledPaper(data, w, h, area, jpeg, token) is { } gradient) map = gradient;
            else if (ShadedPaper(data, w, h, area, jpeg, token) is { } field) map = field;
            else throw;
        }
        if (ruled.Length == 0 && map.Lighting == null && Uneven(map, data))
            map = ShadedPaper(data, w, h, area, jpeg, token, map) ?? map;
        var src = line.Bounds;
        var sx = w / area.Width;
        var sy = h / area.Height;
        var expected = new Rect((src.Left - area.X) * sx, (src.Top - area.Y) * sy, src.Width * sx, src.Height * sy);
        var size = Math.Min(h, expected.Height);
        var plain = map.IsSolid;
        var bg = map.TL;
        var mask = map.Mask;
        var contrast = new byte[data.Length];
        // 0 paper, 1 unvisited, 2 accepted, 3 protected, 4 a long straight rule.
        int paperCount = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            var d = Difference(data[i], plain ? bg : map.At(i % w, i / w));
            contrast[i] = (byte)d;
            if (ruled.Length > 0 && ruled[i / w]) mask[i] = 4;
            else if (d >= (jpeg ? 42 : 32)) mask[i] = 1;
            else if (d <= (jpeg ? 17 : 11)) paperCount++;
        }
        if (ruled.Length == 0 && paperCount < data.Length * .43) throw Reject("文字附近缺少可复原的底色");
        foreach (var atom in new[] { line.Atoms[0], line.Atoms[^1] })
        {
            if (atom.IsSpace) continue;
            // A border passing through the centre of the first or last
            // glyph is not a margin. In particular, do not peel a broken
            // half-letter off a bus line or a diagram's dashed outline.
            var x = (atom.Quad.Center.X - area.X) * sx;
            var dx = Math.Min(atom.Quad.Bounds.Width * sx * .16, size * .08);
            for (int col = Math.Max(0, (int)Math.Floor(x - dx)); col < Math.Min(w, x + dx); col++)
            {
                int dark = 0;
                for (int row = 0; row < h; row++) if (mask[row * w + col] == 1) dark++;
                if (dark >= h * .965 && h >= size * 1.04)
                    throw Reject("边框穿过字形，无法单独移除文字");
            }
        }
        ProtectRules(mask, contrast, w, h, expected, size);
        var (components, fringes, total, leftJunction, rightJunction, leftEdge, rightEdge) =
            Collect(data, map, contrast, expected, size, jpeg, token, guarded,
                line.Text.Length >= 3 && line.Text.IndexOfAny(['I','l']) >= 0);
        // A detector may place a pair of labels in the box of a single
        // character. Never remove its unrecognized neighbour. Restrict to
        // simple Latin letters and digits. Other scripts can have several
        // completely disconnected components belonging to the same glyph.
        bool isolated = false;
        if (components.Count > 1 && line.Text.Length == 1 && char.IsAsciiLetterOrDigit(line.Text[0]))
        {
            var parts = components.Where(c => c.Count > size * size * .028 && c.Bottom - c.Top >= size * .31)
                .OrderBy(c => c.Left).ToArray();
            if (parts.Length >= 2 && parts.Zip(parts.Skip(1)).All(p => p.First.Right < p.Second.Left))
            {
                if (parts.Length != 2) throw Reject("识别框中有多个符号，请先校对完整内容");
                double Score(Component c)
                {
                    ScanFontMatch.Match(line.Text, mask, contrast, w, c.Left, c.Top,
                        c.Right + 1 - c.Left, c.Bottom + 1 - c.Top, token, out var score);
                    return score;
                }
                var a = Score(parts[0]);
                var b = Score(parts[1]);
                if (Math.Min(a, b) > .155 || Math.Abs(a - b) < .045)
                    throw Reject("识别框中有多个符号，请先校对完整内容");
                var match = a < b ? parts[0] : parts[1];
                int split = (parts[0].Right + parts[1].Left) / 2;
                bool Other(int x) => a < b ? x > split : x <= split;
                for (int k = 0; k < mask.Length; k++)
                    if (mask[k] == 2 && Other(k % w)) mask[k] = 3;
                components.RemoveAll(c => Other((c.Left + c.Right) / 2));
                if (!components.Contains(match) || components.Any(c => c.Left <= split && c.Right > split))
                    throw Reject("相邻符号间距过小，请先校对完整内容");
                total = components.Sum(c => c.Count);
                isolated = true;
            }
        }
        var x0 = components.Min(c => c.Left);
        var x1 = components.Max(c => c.Right) + 1;
        var y0 = components.Min(c => c.Top);
        var y1 = components.Max(c => c.Bottom) + 1;
        var margin = Math.Min(size * .54, expected.Width * .29);
        var gapForJunction = Math.Min(size * .54, expected.Width * .35);
        bool gap = x0 > expected.Left + (leftJunction ? gapForJunction : margin) ||
            x1 < expected.Right - (rightJunction ? gapForJunction : margin);
        // Do not trade the first or last letter for a nearby arrowhead.
        // Only accept a wider margin if the remaining ink also matches a
        // locally rendered copy of the entire recognized word.
        if (gap && (leftEdge || rightEdge) && x1 - x0 >= .66 * expected.Width &&
            x0 <= expected.Left + (leftEdge ? size * .9 : margin) &&
            x1 >= expected.Right - (rightEdge ? size * .9 : margin) && line.Text.Length >= 5)
        {
            ScanFontMatch.Match(line.Text, mask, contrast, w, x0, y0, x1 - x0, y1 - y0, token, out var score);
            if (score < .14) gap = false;
        }
        IReadOnlyList<Rect>? labelGuards = null;
        if (!isolated && (x1 - x0 < .49 * expected.Width || gap))
            labelGuards = PaddedLabel(line,area,expected,w,h,x0,y0,x1,y1,mask,contrast,jpeg,token);
        if (!isolated && labelGuards == null && (x1 - x0 < .49 * expected.Width || gap) || y1 - y0 < .26 * size ||
            y1 - y0 > size * 1.15 || Math.Abs((y1 + y0) * .5 - expected.Y - expected.Height * .5) > size * .27)
            throw Boundary("字形与识别位置不一致");
        var extent = new Rect(area.X + x0 / sx, area.Y + y0 / sy, (x1 - x0) / sx, (y1 - y0) / sy);
        // Exclude colour noise from the estimate on tiny JPEG components.
        var clusters = new List<(Color C, int Count)>();
        foreach (var part in components.OrderByDescending(p => p.Count))
        {
            var n = clusters.FindIndex(k => Difference(k.C, part.Ink) < (jpeg ? 56 : 28));
            if (n >= 0) clusters[n] = (clusters[n].C, clusters[n].Count + part.Count);
            else if (clusters.Count < 16) clusters.Add((part.Ink, part.Count));
            else throw Reject("文字区域包含过多颜色");
        }
        clusters.Sort((a, b) => b.Count.CompareTo(a.Count));
        var foreground = clusters[0].C;
        if (Difference(foreground, map.At((x1 + x0) / 2, (y1 + y0) / 2)) < 80)
            throw Reject("文字与底色的对比度不足");
        var paints = Enumerable.Repeat(foreground, line.Atoms.Count).ToArray();
        // Even the primary ink of a tiny label may have fewer than nine
        // pixels. A separately coloured bullet still needs a base colour.
        var minimum = Math.Max(9, Math.Min(total * .02, size * size * .1));
        var palette = clusters.Where((k, index) => index == 0 || k.Count >= minimum).ToArray();
        if (palette.Length > 6) throw Reject("文字区域包含过多颜色");
        // A coloured list marker can be much smaller than a single letter.
        var marker = line.Atoms[0].Value is "·" or "•" or "●" or "◦" or "▪" or "○"
            ? components.MinBy(p => p.Left) : null;
        if (marker is not null && (marker.Bottom - marker.Top > size * .48 ||
            marker.Right - marker.Left > size * .48 || marker.Count < size * size * .006 ||
            Difference(marker.Ink, foreground) < 44)) marker = null;
        if (palette.Length > 1 || marker != null)
        {
            for (int i = 0; i < line.Atoms.Count; i++)
            {
                var atom = line.Atoms[i];
                if (!atom.IsSpace)
                {
                    var l = (atom.Quad.Bounds.Left - area.Left) * sx;
                    var r = (atom.Quad.Bounds.Right - area.Left) * sx;
                    var chosen = foreground;
                    var best = 0d;
                    foreach (var part in components)
                    {
                        var overlap = Math.Min(r, part.Right + 1) - Math.Max(l, part.Left);
                        if (overlap <= 0) continue;
                        var score = overlap * part.Count / (part.Right + 1 - part.Left);
                        if (score <= best) continue;
                        best = score;
                        chosen = palette.MinBy(k => Difference(k.C, part.Ink)).C;
                    }
                    paints[i] = i == 0 && marker != null ? marker.Ink : chosen;
                }
            }
            // Keep a word run together across its internal spaces. This is
            // also necessary to match a monospaced phrase next to body type.
            for (int i = 1; i + 1 < paints.Length; i++)
                if (line.Atoms[i].IsSpace && paints[i - 1] == paints[i + 1]) paints[i] = paints[i - 1];
        }

        var rules = new List<int>();
        int ruleStart = 0, ruleEnd = 0;
        for (int y = 0; y < h; y++)
        {
            // Find a continuous line reaching either margin directly under
            // the baseline. A partial table rule may end inside the window.
            if (jpeg && y >= y1 && y <= y1 + size * .15)
            {
                int start = y * w;
                int left = 0, right = w;
                while (left < w && mask[start + left] == 4) left++;
                while (right > 0 && mask[start + right - 1] == 4) right--;
                int length = Math.Max(left, w - right);
                if (length > ruleEnd - ruleStart && length >= Math.Max(size * 1.68, w * .4))
                    (ruleStart, ruleEnd) = left >= w - right ? (0, left) : (right, w);
            }
            int n = 0;
            for (int i = y * w; i < (y + 1) * w; i++)
                if (mask[i] == 4) { mask[i] = 3; n++; }
            if (n > w * .75 && y >= y1 - size * .12 && y <= y1 + size * .15) rules.Add(y);
        }
        var text = line.Text;
        var face = ScanFontMatch.Match(text, mask, contrast, w, x0, y0, x1 - x0, y1 - y0, token, out var uprightScore);
        if (components.Any(p => p.NarrowStem))
        {
            var stems = ScanFontMatch.PredictedStems(face, text, x0, y0, x1 - x0, y1 - y0);
            foreach (var part in components.Where(p => p.NarrowStem))
            {
                var center = (part.Left + part.Right + 1) * .5;
                int i = stems.FindIndex(r => Math.Abs(r.Left + r.Width / 2 - center) <= Math.Max(1.4, size * .06) &&
                    Math.Abs(r.Width - (part.Right + 1 - part.Left)) < Math.Max(1.8, size * .05) &&
                    Math.Abs(r.Top - part.Top) <= size * .08 && Math.Abs(r.Bottom - part.Bottom - 1) <= size * .08);
                if (i < 0 || !(uprightScore <= .105) || line.Confidence < .9 || Difference(part.Ink,foreground) > 25)
                    throw Reject("无法分辨文字笔画和竖线");
                stems.RemoveAt(i);
            }
        }
        var guards = labelGuards ?? (guarded == null ? [] : VerifyDetachedLabel(guarded, area, w, h,
            expected, line, x0, y0, x1, y1, uprightScore, jpeg));
        var runs = new List<SpanStyle>();
        int offset = 0, longest = 0;
        for (int i = 0; i < paints.Length;)
        {
            var start = i;
            int at = offset;
            while (i < paints.Length && paints[i] == paints[start]) offset += line.Atoms[i++].Value.Length;
            int length = offset - at;
            var color = paints[start];
            var choice = face;
            var value = text.AsSpan(at, length);
            if (paints.Length >= 10 && length >= 5 && length < text.Length && value.Trim().Length >= 5)
            {
                // Only trust a local face when the whole group carries one
                // distinct ink and occupies a substantial section of the line.
                var l = (line.Atoms[start].Quad.Bounds.Left - area.Left) * sx;
                var r = (line.Atoms[i - 1].Quad.Bounds.Right - area.Left) * sx;
                var parts = components.Where(p => (p.Left + p.Right) * .5 >= l && (p.Left + p.Right) * .5 <= r &&
                    Difference(p.Ink, color) < (jpeg ? 60 : 32)).ToArray();
                if (parts.Length >= 3 && parts.Length >= value.Trim().Length * .40)
                {
                    int u = parts.Min(p => p.Left), v = parts.Min(p => p.Top);
                    int dx = parts.Max(p => p.Right) - u + 1, dy = parts.Max(p => p.Bottom) - v + 1;
                    if (dx > (r - l) * .72 && dy > (y1 - y0) * .62)
                        choice = ScanFontMatch.Match(value.Trim().ToString(), mask, contrast, w, u, v, dx, dy, token);
                }
            }
            if (color == foreground)
            {
                if (length > longest) { face = choice; longest = length; }
            }
            else runs.Add(new(at, length, color, choice));
        }
        double tracking = 0;
        if (runs.Count == 0 && line.Confidence >= .9 && !isolated)
        {
            var type = ScanFontMatch.Refine(face,text,mask,contrast,w,x0,y0,x1-x0,y1-y0,token);
            face = type.Face;
            tracking = type.Tracking;
        }
        int upper = -1, lower = -1;
        var underline = runs.Count == 0 && x1 - x0 > size * 3 &&
            TryUnderline(data, mask, contrast, w, h, x0, x1, y0, y1, size, foreground, out upper, out lower);
        if (underline) extent.Height = (Math.Max(lower, y1) - y0) / sy;

        // JPEG ringing can extend across a whole DCT block, even with pure
        // white pixels between the stroke and its halo. Grow only toward paper
        // closer to our ink than to neighbouring rulings or artwork.
        var radius = jpeg ? Math.Clamp((int)Math.Ceiling(size * .15), 9, 16) : 1;
        // Subpixel rendering can leave a faint vertical echo one or two
        // pixels away from a stem. Clear it only when a strong stroke follows
        // the echo for its entire extent and the echo ends within the glyph.
        foreach (var (left, right, top, bottom) in fringes)
        {
            if (top < y0 - 1 || bottom > y1 || left < x0 - 3 || right > x1 + 2) continue;
            if (bottom - top + 1 < size * .22 &&
                !HasColourBridge(data, map, contrast, left, right, top, bottom)) continue;
            bool supported = true;
            for (int y = top; y <= bottom && supported; y++)
            {
                int rowOffset = y * w;
                bool found = false;
                for (int x = Math.Max(0, left - 3); x <= Math.Min(w - 1, right + 3); x++)
                    if (mask[rowOffset + x] == 2 && contrast[rowOffset + x] >= 100) { found = true; break; }
                if (!found) supported = false;
            }
            if (!supported) continue;
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    if (mask[y * w + x] == 3 && contrast[y * w + x] < 68) mask[y * w + x] = 0;
        }
        var inkDistance = Distance(mask, w, 2, token);
        var protectedDistance = Distance(mask, w, 3, token);
        for (int i = 0; i < mask.Length; i++)
            mask[i] = (byte)(mask[i] == 2 ? 1 : mask[i] == 0 && inkDistance[i] <= radius &&
                inkDistance[i] < protectedDistance[i] && protectedDistance[i] > (jpeg ? 3 : 1) ? 2 : 0);
        if (!underline && rules.Count > 0)
            map = ContinueRule(map, data, foreground, rules, inkDistance, w, h, jpeg);
        if (!underline && ruleEnd > ruleStart && map.RuleColors == null)
            map = ContinueDarkRule(map, data, foreground, inkDistance, ruleStart, ruleEnd, y1);
        return new(map, foreground, extent, runs, face, underline)
        {
            Tracking = tracking, GuardedInk = guards, UprightScore = uprightScore, UnderlineTop = upper, UnderlineBottom = lower
        };
    }

    // Two linear passes compute the eight-connected distance, capped well
    // beyond any halo we use. The first and last column never wrap.
    private static byte[] Distance(byte[] mask, int w, byte seed, CancellationToken token)
    {
        var dist = new byte[mask.Length];
        for (int i = 0; i < dist.Length; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            if (mask[i] == seed) continue;
            int x = i % w, d = 254;
            if (x > 0) d = Math.Min(d, dist[i - 1]);
            if (i >= w)
            {
                d = Math.Min(d, dist[i - w]);
                if (x > 0) d = Math.Min(d, dist[i - w - 1]);
                if (x < w - 1) d = Math.Min(d, dist[i - w + 1]);
            }
            dist[i] = (byte)(d + 1);
        }
        for (int i = dist.Length - 1; i >= 0; i--)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            if (dist[i] == 0) continue;
            int x = i % w, d = dist[i] - 1;
            if (x < w - 1) d = Math.Min(d, dist[i + 1]);
            if (i < dist.Length - w)
            {
                d = Math.Min(d, dist[i + w]);
                if (x > 0) d = Math.Min(d, dist[i + w - 1]);
                if (x < w - 1) d = Math.Min(d, dist[i + w + 1]);
            }
            dist[i] = (byte)(d + 1);
        }
        return dist;
    }
}
