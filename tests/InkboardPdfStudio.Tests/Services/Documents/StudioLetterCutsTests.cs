using System.Windows;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Services.Ocr;
using Peak = InkboardPdfStudio.Services.Ocr.NeuralOcrEngine.Peak;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioLetterCutsTests
{
    public static void Run()
    {
        // Monospaced code must not inherit proportional spacing.
        var glyphs = "if (width > 1)".Select((c, i) => new Peak(c.ToString(), 12 + 24 * i, .98f)).ToList();
        var columns = Enumerable.Range(0, glyphs.Count * 24).Select(x => x % 24 < 14 ? 100f : 0f).ToArray();
        var start = Enumerable.Range(0, glyphs.Count + 1).Select(i => i * 24d).ToArray();
        var aligned = start.ToArray();
        NeuralOcrEngine.RefineLetterCuts(glyphs, columns, 100, aligned);
        TestAssert.True(start.SequenceEqual(aligned));
        NeuralOcrEngine.RefineLetterCuts(glyphs, new float[columns.Length], 1, aligned);
        TestAssert.True(start.SequenceEqual(aligned));

        // A short label and the next line share part of the first glyph.
        // The mask follows the reading axis, also on a reversed scan.
        var row = TextQuad.FromRect(new Rect(40, 60, 24 * glyphs.Count, 48));
        var neighbour = TextQuad.FromRect(new Rect(15, 64, 36, 38));
        foreach (int rotation in new[] { 0, 3, 90, 180, 270 })
        {
            var matrix = new System.Windows.Media.Matrix();
            matrix.Rotate(rotation);
            var mask = NeuralOcrEngine.OverlapMask(row.Map(matrix.Transform), [neighbour.Map(matrix.Transform)],
                columns.Length, start)!;
            TestAssert.True(mask[0] && mask.Count(x => x) == 1);
        }

        var random = new Random(7);
        const string keys = "wordMix1.AIiWmldtj,;456!a'b/ ( )";
        int changed = 0;
        for (int sample = 0; sample < 500; sample++)
        {
            int n = random.Next(4, 96);
            var peaks = new List<Peak>(n);
            var cuts = new double[n + 1];
            var contrast = new List<float>();
            for (int i = 0; i < n; i++)
            {
                var text = i % 19 == 11 ? "課" : i % 31 == 12 ? "fi" : keys[random.Next(keys.Length)].ToString();
                double width = random.Next(1, 5) * 8;
                peaks.Add(new Peak(text, contrast.Count + width * .5, i % 23 == 6 ? .1f : .95f));
                for (int x = 0; x < width; x++)
                    contrast.Add((float)(text == " " ? 0 : random.NextDouble() * 100));
                cuts[i + 1] = contrast.Count;
            }
            var before = cuts.ToArray();
            var projection = contrast.ToArray();
            var protect = Enumerable.Range(0, n).Select(i => i == 0 && sample % 2 == 0 || i % 37 == 9).ToArray();
            NeuralOcrEngine.RefineLetterCuts(peaks, projection, 100, cuts, protect);
            if (!cuts.SequenceEqual(before)) changed++;
            TestAssert.True(before[0] == cuts[0] && before[^1] == cuts[^1]);
            for (var i = 0; i < n; i++)
            {
                TestAssert.True(cuts[i] < cuts[i + 1] && Math.Abs(cuts[i] - before[i]) <= 12);
                if (protect[i] || peaks[i].Text is "課" or "fi" || peaks[i].Score < .35)
                    TestAssert.True(before[i] == cuts[i] && before[i + 1] == cuts[i + 1]);
            }
            TestAssert.True(contrast.SequenceEqual(projection));
        }
        TestAssert.True(changed >= 200);
        Console.WriteLine($"PASS LETTERCUTS 500 ordered projections, {changed} adjusted, fixed pitch, uncertain, CJK, ligatures and outer edges preserved");
    }
}
