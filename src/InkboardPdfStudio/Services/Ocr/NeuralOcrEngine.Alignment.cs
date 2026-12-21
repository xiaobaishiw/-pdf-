namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    // Recognition peaks come from a grid with an eight-sample stride. A
    // narrow letter can fall between peaks, leaving two adjacent boundaries
    // on the same side of the stroke. Fit the boundaries together on the
    // original 48-sample strip. Never expand the run or change a token.
    internal static void RefineLetterCuts(List<Peak> peaks, float[] contrast, double maximum, double[] cuts,
        bool[]? pinned = null)
    {
        if (peaks.Count < 4 || maximum < 10 || contrast.Length < 8 || cuts.Length != peaks.Count + 1) return;
        bool Adjustable(int i) => pinned?[i] != true && Advance(peaks[i]) > 0;
        double[]? ink = null;
        for (var first = 0; first < peaks.Count;)
        {
            if (!Adjustable(first) || peaks[first].Text == " ")
            {
                first++;
                continue;
            }
            var stop = first + 1;
            while (stop < peaks.Count && Adjustable(stop) &&
                peaks[stop].Center - peaks[stop - 1].Center is >= 4 and <= 40)
                stop++;
            int end = stop;
            while (end > first && peaks[end - 1].Text == " ") end--;
            if (end - first >= 4 && cuts[first] >= 0 && cuts[end] <= contrast.Length)
            {
                var letters = new Letter[end - first];
                double x = 0;
                for (int j = first; j < end; j++)
                {
                    var w = Advance(peaks[j]);
                    letters[j - first] = new(peaks[j].Center, x + w / 2, w, peaks[j].Text == " ");
                    x += w;
                }
                var unit = EstimateEm(letters);
                if (unit is >= 16 and <= 70)
                {
                    ink ??= AccumulateInk(contrast, maximum);
                    FitBoundaries(letters, contrast, maximum, ink, cuts.AsSpan(first, end - first + 1), unit);
                }
            }
            first = stop;
        }
    }

    private readonly record struct Letter(double Peak, double Center, double Advance, bool Space);

    // Broad Latin advance classes in em, used only as a soft constraint.
    // Ligatures, ideographs, uncertain tokens and other scripts end the fit.
    private static double Advance(Peak peak)
    {
        if (peak.Score < .35 || peak.Text.Length != 1 || peak.Text[0] is < ' ' or > '~') return 0;
        return peak.Text[0] switch
        {
            'i' or 'l' or '.' or ',' or ':' or ';' or '!' or '|' or '\'' => .25,
            ' ' or 'I' or 'f' or 't' or 'j' or 'r' => .30,
            '(' or ')' or '[' or ']' or '{' or '}' or '/' or '-' or '\\' => .34,
            'W' or '@' or '%' => .95,
            'M' or 'm' or '&' or '#' => .84,
            'w' => .74, 'J' => .43, 'L' => .55,
            's' or 'v' or 'x' or 'y' or 'z' or 'c' or 'k' => .50,
            >= 'A' and <= 'Z' => .68,
            _ => .55
        };
    }

    private static double EstimateEm(Letter[] letters)
    {
        // Compare the residuals of two linear fits before adjusting code
        // samples. Regularly spaced peaks favour the original fixed grid.
        (double Pitch, double Error) Fit(bool uniform)
        {
            double sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
            int n = letters.Length;
            for (var i = 0; i < n; i++)
            {
                var x = uniform ? i : letters[i].Center;
                var y = letters[i].Peak;
                sx += x;
                sy += y;
                xx += x * x;
                xy += x * y;
                yy += y * y;
            }
            var covariance = xy - sx * sy / n;
            var pitch = covariance / (xx - sx * sx / n);
            return (pitch, Math.Sqrt(Math.Max(0, (yy - sy * sy / n - pitch * covariance) / n)));
        }

        if (letters.Length >= 6)
        {
            var (pitch, error) = Fit(true);
            if (pitch > 17 && error < Math.Min(3.75, .15 * pitch) && error * 1.2 < Fit(false).Error) return 0;
        }

        // Measure several multi-character spans so one displaced peak does
        // not determine the em size of the whole run.
        var step = Math.Clamp((int)(letters.Length * .45), 2, 7);
        var sizes = new double[letters.Length - step];
        for (int i = 0; i < sizes.Length; i++)
            sizes[i] = (letters[i + step].Peak - letters[i].Peak) / (letters[i + step].Center - letters[i].Center);
        return Median(sizes);
    }

    private static double Median(Span<double> values)
    {
        values.Sort();
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) * .5;
    }

    private static double BoundaryEstimate(Letter[] letters, int k, double unit)
    {
        var before = letters[k - 1];
        var after = letters[k];
        var left = after.Center - after.Advance * .5;
        Span<double> estimates = stackalloc double[6];
        int count = 0;
        for (int i = Math.Max(0, k - 3); i < Math.Min(letters.Length, k + 3); i++)
            estimates[count++] = letters[i].Peak + (left - letters[i].Center) * unit;
        var pair = before.Peak + (after.Peak - before.Peak) * before.Advance / (before.Advance + after.Advance);
        // The embedded CTC decoder tends to emit after the centre. This
        // sub-stride offset is in normalized samples, independent of zoom.
        return .8 * Median(estimates[..count]) + .2 * pair - 2.5;
    }

    private static double[] AccumulateInk(float[] contrast, double maximum)
    {
        var ink = new double[contrast.Length + 1];
        for (var x = 0; x < contrast.Length; x++)
            ink[x + 1] = ink[x] + Math.Min(1, contrast[x] / (.13 * maximum));
        return ink;
    }

    private static void FitBoundaries(Letter[] run, float[] contrast, double maximum, double[] ink,
        Span<double> cuts, double unit)
    {
        // Bounded dynamic program. Each transition includes one glyph and
        // the cut to its right. Keep both outer edges immovable. If there
        // is no valid ordered path the existing projection remains intact.
        const int radius = 7, count = radius * 2 + 1;
        var starts = new double[run.Length + 1];
        var links = new byte[(run.Length + 1) * count];
        Span<double> previous = stackalloc double[count];
        Span<double> current = stackalloc double[count];
        starts[0] = cuts[0];
        previous[0] = 0;
        int prevCount = 1;
        for (int k = 1; k <= run.Length; k++)
        {
            int choices = 1;
            bool atEnd = k == run.Length;
            double expected = cuts[k];
            starts[k] = cuts[k];
            if (!atEnd)
            {
                expected = BoundaryEstimate(run, k, unit);
                // Limit any displacement to a stride and a half.
                int low = Math.Max(1, (int)Math.Ceiling(Math.Max(expected - radius, cuts[k] - 12) - .5));
                int high = Math.Min(contrast.Length - 2, (int)Math.Floor(Math.Min(expected + radius, cuts[k] + 12) - .5));
                if (low > high) return;
                choices = high - low + 1;
                starts[k] = low + .5;
            }
            var target = run[k - 1].Advance * unit;
            var weight = .9 / Math.Pow(Math.Max(6, target), 2);
            var minimum = Math.Max(2, .30 * target);
            bool reachable = false;
            for (int j = 0; j < choices; j++)
            {
                var x = starts[k] + j;
                double cost = double.PositiveInfinity;
                for (int h = 0; h < prevCount; h++)
                {
                    double from = starts[k - 1] + h, width = x - from;
                    if (width < minimum || !double.IsFinite(previous[h])) continue;
                    var error = width - target;
                    var value = previous[h] + weight * error * error;
                    var amount = ink[(int)x] - ink[(int)from];
                    if (run[k - 1].Space) value += .22 * amount / Math.Max(5, width);
                    else if (amount < 2.5) value += 1 - amount / 2.5;
                    if (value >= cost) continue;
                    cost = value;
                    links[k * count + j] = (byte)h;
                    reachable = true;
                }
                if (!atEnd)
                {
                    int p = (int)x;
                    cost += (contrast[p - 1] + 2 * contrast[p] + contrast[p + 1]) / (4 * maximum);
                    var distance = (x - expected) / radius;
                    cost += .24 * distance * distance;
                }
                current[j] = cost;
            }
            if (!reachable) return;
            prevCount = choices;
            current[..choices].CopyTo(previous);
        }

        var index = 0;
        for (int k = run.Length; k > 1; k--)
        {
            index = links[k * count + index];
            cuts[k - 1] = starts[k - 1] + index;
        }
    }
}
