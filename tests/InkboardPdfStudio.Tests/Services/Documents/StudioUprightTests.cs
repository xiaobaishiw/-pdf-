using System.Windows;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using Peak = InkboardPdfStudio.Services.Ocr.NeuralOcrEngine.Peak;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioUprightTests
{
    private sealed class Strip(int width)
    {
        internal readonly float[] Input = Enumerable.Repeat(1f, width * 48 * 3).ToArray();
        internal readonly float[] Columns = new float[width];
        internal int Width => width;

        internal void Fill(int left, int right, int top, int bottom)
        {
            for (int x = left; x < right; x++)
                for (int y = top; y <= bottom; y++)
                {
                    if (Input[y * width + x] > 0) Columns[x] += 255;
                    for (int c = 0; c < 3; c++) Input[(c * 48 + y) * width + x] = -1;
                }
        }

        internal void Read(List<Peak> peaks) => NeuralOcrEngine.CheckUprightLabels(peaks, Columns, Input, width);
    }

    public static void Run()
    {
        static TextLine Line(string value, double score) => new(value.Select((c, i) =>
            new TextAtom(c.ToString(), TextQuad.FromRect(new Rect(i * 20, 0, 20, 40)), TextOrigin.Recognized,
                char.IsWhiteSpace(c) ? .9999 : score)).ToArray());
        var fragments = Line("n   = n u", .79);
        var weak = NeuralOcrEngine.DirectionEvidence(fragments);
        TestAssert.True(fragments.Confidence > .87 && weak.Confidence < .87);
        TestAssert.True(NeuralOcrEngine.DirectionEvidence(Line("32 64", .99)).Score > weak.Score + .025);
        TestAssert.True(NeuralOcrEngine.DirectionEvidence(Line("I   ", .95)).Score < .7);
        TestAssert.Equal(0d, NeuralOcrEngine.DirectionEvidence(null).Score);
        TestAssert.Equal(0d, NeuralOcrEngine.DirectionEvidence(Line("    ", 1)).Score);

        foreach (var count in new[] { 1, 2, 3, 4 })
        foreach (var problem in new[] { "ok", "high", "broken", "connected", "uneven", "short", "oversized" })
        {
            var strip = new Strip(problem == "oversized" ? 112 : 87);
            strip.Fill(8, 19, 10, 38);
            for (var i = 0; i < count; i++)
            {
                int x = 36 + i * 12;
                int y = problem == "uneven" && i == 1 ? 16 : 8;
                strip.Fill(x, x + 5, y, problem switch { "broken" => 23, "short" => 17, _ => 38 });
                if (problem == "broken") strip.Fill(x, x + 5, 28, 38);
            }
            if (problem == "connected") strip.Fill(36, 41 + 12 * (count - 1), 8, 12);
            List<Peak> peaks = [new("A", 13, 1), new(" ", 28, 1), new("Ⅲ", 42, problem == "high" ? .99f : .66f)];
            var before = peaks.ToArray();
            strip.Read(peaks);
            if (count is 2 or 3 && problem == "ok")
            {
                TestAssert.True(peaks.Count == count + 2 && peaks.Take(2).SequenceEqual(before.Take(2)), $"{count} separated uprights");
                TestAssert.True(peaks.Skip(2).All(p => p.Text == "I" && p.Score == .66f));
                TestAssert.True(peaks.Skip(2).Select(p => p.Center).SequenceEqual(
                    Enumerable.Range(0, count).Select(i => 38.5 + 12 * i)));
            }
            else TestAssert.True(peaks.SequenceEqual(before), $"{count} {problem}");
        }

        foreach (var problem in new[] { "ok", "tight", "code", "spaced", "high" })
        {
            var strip = new Strip(94);
            strip.Fill(4, 18, 12, 39);
            strip.Fill(22, 34, 12, 39);
            strip.Fill(38, 53, 12, 39);
            strip.Fill(69, 74, 8, 38);
            if (problem == "tight") strip.Fill(53, 63, 12, 39);
            if (problem == "spaced")
                strip = Spaced();
            List<Peak> peaks = [new("F", 10, 1), new("i", 28, 1), new(problem == "code" ? "D" : "g", 45, 1),
                new("I", 72, problem == "high" ? .99f : .6f)];
            strip.Read(peaks);
            TestAssert.Equal(problem == "ok" ? 5 : 4, peaks.Count, problem);
            if (peaks.Count == 5) TestAssert.True(peaks[3].Text == " " && peaks[3].Score < .82 && peaks[4].Text == "I");
        }

        static Strip Spaced()
        {
            var strip = new Strip(94);
            for (int i = 0; i < 4; i++) strip.Fill(6 + i * 21, 11 + i * 21, 8, 38);
            return strip;
        }

        foreach (var problem in new[] { "ok", "actualOne", "capital", "noControls", "shortCode", "single", "high", "mixed", "inline" })
        {
            var word = problem switch { "capital" => "1ABC", "shortCode" => "1ab", "inline" => "A1ine", _ => "1ine" };
            var text = "14 " + word + " 12";
            var strip = new Strip(26 * text.Length);
            var peaks = text.Select((c, i) => new Peak(c.ToString(), i * 26 + 13,
                i == text.IndexOf(word, StringComparison.Ordinal) && problem != "high" ? .63f : .99f)).ToList();
            int last = text.Length - 2;
            void Draw(int index, bool digit)
            {
                var axis = index * 26 + 14;
                strip.Fill(axis - 2, axis + 3, digit ? 10 : 7, 39);
                for (int n = 2; n <= 10; n++)
                {
                    int y = digit ? 9 + (int)(.65 * n) : 7;
                    strip.Fill(axis - n, axis - n + 1, y, y + 3);
                }
            }
            Draw(3, problem == "actualOne");
            if (problem != "noControls") Draw(0, true);
            if (problem != "single") Draw(last, problem != "mixed");
            var cuts = Enumerable.Range(0, text.Length + 1).Select(i => i * 26d).ToArray();
            var result = NeuralOcrEngine.CheckLeadingStem(peaks, cuts, strip.Columns, strip.Input, strip.Width);
            TestAssert.Equal(problem == "ok" ? 3 : -1, result, problem);
        }
        foreach (int count in new[] { 2, 3, 4, 5 })
        foreach (int given in new[] { 0, 1, 2 })
        foreach (var problem in new[] { "ok", "ink", "weak", "mixed", "uneven", "missing" })
        {
            var input = "AB12" + new string(' ', given) + "C34567";
            int cell = 0;
            var columns = new float[680];
            var peaks = new List<Peak>();
            for (int j = 0; j < input.Length; j++)
            {
                if (j == 4 + given) cell = 4 + count;
                var center = 14 + cell * 26;
                if (j == 3 && problem == "uneven") center -= 11;
                var value = j == 5 + given && problem == "mixed" ? "课" : input[j].ToString();
                peaks.Add(new(value, center, problem == "weak" && j == 3 ? .75f : j == 0 ? .91f : .99f));
                if (value != " " && problem != "missing")
                    for (var k = center - 6; k < center + 7; k++) columns[k] = 1100;
                cell++;
            }
            if (problem == "ink") columns[120] = 90;
            var before = peaks.ToArray();
            NeuralOcrEngine.KeepFixedSpaces(peaks, columns);
            if (given < 2 && count <= 4 && problem == "ok")
            {
                TestAssert.Equal("AB12" + new string(' ', count) + "C34567", string.Concat(peaks.Select(p => p.Text)));
                TestAssert.True(peaks.Where(p => p.Text == " ").All(p => p.Score == .91f));
            }
            else TestAssert.True(peaks.SequenceEqual(before), $"{count} cells, {given} given, {problem}");
            TestAssert.True(before.Where(p => p.Text != " ").SequenceEqual(peaks.Where(p => p.Text != " ")));
            var once = peaks.ToArray();
            NeuralOcrEngine.KeepFixedSpaces(peaks, columns);
            TestAssert.True(peaks.SequenceEqual(once));
        }
        Console.WriteLine("PASS UPRIGHTS fixed pitch and nonuniform spacing, direction and blank confidence, separated strokes, Roman counters, broken/connected, real numeral/ID and mixed controls");
    }
}
