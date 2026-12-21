namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    private readonly record struct Band(int Left, int Right)
    {
        public int Width => Right - Left;
        public double Center => (Left + Right) * .5;
    }

    // CTC can collapse several vertical strokes into one Roman numeral,
    // or merge a detached capital I with the preceding word. Only revisit
    // uncertain labels whose original raster supplies independent evidence.
    internal static void CheckUprightLabels(List<Peak> peaks, float[] contrast, float[] input, int stride)
    {
        if (peaks.Count == 0 || !peaks.Any(x => IsUpright(x.Text) && x.Score < .82f)) return;
        double maximum = contrast.Max();
        if (maximum < 100) return;
        for (int end = peaks.Count; end > 0;)
        {
            int stop = end;
            var last = peaks[--end];
            if (!IsUpright(last.Text) || stop != peaks.Count && peaks[stop].Text != " ") continue;
            while (end > 0 && IsUpright(peaks[end - 1].Text)) end--;
            if (stop - end > 3) continue;
            if (end > 0 && peaks[end - 1].Text != " ")
            {
                if (stop - end == 1 && last.Text == "I" && last.Score < .82f)
                    SeparateInitial(end);
                continue;
            }

            float weakest = 1;
            bool compound = false;
            for (int k = end; k < stop; k++)
            {
                weakest = Math.Min(weakest, peaks[k].Score);
                compound |= peaks[k].Text is "Ⅱ" or "Ⅲ";
            }
            if (!compound || weakest >= .82f) continue;
            int left = 0, right = contrast.Length;
            if (end > 0)
            {
                if (end < 2) continue;
                var gap = Paper(peaks[end - 2].Center, peaks[end].Center);
                if (gap.Width < 8) continue;
                left = gap.Right;
            }
            if (stop < peaks.Count)
            {
                if (stop + 1 >= peaks.Count) continue;
                var gap = Paper(last.Center, peaks[stop + 1].Center);
                if (gap.Width < 8) continue;
                right = gap.Left;
            }
            if (right - left is < 10 or > 65) continue;
            var strokes = Stems(left, right);
            if (strokes is not { Count: 2 or 3 } ||
                strokes.Max(x => x.Width) - strokes.Min(x => x.Width) > 2) continue;
            double pitch = strokes[1].Center - strokes[0].Center;
            if (pitch is < 7 or > 18 ||
                strokes.Count == 3 && Math.Abs(strokes[2].Center - strokes[1].Center - pitch) > .18 * pitch) continue;
            if (end > 0 && peaks[end - 1].Center >= strokes[0].Center ||
                stop < peaks.Count && peaks[stop].Center <= strokes[^1].Center ||
                Math.Abs(strokes[0].Center - peaks[end].Center) > 12 ||
                Math.Abs(strokes[^1].Center - last.Center) > 28) continue;
            peaks.RemoveRange(end, stop - end);
            for (var k = 0; k < strokes.Count; k++)
                peaks.Insert(end + k, new Peak("I", strokes[k].Center, weakest));
        }

        static bool IsUpright(string text) => text is "I" or "Ⅰ" or "Ⅱ" or "Ⅲ";

        Band Paper(double start, double finish)
        {
            var best = new Band();
            int blank = 0;
            for (int x = (int)Math.Ceiling(start); x < (int)finish; x++)
            {
                blank = contrast[x] <= .05 * maximum ? blank + 1 : 0;
                if (blank > best.Width) best = new Band(x - blank + 1, x + 1);
            }
            return best;
        }

        // Allow a missing separator only after a whole word. Its blank
        // interval must be much wider than the word's own inter-letter gaps.
        void SeparateInitial(int i)
        {
            var start = i;
            while (start > 0 && peaks[start - 1].Text is { Length: 1 } text && char.IsAsciiLetter(text[0])) start--;
            if (i - start < 3 || start > 0 && peaks[start - 1].Text != " " ||
                !char.IsAsciiLetterLower(peaks[i - 1].Text[0]) || peaks[i].Center - peaks[i - 1].Center < 24) return;
            var gap = Paper(peaks[i - 1].Center, peaks[i].Center);
            if (gap.Width < 12) return;
            for (int k = start; k + 1 < i; k++)
                if (Paper(peaks[k].Center, peaks[k + 1].Center).Width * 2 + 2 > gap.Width) return;
            int right = contrast.Length;
            if (i + 1 < peaks.Count)
            {
                if (i + 2 >= peaks.Count) return;
                var after = Paper(peaks[i].Center, peaks[i + 2].Center);
                if (after.Width < 8) return;
                right = after.Left;
            }
            if (right - gap.Right > 34 || Stems(gap.Right, right) is not { Count: 1 } stems ||
                Math.Abs(stems[0].Center - peaks[i].Center) > 9) return;
            peaks.Insert(i, new Peak(" ", gap.Center, peaks[i].Score));
        }

        List<Band>? Stems(int left, int right)
        {
            var result = new List<Band>(3);
            int firstTop = 0, firstBottom = 0;
            for (int x = left; x < right;)
            {
                if (contrast[x] < .095 * maximum) { x++; continue; }
                var first = x++;
                while (x < right && contrast[x] >= .095 * maximum) x++;
                var mark = new Band(first, x);
                if (mark.Width is < 2 or > 9 || result.Count >= 3 ||
                    result.Count > 0 && mark.Left - result[^1].Right < 2) return null;
                int center = (int)mark.Center;
                if (contrast[center] < maximum * .52) return null;
                // A dot, diagonal, underline or several broken strokes can have
                // a similar projection. Require a single tall, unbroken stem.
                if (!VerticalStroke(input, stride, center, .42, out int top, out int bottom, out _) ||
                    bottom - top < Math.Max(15, mark.Width * 2.6)) return null;
                if (result.Count == 0) { firstTop = top; firstBottom = bottom; }
                else if (Math.Abs(firstTop - top) > 2 || Math.Abs(firstBottom - bottom) > 2) return null;
                result.Add(mark);
            }
            return result;
        }
    }
}
