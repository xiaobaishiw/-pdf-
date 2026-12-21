using InkboardPdfStudio.Services.Text;
using Microsoft.ML.OnnxRuntime;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    internal readonly record struct Peak(string Text, double Center, float Score);

    private static int RowWidth(TextQuad box) =>
        Math.Clamp((int)Math.Ceiling(box.Width/Math.Max(.1,box.Height)*48),8,3200);

    private TextLine? Recognize(PixelSource source, TextQuad quad, RunOptions run,
        InferenceSession? fast = null, List<TextQuad>? neighbours = null, double horizontalScale = 1)
    {
        const int height = 48;
        var actual = Math.Clamp((int)Math.Round(RowWidth(quad) * horizontalScale), 8, 3200);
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

        var peaks = ReadPeaks(fast ?? _recognition, run, input, width, actual);
        while (peaks.Count > 0 && string.IsNullOrWhiteSpace(peaks[^1].Text)) peaks.RemoveAt(peaks.Count - 1);
        while (peaks.Count > 0 && string.IsNullOrWhiteSpace(peaks[0].Text)) peaks.RemoveAt(0);
        if (peaks.Count == 0) return null;
        RecoverMixedSpacing(peaks, contrast);
        CheckUprightLabels(peaks, contrast, input, width);
        if (neighbours == null) KeepFixedSpaces(peaks, contrast);
        var cuts = Align(peaks, contrast, quad, neighbours);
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
        var candidate = horizontalScale == 1 ? CheckLeadingStem(peaks, cuts, contrast, input, width) : -1;
        if (candidate >= 0)
        {
            // Two different samplings must agree on exactly one change.
            bool Confirms(double scale)
            {
                var alternate = Recognize(source, quad, run, fast, neighbours, scale);
                if (alternate == null || alternate.Atoms.Count != atoms.Count ||
                    alternate.Atoms[candidate].Confidence < .92) return false;
                for (int k = 0; k < atoms.Count; k++)
                    if (alternate.Atoms[k].Value != (k == candidate ? "l" : atoms[k].Value)) return false;
                return true;
            }

            if (Confirms(.66) && Confirms(.76))
                atoms[candidate] = atoms[candidate] with { Value = "l" };
        }
        return new TextLine(atoms);
    }

    // Dispose the model output before considering alternate samplings.
    private List<Peak> ReadPeaks(InferenceSession model, RunOptions run, float[] input, int width, int actual)
    {
        using var result = Infer(model, run, input, 48, width);
        var probabilities = result[0].GetTensorDataAsSpan<float>();
        var steps = probabilities.Length / _keys.Length;
        var peaks = new List<Peak>();
        var previous = 0;
        for (var t = 0; t < steps; t++)
        {
            var center = (t + .5) * width / steps;
            if (center > actual + 5) break;
            var row = probabilities.Slice(t * _keys.Length, _keys.Length);
            var winner = Winner(row);
            if (winner != 0)
            {
                var peak = new Peak(_keys[winner], Math.Min(center, actual - .5), row[winner]);
                if (winner != previous) peaks.Add(peak);
                else if (peak.Score > peaks[^1].Score) peaks[^1] = peak;
            }
            previous = winner;
        }
        return peaks;
    }

    // Deterministic first maximum, as in the scalar CTC decoder. Most
    // columns are blank. Avoid a linear search for their winning index.
    internal static int Winner(ReadOnlySpan<float> row)
    {
        var maximum=row[0];
        if(maximum>.9f)return 0; // softmax output, sum of the probabilities is 1
        var i=1;
        if(System.Numerics.Vector.IsHardwareAccelerated && row.Length>32)
        {
            int lanes=System.Numerics.Vector<float>.Count;
            var values=new System.Numerics.Vector<float>(maximum);
            for(;i<=row.Length-lanes;i+=lanes)
                values=System.Numerics.Vector.Max(values,new System.Numerics.Vector<float>(row.Slice(i,lanes)));
            for(int k=0;k<lanes;k++) maximum=Math.Max(maximum,values[k]);
        }
        for(;i<row.Length;i++) maximum=Math.Max(maximum,row[i]);
        if(maximum==row[0])return 0;
        var winner=row.IndexOf(maximum);
        return winner>=0?winner:0;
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

    private static double[] Align(List<Peak> peaks, float[] contrast, TextQuad row, List<TextQuad>? neighbours)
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
        for (int i = 1; i < n - 1; i++)
        {
            if (peaks[i].Text != " " || peaks[i - 1].Text == " " || peaks[i + 1].Text == " ") continue;
            (boundaries[i], boundaries[i + 1]) = TrimWordSpace(contrast, max, boundaries[i], boundaries[i + 1]);
        }
        RefineLetterCuts(peaks, contrast, max, boundaries, OverlapMask(row, neighbours, width, boundaries));
        return boundaries;
    }

    // Keep the original hit geometry at detector overlaps. Otherwise a
    // sub-pixel move of one boundary can make a partial duplicate survive
    // MergeRecognized and even reverse the order of two neighbouring labels.
    internal static bool[]? OverlapMask(TextQuad row, List<TextQuad>? neighbours, int width, double[] cuts)
    {
        if (neighbours == null) return null;
        var mask = new bool[cuts.Length - 1];
        for (int i = 0; i < mask.Length; i++)
        {
            var glyph = row.Slice(cuts[i] / width, cuts[i + 1] / width);
            foreach (var other in neighbours)
            {
                if (glyph.SharedFraction(other) <= 0) continue;
                mask[i] = true;
                break;
            }
        }
        return mask;
    }

    // A CTC space can absorb the left stroke of a rounded letter. Only
    // shrink that space around a single unbroken strip of paper. This
    // leaves the recognised characters, reading order and row bounds intact.
    internal static (double Start, double End) TrimWordSpace(ReadOnlySpan<float> contrast, double maximum,
        double start, double end)
    {
        double paper = Math.Max(10, maximum * .05);
        int left = (int)Math.Ceiling(start), right = (int)Math.Floor(end);
        int a = left, b = right;
        while (a < b && contrast[a] > paper) a++;
        while (b > a && contrast[b - 1] > paper) b--;
        // The input height is normalized to 48 samples. Leave a margin
        // for antialiasing, and skip narrow, distant or ambiguous gaps.
        if (b - a < 4 || a - left > 12 || right - b > 12) return (start, end);
        for (int x = a; x < b; x++)
            if (contrast[x] > paper) return (start, end);

        if (a - left >= 2 && contrast[left] >= maximum * .14) start = a + 1;
        if (right - b >= 2 && contrast[right - 1] >= maximum * .14) end = b - 1;
        return (start, end);
    }
}
