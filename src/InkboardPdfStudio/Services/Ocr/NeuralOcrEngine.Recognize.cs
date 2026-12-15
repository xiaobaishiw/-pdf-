using InkboardPdfStudio.Services.Text;
using Microsoft.ML.OnnxRuntime;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    private readonly record struct Peak(string Text, double Center, float Score);

    private TextLine? Recognize(PixelSource source, TextQuad quad, RunOptions run)
    {
        const int height = 48;
        var actual = Math.Clamp((int)Math.Ceiling(quad.Width / Math.Max(.1, quad.Height) * height), 8, 3200);
        var width = Math.Max(320, (actual + 7) & ~7);
        var input = new float[height * width * 3];
        var contrast = new float[actual];
        var dx = quad.Direction / actual;
        var dy = (quad.BottomLeft - quad.TopLeft) / height;
        // Column projections refine CTC time steps without assuming equally spaced letters.
        var first = new float[actual];
        for (var y = 0; y < height; y++)
        {
            var p = quad.TopLeft + dy * (y + .5) + dx * .5;
            for (var x = 0; x < actual; x++, p += dx)
            {
                source.Sample(p.X, p.Y, out var b, out var g, out var r);
                var i = y * width + x;
                input[i] = b / 127.5f - 1;
                input[i + height * width] = g / 127.5f - 1;
                input[i + 2 * height * width] = r / 127.5f - 1;
                var gray = .299f * r + .587f * g + .114f * b;
                if (y == 0) first[x] = gray;
                else contrast[x] += Math.Abs(first[x] - gray);
            }
        }

        using var result = Infer(_recognition, run, input, height, width);
        var probabilities = result[0].GetTensorDataAsSpan<float>();
        var steps = probabilities.Length / _keys.Length;
        var peaks = new List<Peak>();
        var previous = 0;
        for (var t = 0; t < steps; t++)
        {
            var row = probabilities.Slice(t * _keys.Length, _keys.Length);
            var winner = 0;
            for (var j = 1; j < row.Length; j++) if (row[j] > row[winner]) winner = j;
            var center = (t + .5) * width / steps;
            if (center > actual + 5) break;
            if (winner != 0)
            {
                var peak = new Peak(_keys[winner], Math.Min(center, actual - .5), row[winner]);
                if (winner != previous) peaks.Add(peak);
                else if (peak.Score > peaks[^1].Score) peaks[^1] = peak;
            }
            previous = winner;
        }

        while (peaks.Count > 0 && string.IsNullOrWhiteSpace(peaks[^1].Text)) peaks.RemoveAt(peaks.Count - 1);
        while (peaks.Count > 0 && string.IsNullOrWhiteSpace(peaks[0].Text)) peaks.RemoveAt(0);
        if (peaks.Count == 0) return null;
        RecoverMixedSpacing(peaks, contrast);
        var cuts = Align(peaks, contrast);
        var atoms = new List<TextAtom>(peaks.Count);
        for (var i = 0; i < peaks.Count; i++)
        {
            var glyph = peaks[i];
            atoms.Add(new(glyph.Text, quad.Slice(cuts[i] / actual, cuts[i + 1] / actual), TextOrigin.Recognized, glyph.Score));
        }
        // A CJK full stop may only occupy the left third of the last em.
        // Preserve the full advance for selection, especially at the end of a scan line.
        if (atoms.Count > 1 && "。！？、，；：".Contains(atoms[^1].Value, StringComparison.Ordinal) &&
            IsHan(atoms[^2].Value))
        {
            var advances = atoms.Where(a => IsHan(a.Value)).Select(a => a.Quad.Width).Order().ToArray();
            var last = atoms[^1];
            var desired = Math.Min(advances[advances.Length / 2], quad.Height * 1.10);
            if (last.Quad.Width < desired * .82 && last.Quad.Width > .001)
            {
                var expanded = last.Quad.Slice(0, desired / last.Quad.Width);
                if (new System.Windows.Rect(0, 0, source.Width, source.Height).Contains(expanded.Bounds))
                    atoms[^1] = last with { Quad = expanded };
            }
        }
        return new TextLine(atoms);
    }

    private static bool IsHan(string s) => s.Length == 1 && s[0] is >= '\u3400' and <= '\u9fff';

    private static void RecoverMixedSpacing(List<Peak> peaks, float[] contrast)
    {
        // Only accept a measured blank band between scripts. Do not add spaces just because the script changes.
        var threshold = Math.Max(10, contrast.Max() * .045);
        for (var i = peaks.Count - 1; i > 0; i--)
        {
            var left = peaks[i - 1];
            var right = peaks[i];
            static bool Latin(string s) => s.Length == 1 && char.IsAsciiLetterOrDigit(s[0]);
            if (!(IsHan(left.Text) && Latin(right.Text) || Latin(left.Text) && IsHan(right.Text))) continue;
            var first = Math.Max(0, (int)Math.Ceiling(left.Center));
            var last = Math.Min(contrast.Length - 1, (int)Math.Floor(right.Center));
            var best = 0;
            var center = 0d;
            var blank = 0;
            for (var x = first; x <= last; x++)
            {
                blank = contrast[x] < threshold ? blank + 1 : 0;
                if (blank <= best) continue;
                best = blank;
                center = x - (blank - 1) / 2d;
            }
            if (best >= 11 && center > first + 4 && center < last - 4)
                peaks.Insert(i, new Peak(" ", center, .82f));
        }
    }

    private static double[] Align(List<Peak> peaks, float[] contrast)
    {
        var n = peaks.Count;
        var width = contrast.Length;
        var boundaries = new double[n + 1];
        var max = Math.Max(1, contrast.Max());
        var inkStart = Array.FindIndex(contrast, c => c > max * .08);
        var inkEnd = Array.FindLastIndex(contrast, c => c > max * .08) + 1;
        boundaries[0] = Math.Max(0, Math.Min(peaks[0].Center - 2, inkStart - 1));
        boundaries[n] = Math.Min(width, Math.Max(peaks[^1].Center + 2, inkEnd + 1));
        for (var i = 1; i < n; i++)
        {
            var previous = peaks[i - 1];
            var current = peaks[i];
            // Search between adjacent model peaks, biased toward the expected
            // boundary. A narrow letter or a space need not occupy half a cell.
            var advance = current.Center - previous.Center;
            var ratio = (previous.Text, current.Text) switch
            {
                (" ", _) => .32,
                (_, " ") => .68,
                _ => .5
            };
            var expected = previous.Center + advance * ratio;
            var radius = Math.Max(1, Math.Min(8, advance * .33));
            var best = expected;
            var score = double.MaxValue;
            for (var j = Math.Max(1, (int)Math.Ceiling(expected - radius)); j <= Math.Min(width - 2, expected + radius); j++)
            {
                var local = (contrast[j - 1] + 2 * contrast[j] + contrast[j + 1]) / (4 * max);
                var distance = (expected - j) / radius;
                var cost = local + .22 * distance * distance;
                if (cost >= score) continue;
                best = j;
                score = cost;
            }
            boundaries[i] = Math.Min(width - .1 * (n - i), Math.Max(boundaries[i - 1] + .1, best));
        }
        return boundaries;
    }
}
