using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // A nearly uniform half of a two-tone banner can dominate a plane fit.
    // Look for a second shade present on both sides of a substantial strip.
    private static bool MismatchedMargins(ScanRestoration paper, Color[] pixels)
    {
        if (Math.Min(paper.Width, paper.Height) < 12) return false;
        bool Check(bool columns)
        {
            int w = paper.Width, h = paper.Height;
            int length = columns ? w : h, across = columns ? h : w;
            int bad = 0, span = 0;
            for (int i = 0; i < length; i++)
            {
                var a = columns ? i + w : i * w + 1;
                var b = a + (across - 3) * (columns ? w : 1);
                if (Difference(pixels[a], paper.At(a % w, a / w)) > 26 &&
                    Difference(pixels[b], paper.At(b % w, b / w)) > 26)
                {
                    bad++;
                    if (++span > length * .16) return true;
                }
                else span = 0;
            }
            return bad > length * .36;
        }
        return Check(true) || Check(false);
    }

    // A coloured banner may have several gradient stops or two adjacent paper colours.
    // Predict each strip from independent opposite margins, then check the prediction
    // against the interior. Neither margin alone can justify painting over a photograph.
    private static ScanRestoration? ProfiledPaper(Color[] pixels, int w, int h, Rect area, bool jpeg, CancellationToken token)
    {
        if (Math.Min(w, h) < 12) return null;
        var bestSupport = 0d;
        ScanRestoration? best = null;
        Fit(true);
        Fit(false);
        return best;

        void Fit(bool columns)
        {
            int length = columns ? w : h, depth = columns ? h : w;
            if (length > 16384 || depth < 15) return;
            int radius = Math.Clamp((depth - 1) / 16, 1, 9);
            int samples = 2 * radius + 1;
            int Index(int at, int across) => columns ? across * w + at : at * w + across;
            var red = new byte[samples];
            var green = new byte[samples];
            var blue = new byte[samples];
            Color Margin(int at, int offset)
            {
                for (int k = 0; k < samples; k++)
                {
                    var c = pixels[Index(at, offset + k)];
                    red[k] = c.R; green[k] = c.G; blue[k] = c.B;
                }
                Array.Sort(red); Array.Sort(green); Array.Sort(blue);
                return Color.FromRgb(red[radius], green[radius], blue[radius]);
            }
            var start = new Color[length];
            var end = new Color[length];
            var extension = (double)radius / (depth - samples);
            Color Extend(Color a, Color b) => Color.FromRgb(Clamp(a.R + (a.R - b.R) * extension),
                Clamp(a.G + (a.G - b.G) * extension), Clamp(a.B + (a.B - b.B) * extension));
            for (int i = 0; i < length; i++)
            {
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var a = Margin(i, 0);
                var b = Margin(i, depth - samples);
                start[i] = Extend(a, b);
                end[i] = Extend(b, a);
            }

            // Reject oscillating profiles (hatching, halftones, dense rulings).
            // A genuine step must have matching evidence on both sides of the ink.
            int step = Math.Clamp(520 / length, jpeg ? 11 : 6, 32);
            int lastStep = -1, jumps = 0, range = 0;
            long variation = 0;
            for (int i = 1; i < length; i++)
            {
                var a = Difference(start[i], start[i - 1]);
                var b = Difference(end[i], end[i - 1]);
                var jump = Math.Max(a, b);
                variation += Math.Max(0, jump - (jpeg ? 5 : 1));
                range = Math.Max(range, Math.Max(Difference(start[0], start[i]), Difference(end[0], end[i])));
                if (jump <= step) continue;
                if (Math.Min(a, b) * 2 < jump || ++jumps > 2 ||
                    i < length * .085 || i > length * .915 || lastStep >= 0 && i - lastStep < length * .10) return;
                lastStep = i;
            }
            if (variation > 720 || range < 16) return;
            var candidate = new ScanRestoration(area, w, h, new byte[pixels.Length],
                start[0], columns ? start[^1] : end[0], columns ? end[0] : start[^1], end[^1])
            {
                Background = new(columns, start, end)
            };

            // Test withheld pixels, including both sides of the baseline. A tiny sliver of
            // genuine background at the edges is insufficient to reconstruct the centre.
            var limit = jpeg ? 14 : 7;
            int good = 0, interior = 0;
            int group = Math.Max(6, length / 16);
            for (int from = 0; from < length; from += group)
            {
                token.ThrowIfCancellationRequested();
                var to = Math.Min(length, from + group);
                int supported = 0, a = 0, b = 0;
                for (int i = from; i < to; i++)
                for (int j = samples; j < depth - samples; j++)
                {
                    var c = columns ? candidate.At(i, j) : candidate.At(j, i);
                    if (Difference(c, pixels[Index(i, j)]) > limit) continue;
                    supported++;
                    if (j < depth / 2) a++; else b++;
                }
                int count = (to - from) * (depth - 2 * samples);
                if (to - from >= group / 2 && (supported < .18 * count || Math.Min(a, b) < .035 * count)) return;
                good += supported;
                interior += count;
            }
            var score = (double)good / interior;
            if (score < .52 || score <= bestSupport) return;
            bestSupport = score;
            best = candidate;
        }
    }
}
