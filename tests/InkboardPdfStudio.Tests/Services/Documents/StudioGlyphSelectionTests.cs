using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioGlyphSelectionTests
{
    // These lines are separate from the ordinary reading-order fixture.
    // Repeated stems, thin punctuation and italic joins are common in slides.
    private static readonly string[][] Samples =
    [
        [
            "Build a reliable digital clock.",
            "The final item is different.",
            "A small italic title",
            "Slide 11: Shift left by one bit",
            "Limits of parallel circuits",
            "Finish writing in the margin.",
            "Unit 6, line 17, table 4",
            "Will it fit inside?"
        ],
        [
            "Illustrate the timing diagram.",
            "Fig. 1: Input and output",
            "Multiply by a little less.",
            "Mobile WiFi signal strength",
            "It's time to fill in the gaps.",
            "List the files in this folder.",
            "Minimum and maximum",
            "A 1.5 V battery in series"
        ],
        [
            "A bit flip in main memory",
            "Simplify the following expression.",
            "Field width is 16 bits.",
            "Review all definitions",
            "Read a line of text.",
            "File size: 117.2 MiB",
            "Keep the original illustration.",
            "Wide columns and thin rules"
        ],
        [
            "Find the limit of a sequence.",
            "Right and left triangles",
            "Click to view full details.",
            "Little variation in voltage",
            "Write down the initial value.",
            "Time is limited.",
            "Position the cursor accurately.",
            "Do not split this paragraph."
        ],
        [
            "电路实验 Lab 11",
            "簡化邏輯 Digital Logic",
            "位移指令 Shift Left",
            "網路設定 WiFi 6",
            "公式整理 Unit 4.1",
            "点击保存 File 12",
            "檔案名稱 final.pdf",
            "主存容量 512 MiB"
        ],
        [
            "Part 1. Timing and control",
            "128 bits per line",
            "Serial link: 115200 baud",
            "The left shift instruction",
            "Open file A11 in read mode.",
            "Add a prefix to each label.",
            "Highlight this line in blue.",
            "Think critically about it."
        ]
    ];

    // A separate specimen for validating the proportional and fixed-pitch paths.
    private static readonly string[][] Alternate =
    [
        [
            "WIDTH 16, limit 1234",
            "int value = item * 8;",
            "bitwise shift left",
            "Memory: 0x001AF800",
            "printf line 19",
            "if (total > 14)",
            "Linker script file",
            "value = word + 1"
        ],
        [
            "File list: week11.txt",
            "Quick fill: 128 MB",
            "WiFi interface (client)",
            "A11 B12 C13 D14",
            "1.431 x 2.718",
            "dividend and divisor",
            "Cells 1 to 100",
            "Unit 1 / Unit 2"
        ],
        [
            "Effective resistance",
            "Follow the instruction.",
            "Timing for two flips",
            "Small list of valid digits",
            "Fixed and variable costs",
            "A little more light",
            "Add the first term twice.",
            "A. Smith and J. Williams"
        ],
        [
            "Example 14.11",
            "A matrix with five rows",
            "Write a short introduction.",
            "Traffic at a signal",
            "Compare width and height.",
            "Time to complete: 15 min",
            "Network communication",
            "Editing a highlighted file"
        ],
        [
            "資料格式 File Type",
            "實驗報告 Lab I",
            "附錄 Appendix VII",
            "WiFi 連線密碼",
            "完成時間 11:50",
            "第 4 節 Pointer",
            "練習 Unit III",
            "電力系統 Power Grid"
        ],
        [
            "Floating point notation",
            "Limits and continuity",
            "A fixed set of principles.",
            "Initial conditions",
            "Learning from mistakes",
            "Mobile and wireless",
            "Review figure 10.5",
            "Topics for discussion"
        ]
    ];

    private sealed record Sample(int Family, string Value, Point Center, Point[] Glyphs);

    public static void Run()
    {
        var reader = new WindowsOfflineOcrService();
        var alternate = Environment.GetEnvironmentVariable("INKBOARD_GLYPH_VARIANT") == "fixed";
        foreach (var angle in Environment.GetEnvironmentVariable("INKBOARD_GLYPH_ANGLES")?.Split(',')
            .Select(x => double.Parse(x, CultureInfo.InvariantCulture)) ?? [0d, -2.3, 90, 180, 270])
            Measure(reader, angle, alternate);
    }

    private static void Measure(WindowsOfflineOcrService reader, double angle, bool alternate)
    {
        const int width = 1930, height = 2470;
        var half = angle is 90 or 270;
        var transform = new Matrix();
        transform.RotateAt(angle, width / 2d, height / 2d);
        if (half) transform.Translate((height - width) / 2d, (width - height) / 2d);
        var visual = new DrawingVisual();
        var page = new Rect(0, 0, half ? height : width, half ? width : height);
        var truth = new List<Sample>();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, page);
            ctx.PushTransform(new MatrixTransform(transform));
            var source = alternate ? Alternate : Samples;
            string[] families = alternate
                ? ["Consolas", "Courier New", "Cambria", "Arial Narrow", "Microsoft JhengHei", "Georgia"]
                : ["Segoe UI", "Calibri", "Times New Roman", "Arial", "Microsoft YaHei", "Verdana"];
            double[] sizes = [31, 27, 24, 21];
            var culture = CultureInfo.GetCultureInfo("zh-CN");
            for (var k = 0; k < source.Length; k++)
            {
                var type = new Typeface(new FontFamily(families[k]), k == (alternate ? 2 : 3) ? FontStyles.Italic : FontStyles.Normal,
                    k == 5 ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                for (int n = 0; n < source[k].Length; n++)
                {
                    var value = source[k][n];
                    var origin = new Point(105 + (k / 3) * 970, 126 + k % 3 * 756 + 86 * n);
                    var text = new FormattedText(value, culture, FlowDirection.LeftToRight, type, sizes[n % 4],
                        n == 4 ? Brushes.DimGray : Brushes.Black, 1);
                    ctx.DrawText(text, origin);
                    var middle = transform.Transform(origin + new Vector(text.Width / 2, text.Height / 2));
                    var points = Enumerable.Range(0, value.Length).Select(i =>
                    {
                        var r = text.BuildHighlightGeometry(origin, i, 1).Bounds;
                        return transform.Transform(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
                    }).ToArray();
                    truth.Add(new(k, value, middle, points));
                }
            }
            ctx.Pop();
        }
        var image = new RenderTargetBitmap((int)page.Width, (int)page.Height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        var ocr = reader.ReadAsync(image, new(), null, default).GetAwaiter().GetResult();
        var index = new PageTextIndex(new(0, 0, page.Width, page.Height, 0), ocr.Lines);
        var matched = ocr.Lines.ToLookup(l =>
        {
            var center = l.Bounds.TopLeft + (l.Bounds.BottomRight - l.Bounds.TopLeft) / 2;
            return truth.MinBy(x => (x.Center - center).Length)!;
        });
        var errors = new List<double>();
        int chars = 0, edits = 0, exact = 0, hits = 0, spans = 0, selected = 0, repetitions = 0, inside = 0;
        foreach (var item in truth)
        {
            var expected = item.Value;
            var segments = matched[item].ToArray();
            var combined = string.Concat(segments.Select(l => l.Text));
            chars += expected.Length;
            edits += StudioQualityTests.Distance(expected, combined);
            // Do not treat a substitution as a geometric error. Evaluate the
            // full text separately, and disclose how many lines match exactly.
            if (expected != combined) continue;
            exact++;
            var atoms = segments.SelectMany(l => l.Atoms).ToArray();
            TestAssert.Equal(expected.Length, atoms.Length);
            var letters = Enumerable.Range(0, expected.Length).Where(i => !char.IsWhiteSpace(expected[i])).ToArray();
            for (int k = 0; k < letters.Length; k++)
            {
                int i = letters[k];
                var quad = atoms[i].Quad;
                var point = item.Glyphs[i];
                errors.Add((quad.Center - point).Length);
                var hit = quad.Contains(point);
                if (hit) hits++;
                if ("ilI1tf.,'".Contains(expected[i]))
                {
                    repetitions++;
                    if (hit) inside++;
                }
                if (k + 3 >= letters.Length) continue;
                int j = letters[k + 3];
                var end = item.Glyphs[j];
                bool Matches(PageTextRange? range) => range is { Atoms.Count: > 0 } &&
                    range.Atoms[0] == atoms[i] && range.Atoms[^1] == atoms[j] && range.Text == expected[i..(j + 1)];
                if (Matches(index.Select(1, point, end)) && Matches(index.Select(1, end, point))) selected++;
                spans++;
            }
        }
        errors.Sort();
        var p95 = errors.Count == 0 ? double.PositiveInfinity : errors[(int)(errors.Count * .95)];
        Console.WriteLine($"GLYPH {angle} exact={exact}/{truth.Count} CER={edits}/{chars} centers={hits}/{errors.Count} thin={inside}/{repetitions} spans={selected}/{spans} p95={p95:F2}px");
        TestAssert.True(exact >= 40 && edits < .04 * chars && errors.Count >= 650 && hits >= .99 * errors.Count &&
            repetitions > 150 && inside >= .98 * repetitions && selected >= .98 * spans && p95 < 6,
            $"Glyph selection at {angle}° outside tolerance.");
    }
}
