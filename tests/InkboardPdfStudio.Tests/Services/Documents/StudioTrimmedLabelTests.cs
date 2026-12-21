using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioTrimmedLabelTests
{
    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_JPEG_OFFSETS") == "1")
        {
            foreach (bool side in new[] { true, false })
            for (int offset = 0; offset < 16; offset++) Check(side, true, offset);
            Console.WriteLine("PASS JPEG OFFSET 32 placements at every horizontal 4:2:0 block phase");
            return;
        }
        foreach (bool right in new[] { true, false })
        foreach (bool jpeg in new[] { false, true })
            Check(right, jpeg);
    }

    private static void Check(bool right, bool jpeg, int? shift = null)
    {
        const int width = 680, height = 232;
        var label = Type("A7", 42);
        var word = Type("SIGNAL", 42);
        const double top = 49;
        var x = (right ? 100 : 333) + shift.GetValueOrDefault();
        var neighbour = right ? x + label.Width + 24 : x - word.Width - 24;
        var target = Row("A7", new Rect(x, top + label.Baseline - 33, label.Width, 38));
        var body = Row("SIGNAL", new Rect(neighbour, top + word.Baseline - 33, word.Width, 38));
        var edge = right ? target.Bounds.Right : target.Bounds.Left;
        var other = right ? body.Bounds.Left : body.Bounds.Right;
        var clip = right ? other + 20 : other - 20;
        var extra = Row("X", new Rect(Math.Min(edge, clip), target.Bounds.Top, Math.Abs(edge - clip), 38)).Atoms.Single();
        var row = new TextLine(right ? [..target.Atoms, extra] : [extra, ..target.Atoms]);
        TextLine[] raw = [body, row];
        var merged = PageTextIndex.MergeRecognized([], raw).ToArray();
        TestAssert.Equal(2, merged.Length);
        TestAssert.True(merged[1].Atoms.SequenceEqual(target.Atoms));

        byte[] Draw(bool print, bool crossing = false, bool mark = false, bool wrong = false) =>
            Page(width, height, dc =>
            {
                var tint = new LinearGradientBrush(Color.FromRgb(249, 248, 247), Color.FromRgb(218, 232, 241), 15);
                dc.DrawRectangle(tint, null, new Rect(0, 0, width, height));
                dc.DrawText(word, new Point(neighbour, top));
                if (print) dc.DrawText(wrong ? Type("M8", 42) : label, new Point(x, top));
                dc.DrawLine(new Pen(Brushes.DarkCyan, 2.5), new Point(48, 113), new Point(570, 113));
                dc.DrawLine(new Pen(Brushes.SteelBlue, 2.5), new Point(84, 120), new Point(144, 134));
                dc.DrawLine(new Pen(Brushes.SteelBlue, 2.5), new Point(144, 134), new Point(112, 141));
                if (crossing)
                    dc.DrawLine(new Pen(Brushes.DarkSlateGray, 3), new Point(x - 10, 70), new Point(x + label.Width + 10, 70));
                if (mark) dc.DrawLine(new Pen(Brushes.Purple, 3), new Point(edge + (right ? 4 : -4), 52),
                    new Point(edge + (right ? 4 : -4), 83));
            }, jpeg);
        var source = Draw(true);
        var reviewed = new TextLine(row.Atoms.Select(g => g == extra ? g : g with { Corrected = true }).ToArray());
        TextLine[] confirmed = [body, reviewed];
        var check = PdfScanTextEditor.ProofLabel(reviewed, right ? 0 : 1, 2, confirmed);
        TestAssert.True(check != null && check.Text == target.Text);
        var preview = PdfScanTextEditor.Inspect(source, 1, [check!], confirmed, PdfStudioState.Empty, default);
        TestAssert.True(PdfScanTextEditor.ProofLabel(reviewed, right ? 1 : 0, 2, confirmed) == null);
        TestAssert.True(PdfScanTextEditor.ProofLabel(reviewed, right ? 0 : 1, 1, confirmed) == null);
        var pristine = source.ToArray();
        var blocks = PdfEditBlocks.Read(source, 1, PdfStudioState.Empty, raw, default).Where(b => b.IsRecognition).ToArray();
        TestAssert.True(blocks.Length == 2 && blocks[0].Bounds == body.Bounds && blocks[1].Bounds == target.Bounds);
        var edit = PdfScanTextEditor.Inspect(source, 1, [merged[1]], raw, PdfStudioState.Empty, default);
        var patch = edit.Changes.Single();
        TestAssert.True(patch.Restore!.Mask.SequenceEqual(preview.Changes.Single().Restore!.Mask));
        TestAssert.True(patch.GuardedInk.Count > 0 && patch.GuardedInk.All(g => !g.IntersectsWith(body.Bounds)));
        TestAssert.True(patch.Includes(row.Bounds.TopLeft + new Vector(row.Bounds.Width / 2, row.Bounds.Height / 2)));
        TestAssert.Equal("A7", edit.Box.Text);
        var removed = PdfStudioState.Empty with { ScanChanges = edit.Changes };
        var erased = PdfContentEditor.Apply(source, removed);
        var moved = edit.Box with { X = 460, Y = 154, Width = 110, Height = 64, Text = "Q9", Modified = true };
        var changed = PdfContentEditor.Apply(source, removed with { Boxes = [moved] });
        TestAssert.True(pristine.SequenceEqual(source));
        using (var document = new PdfDocument(new PdfReader(new MemoryStream(changed))))
            TestAssert.Equal("Q9", PdfPageAnalysis.Read(document.GetPage(1), default).Lines.Single().Text);
        var id = $"edge-{(right ? "suffix" : "prefix")}-{(jpeg ? "jpg" : "png")}";
        if (shift != null) id += "-" + shift.Value;
        byte[] Pixels(byte[] pdf) => StudioSeparationTests.Raster(pdf, 1, width, height).GetAwaiter().GetResult();
        var before = Pixels(source);
        var reference = Pixels(Draw(false));
        var after = Pixels(erased);
        int protectedChanges = 0, peak = 0;
        int outside = 0, dark = 0, area = 0, total = 0, max = 0;
        for (int j = 0; j < height; j++)
        for (int i = 0; i < width; i++)
        {
            bool scope = i >= x - 12 && i < x + label.Width + 12 && j >= 36 && j < 102;
            int at = (j * width + i) * 4;
            if (scope && Math.Abs(before[at] - reference[at]) > 64) dark++;
            for (int k = at; k < at + 3; k++)
            {
                if (!scope)
                {
                    if (before[k] != after[k])
                    {
                        outside++;
                        peak = Math.Max(peak, Math.Abs(before[k] - after[k]));
                        // The outer chroma interpolation fringe can share
                        // a block with the erased glyph. Account separately
                        // for every changed sample, including blank paper.
                        if (i < x - 20 || i > x + label.Width + 20 || j < 28 || j >= 110 ||
                            body.Bounds.Contains(new Point(i, j))) protectedChanges++;
                    }
                    continue;
                }
                int diff = Math.Abs(after[k] - reference[k]);
                area++;
                total += diff;
                max = Math.Max(max, diff);
            }
        }
        Console.WriteLine($"EDGE {id} source ink {dark}, outside {outside}, mean {total / (double)area:F3}, worst {max}");
        if (shift != null)
        {
            Console.WriteLine($"PHASE {id} left={x} width={label.Width:F3} protected={protectedChanges} fringe={outside} peak={peak}");
            Sample(id + "-before", source);
            Sample(id + "-changed", changed);
            Sample(id + "-erased", erased);
            TestAssert.True(dark > 250 && protectedChanges == 0 && peak <= 4 && total < 2 * area && max <= 29, id);
            return;
        }
        TestAssert.True(dark > 250 && outside == 0 && total < 2 * area && max <= (jpeg ? 29 : 5), id);
        Sample(id + "-before", source);
        Sample(id + "-changed", changed);
        Sample(id + "-erased", erased);

        void Guard(string scenario, TextLine[] rows, byte[]? sample = null)
        {
            try { PdfScanTextEditor.Inspect(sample ?? source, 1, [target], rows, PdfStudioState.Empty, default); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException($"Unsafe trim {id}, {scenario}");
        }
        Guard("crossed by a line", raw, Draw(true, crossing: true));
        Guard("side mark", raw, Draw(true, mark: true));
        Guard("different word", raw, Draw(true, wrong: true));
        Guard("reviewed extra", [body, new(row.Atoms.Select(g => g == extra ? g with { Corrected = true } : g).ToArray())]);
        Guard("source order", [row, body]);
        Guard("no matching owner", [row]);
        Guard("hidden owner", [body with { Excluded = true }, row]);
        Guard("hidden original", [body, row with { Excluded = true }]);
        Guard("ambiguous owner", [body, body, row]);
        Guard("reviewed owner", [new(body.Atoms.Select(a => a with { Corrected = true }).ToArray()), row]);
        Guard("native", [new(body.Atoms.Select(a => a with { Origin = TextOrigin.Native }).ToArray()), row]);
        Guard("weak owner", [new(body.Atoms.Select(a => a with { Confidence = .82 }).ToArray()), row]);
        Guard("other side missing", [body, new([extra, ..target.Atoms, extra])]);
        TestAssert.True(pristine.SequenceEqual(source));
        Console.WriteLine($"PASS EDGE {id} direct edit and deletion, 13 protected cases");
    }
}
