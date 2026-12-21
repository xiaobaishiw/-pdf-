using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // The bottom of a dark letter can darken the upper antialiased
    // edge of a rule in the same ink. Recover the local colour profile
    // from both sides, keeping endpoints and unrelated marks intact.
    private static ScanRestoration ContinueDarkRule(ScanRestoration map, Color[] data, Color ink,
        byte[] distance, int left, int right, int bottom)
    {
        int w = map.Width, h = map.Height;
        int length = right - left;
        if (length < 40 || ink.G > 158 || Math.Abs(ink.R - ink.G) > 52 || Math.Abs(ink.B - ink.G) > 52) return map;
        var colors = new Color[h];
        var hist = new int[768];
        bool changed = false;
        for (int y = bottom; y < Math.Min(h, bottom + 6); y++)
        {
            var offset = y * w;
            Array.Clear(hist);
            for (int x = left; x < right; x++)
            {
                var c = data[offset + x];
                hist[c.R]++; hist[256 + c.G]++; hist[512 + c.B]++;
            }
            byte Median(int start)
            {
                var count = 0;
                for (int k = 0; k < 256; k++) if ((count += hist[start + k]) > length / 2) return (byte)k;
                return 255;
            }
            var rule = Color.FromRgb(Median(0), Median(256), Median(512));
            if (rule.G > 226 || Difference(rule, map.At((left + right) / 2, y)) < 24) continue;
            int support = 0;
            for (int x = left; x < right; x++) if (Difference(data[offset + x], rule) < 20) support++;
            if (support < length * .64) continue;
            colors[y] = rule;
            for (int x = left + 3; x < right - 3; x++)
            {
                int i = offset + x;
                var c = data[i];
                if (distance[i] > 6 || map.Mask[i] != 0 || c.G > rule.G - 14 ||
                    Math.Abs(c.R - c.G - (ink.R - ink.G)) > 30 ||
                    Math.Abs(c.B - c.G - (ink.B - ink.G)) > 30) continue;
                bool Continuous(int step)
                {
                    int n = 0;
                    for (int j = 1; j <= 24 && x + j * step >= left && x + j * step < right; j++)
                        if (Difference(data[i + j * step], rule) < 22 && ++n >= 3) return true;
                    return false;
                }
                if (!Continuous(-1) || !Continuous(1)) continue;
                map.Mask[i] = 4;
                changed = true;
            }
        }
        return changed ? map with { RuleColors = colors } : map;
    }

    // Descenders can touch a table rule in the raster. Reconstruct a neutral
    // straight line only where both sides agree and the intrusive pigment
    // belongs to this letter. A wide separator or arrow elsewhere stays intact.
    private static ScanRestoration ContinueRule(ScanRestoration map, Color[] data, Color ink, List<int> rows,
        byte[] distance, int w, int h, bool jpeg)
    {
        static int Chroma(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
        if (Chroma(ink) < 82) return map;
        var colors = new Color[h];
        var hist = new int[256];
        bool repaired = false;
        // An antialiased edge may be broken into short runs by JPEG
        // quantization. Include the immediate neighbours of proven rule
        // rows, subject to the same two-sided colour and support checks.
        foreach (var y in rows.SelectMany(r => new[] { r - 1, r, r + 1 }).Where(y => y >= 0 && y < h).Distinct())
        {
            int offset = y * w;
            Array.Clear(hist);
            for (int i = offset; i < offset + w; i++) hist[data[i].G]++;
            int total = 0, median = 0;
            while (median < 255 && (total += hist[median]) <= w / 2) median++;
            var rule = Color.FromRgb((byte)median, (byte)median, (byte)median);
            int support = 0;
            for (int i = offset; i < offset + w; i++)
                if (Difference(data[i], rule) <= 18) support++;
            if (support < w * .66 || median > 215 || Difference(rule, map.At(w / 2, y)) < 20) continue;
            colors[y] = rule;
            int nearby = Math.Min(24, w / 5);
            if (nearby < 5) continue;
            // A single JPEG sample can be a few levels off the rest
            // of the line. Require support on both sides of the crossing.
            bool SameRule(int x)
            {
                int delta = Difference(data[offset + x], rule);
                if (delta <= 20) return true;
                if (!jpeg || delta > 36) return false;
                int matches = 0;
                for (int k = Math.Max(0, x - 2); k <= Math.Min(w - 1, x + 2); k++)
                    if (Difference(data[offset + k], rule) <= 20 && ++matches >= 3) return true;
                return false;
            }
            for (int x = nearby; x < w - nearby; x++)
            {
                int i = offset + x;
                if (distance[i] > (jpeg ? 6 : 2) || Chroma(data[i]) < 12 ||
                    !SameRule(x - nearby) || !SameRule(x + nearby)) continue;
                var c = data[i];
                // Compare chroma rather than brightness: the pigment is
                // composited on a dark rule instead of the surrounding paper.
                double a = ink.R - ink.G, b = ink.B - ink.G;
                double u = c.R - c.G, v = c.B - c.G;
                var mix = (a * u + b * v) / (a * a + b * b);
                if (mix < .04 || mix > 1.30 || Math.Abs(u - a * mix) > 36 || Math.Abs(v - b * mix) > 36) continue;
                map.Mask[i] = 4;
                repaired = true;
            }
            if (!jpeg) continue;
            // Chroma subsampling mixes the corner of a stroke with the
            // two adjacent rule pixels. Limit that correction to the proven
            // intersection. Do not propagate beyond a single sample pair.
            for (int x = 2; x < w - 2; x++)
            {
                int i = offset + x;
                if (map.Mask[i] != 4) continue;
                for (int j = i - 2; j <= i + 2; j++)
                    if (map.Mask[j] == 0 && Difference(data[j], rule) < 76) map.Mask[j] = 8;
            }
            for (int i = offset; i < offset + w; i++) if (map.Mask[i] == 8) map.Mask[i] = 4;
        }
        return repaired ? map with { RuleColors = colors } : map;
    }

    private static bool TryUnderline(Color[] data, byte[] mask, byte[] contrast, int w, int h,
        int x0, int x1, int y0, int y1, double em, Color ink, out int top, out int bottom)
    {
        // Treat a ruling as typography only when both endpoints coincide
        // with the word, it is attached to its baseline, and the solid ink
        // matches. A page separator running beyond the text stays on paper.
        bottom = 0;
        top = -1;
        var spans = new List<(int Start, int End)>();
        for (int y = Math.Max(y0 + 1, (int)(y1 - em * .12)); y < Math.Min(h - 1, y1 + em * .15); y++)
        {
            int left = (x0 + x1) / 2, right = left;
            if (mask[y * w + left] != 3) continue;
            while (left > 0 && mask[y * w + left - 1] == 3) left--;
            while (right < w && mask[y * w + right] == 3) right++;
            if (left == 0 || right == w || Math.Abs(left - x0) > em * .14 || Math.Abs(right - x1) > em * .14) continue;
            if (top < 0) top = y;
            else if (bottom != y) return false;
            bottom = y + 1;
            spans.Add((y * w + left, y * w + right));
        }
        if (top < 0 || top > y1 + em * .055 || bottom - top < Math.Max(1, em * .018) || bottom - top > em * .13 ||
            top < y0 + (y1 - y0) * .76 || bottom >= h - 1) return false;
        int matching = 0, total = 0;
        foreach (var (start, end) in spans)
            for (int i = start; i < end; i++)
            {
                if (contrast[i] < 75) continue;
                total++;
                if (Difference(data[i], ink) < 52) matching++;
            }
        if (matching < total * .70 || total < (x1 - x0) * .7 * (bottom - top)) return false;
        foreach (var (start, end) in spans) mask.AsSpan(start, end - start).Fill(2);
        return true;
    }

    // Locate full straight runs before following connected strokes. Otherwise
    // a table rule sharing even one antialiased pixel with a descender would
    // swallow an entire line. Protect the run itself, not its bounding box.
    private static void ProtectRules(byte[] mask, byte[] contrast, int w, int h, Rect text, double em)
    {
        void Protect(int start, int step, int extent, double minimum)
        {
            int i = 0;
            while (i < extent)
            {
                while (i < extent && mask[start + i * step] == 0) i++;
                int begin = i;
                while (i < extent && mask[start + i * step] != 0) i++;
                bool fromSide = step == 1 && (begin == 0 || i == extent) &&
                    i - begin >= Math.Max(em * 1.68, text.Width * .4);
                if (i - begin < minimum && !fromSide) continue;
                for (int k = begin; k < i; k++) mask[start + k * step] = 4;
                if (!fromSide || i - begin < 40) continue;
                // Protect a partial table rule and its antialiased edge.
                // A very faint row can break into multiple short pieces.
                // Only bridge the gaps parallel to a proven continuous rule.
                foreach (int shift in new[] { -w, w })
                {
                    var adj = start + shift;
                    if (adj < 0 || adj >= mask.Length) continue;
                    int count = 0;
                    for (int k = begin; k < i; k++) if (contrast[adj + k] >= 32) count++;
                    if (count < (i - begin) * .84) continue;
                    for (int k = begin; k < i; k++)
                        if (contrast[adj + k] >= 32) mask[adj + k] = 4;
                }
            }
        }
        // A central stroke might belong to the type itself or to a mark on
        // top of it. Only separate rulings along the outside of a text line.
        for (int y = 0; y < h; y++)
            if (y < text.Top + em * .18 || y > text.Bottom - em * .26)
                Protect(y * w, 1, w, Math.Max(em * 1.65, text.Width * .58));
        for (int x = 0; x < w; x++)
            if (x < text.Left + em * .20 || x > text.Right - em * .20)
                Protect(x, w, h, Math.Max(h * .90, em * 1.01));
    }
}
