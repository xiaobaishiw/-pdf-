namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    // The CTC decoder can collapse a run of spaces into a single token
    // (or omit it altogether). For monospaced identifiers and code only,
    // require a good fit across the entire row and verify every blank cell
    // against the source pixels. Never remove a space or change a glyph.
    internal static void KeepFixedSpaces(List<Peak> peaks, float[] columns)
    {
        if (peaks.Count is < 9 or > 128 || columns.Length < 150) return;
        int letters = 0, digits = 0, adjacent = 0;
        double width = 0;
        bool wide = false;
        int previous = -1;
        for (int i = 0; i < peaks.Count; i++)
        {
            var p = peaks[i];
            if (p.Text == " ") continue;
            if (p.Text.Length != 1 || p.Text[0] is < '!' or > '~' || p.Score < .88f) return;
            if (char.IsAsciiDigit(p.Text[0])) digits++;
            if (char.IsAsciiLetter(p.Text[0])) letters++;
            if (previous >= 0)
            {
                var advance = p.Center - peaks[previous].Center;
                if (advance >= 50) wide = true;
                if (i == previous + 1 && advance is >= 12 and <= 44)
                {
                    width += advance;
                    adjacent++;
                }
            }
            previous = i;
        }
        if (!wide || letters < 2 || digits < 2 || adjacent < 5) return;
        double pitch = width / adjacent;
        if (pitch is < 18 or > 40) return;

        // Fit lattice coordinates using only non-space model peaks. A grid
        // across several words is more informative than one unusually large gap.
        Span<int> cell = stackalloc int[peaks.Count];
        previous = -1;
        int n = 0, changes = 0;
        double sx = 0, sy = 0, xx = 0, xy = 0;
        for (int i = 0; i < peaks.Count; i++)
        {
            if (peaks[i].Text == " ") continue;
            int x = 0;
            double y = peaks[i].Center;
            if (previous >= 0)
            {
                var step = (int)Math.Round((y - peaks[previous].Center) / pitch);
                if (step < i - previous || step > 5) return;
                if (step > i - previous)
                {
                    if (step < 3 || i - previous > 2) return;
                    changes++;
                }
                x = cell[previous] + step;
            }
            previous = i;
            cell[i] = x;
            sx += x;
            sy += y;
            xx += x * x;
            xy += x * y;
            n++;
        }
        if (changes == 0 || n < 8) return;
        var fit = (n * xy - sx * sy) / (n * xx - sx * sx);
        if (Math.Abs(fit - pitch) > .105 * pitch) return;
        double offset = (sy - fit * sx) / n;
        double squared = 0;
        for (var i = 0; i < peaks.Count; i++)
        {
            if (peaks[i].Text == " ") continue;
            var delta = offset + cell[i] * fit - peaks[i].Center;
            if (Math.Abs(delta) > fit * .27) return;
            squared += delta * delta;
        }
        if (squared > n * Math.Pow(fit * .14, 2)) return;

        var maximum = columns.Max();
        if (maximum < 100) return;
        previous = -1;
        var gaps = new List<(int Start, int Stop, int Columns)>(changes);
        for (int i = 0; i < peaks.Count; i++)
        {
            if (peaks[i].Text == " ") continue;
            if (previous >= 0 && cell[i] - cell[previous] > i - previous)
            {
                int left = (int)Math.Ceiling(offset + fit * (cell[previous] + .64) - 2.5);
                int right = (int)Math.Floor(offset + fit * (cell[i] - .64) - 2.5);
                if (left < 0 || right >= columns.Length || left >= right) return;
                for (int x = left; x <= right; x++)
                    if (columns[x] > maximum * .045) return;
                gaps.Add((previous, i, cell[i] - cell[previous] - 1));
            }
            previous = i;
        }

        // Additional spaces must not increase scan-edit confidence.
        float score = peaks.Min(p => p.Score);
        for (int i = gaps.Count - 1; i >= 0; i--)
        {
            var (start, stop, count) = gaps[i];
            if (stop == start + 2) peaks.RemoveAt(start + 1);
            for (int k = 1; k <= count; k++)
                peaks.Insert(start + k, new Peak(" ", offset + (cell[start] + k) * fit, score));
        }
    }
}
