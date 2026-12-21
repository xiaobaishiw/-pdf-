namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    private readonly record struct Stem(int Top, int Bottom, double Slope);

    // All readers below examine the same normalized 48-row strip. Use a
    // local background so shaded paper and reversed text behave alike.
    private static float StrokeContrast(float[] input, int stride, int x, int y)
    {
        int row = y * stride + x;
        return Math.Abs(.114f * (input[row] - input[x]) +
            .587f * (input[row + 48 * stride] - input[x + 48 * stride]) +
            .299f * (input[row + 96 * stride] - input[x + 96 * stride]));
    }

    private static bool VerticalStroke(float[] input, int stride, int center, double threshold,
        out int top, out int bottom, out float range)
    {
        float Ink(int y) => StrokeContrast(input, stride, center, y);
        top = 1;
        bottom = 46;
        range = 0;
        for (int y = 1; y < 47; y++) range = Math.Max(range, Ink(y));
        if (range < .3 || Ink(47) > .18) return false;
        double limit = range * threshold;
        while (top < 47 && Ink(top) < limit) top++;
        while (bottom > 0 && Ink(bottom) < limit) bottom--;
        for (int y = top; y <= bottom; y++)
            if (Ink(y) < limit) return false;
        return bottom >= top;
    }

    // A weak "1" can be the beginning of an English word. Never guess by
    // spelling. Require two trusted digits on the same row as visual controls
    // and a different, flat upper stroke on the candidate. Confidence stays
    // low after correction, so proofing and edit protection still apply.
    internal static int CheckLeadingStem(List<Peak> peaks, double[] cuts, float[] contrast, float[] input, int stride)
    {
        var candidate = -1;
        for (int i = 0; i < peaks.Count - 3; i++)
        {
            if (peaks[i].Text != "1" || peaks[i].Score is < .45f or >= .82f ||
                i != 0 && peaks[i - 1].Text != " ") continue;
            var end = i + 1;
            while (end < peaks.Count && peaks[end].Text is { Length: 1 } s &&
                   char.IsAsciiLetterLower(s[0]) && peaks[end].Score > .9) end++;
            if (end - i < 4 || end < peaks.Count && peaks[end].Text != " ") continue;
            if (candidate != -1) return -1;
            candidate = i;
        }
        if (candidate < 0) return -1;
        var letter = Measure(candidate);
        if (letter == null || Math.Abs(letter.Value.Slope) > .16) return -1;

        bool Digit(int i) => i >= 0 && i < peaks.Count && peaks[i].Text is { Length: 1 } s && char.IsAsciiDigit(s[0]);
        int controls = 0;
        for (int i = 0; i < peaks.Count; i++)
        {
            if (peaks[i].Text != "1" || peaks[i].Score < .96 || (!Digit(i - 1) && !Digit(i + 1))) continue;
            if (Measure(i) is not { } number || number.Slope is < .35 or > 1.4 ||
                number.Top - letter.Value.Top is < 1 or > 5 || Math.Abs(number.Bottom - letter.Value.Bottom) > 2)
                return -1;
            controls++;
        }
        return controls >= 2 ? candidate : -1;

        Stem? Measure(int index)
        {
            int left = (int)cuts[index], right = (int)cuts[index + 1];
            if (left < 0 || right > contrast.Length || right - left < 12) return null;
            float maximum = 0;
            for (int x = left; x < right; x++) maximum = Math.Max(maximum, contrast[x]);
            if (maximum < 100) return null;
            int first = right, last = left;
            for (int x = left; x < right; x++)
            {
                if (contrast[x] < .72 * maximum) continue;
                first = Math.Min(x, first);
                last = x;
            }
            if (last - first is < 1 or > 7) return null;

            var axis = (first + last) / 2d;
            int center = (int)(axis + .5);
            if (!VerticalStroke(input, stride, center, .4, out int top, out int bottom, out float range))
                return null;
            int height = bottom - top + 1;
            if (height is < 20 or > 43) return null;

            // Fit the leading branch just to the left of the vertical stem.
            int n = 0;
            double sx = 0, sy = 0, xx = 0, xy = 0;
            for (int x = Math.Max(left, (int)(axis - height * .29 + .5)); x <= (int)(axis - height * .13 + .5); x++)
            {
                double mass = 0, sum = 0;
                for (int y = Math.Max(1, top - 3); y < top + (int)(height * .36); y++)
                {
                    var w = Math.Max(0, StrokeContrast(input, stride, x, y) / range - .08);
                    mass += w;
                    sum += w * y;
                }
                if (mass < 1) continue;
                double ordinate = sum / mass;
                sx += x;
                sy += ordinate;
                xx += x * x;
                xy += x * ordinate;
                n++;
            }
            return n < 4 ? null : new Stem(top, bottom, (sx * sy - xy * n) / (n * xx - sx * sx));
        }
    }
}
