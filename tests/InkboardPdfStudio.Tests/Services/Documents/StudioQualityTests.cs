using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

/// <summary>Deterministic synthetic benchmark. Run separately so measurements do not include unrelated test activity.</summary>
public static class StudioQualityTests
{
    private static readonly string[] Chinese =
    [
        "请于周五前提交项目进度与测试报告。",
        "数据保存在本机，无需连接网络。",
        "阅读文档时，可以直接选择图片中的文字。",
        "会议室预约时间为上午九点至十一点。",
        "同一段内容可以同时包含中文和英文。",
        "离线文字识别适用于扫描版合同和书籍。",
        "请核对姓名、地址以及订单编号。",
        "付款金额以发票上标明的数字为准。",
        "青山绿水，春风吹过安静的校园。",
        "本页共有十二行中文，字体大小不同。",
        "在页面空白处拖动可以平移画布。",
        "保存后重新打开文件，继续编辑批注。"
    ];
    private static readonly string[] Traditional =
    [
        "繁體中文與英文資料整理",
        "請點擊儲存並重新開啟檔案。",
        "圖片中的文字也可以直接選取。",
        "臺北市信義區辦公室聯絡資訊",
        "閱讀與編輯工具將於下週更新。",
        "離線辨識毋須連接網際網路。",
        "軟體版本與作業系統相容性測試",
        "顯示頁碼並調整視窗寬度。",
        "掃描文件應保留原來的版面。",
        "縮放與旋轉後仍能準確對齊。",
        "檢查電子郵件地址及電話號碼。",
        "選取文字後調整字型與背景顏色。"
    ];
    private static readonly string[] Latin =
    [
        "Inkboard PDF Studio",
        "Review the final project report.",
        "Please keep the original document.",
        "Windows 11 (64-bit) CPU",
        "English words and numbers 2026",
        "The quick brown fox jumps over a lazy dog.",
        "Reference number: AB-120573",
        "Schedule a meeting at 9:30 AM.",
        "Copy, highlight and edit text.",
        "Select a region to scan again.",
        "This file contains two columns.",
        "Page 2 of 12"
    ];
    private static readonly string[] Mixed =
    [
        "版本 Version 3.2",
        "批次编号 ID 2026-045",
        "离线 OCR 文字识别",
        "总计 CNY 1,208.50",
        "用户手册 User Guide",
        "A4 彩色打印 300 dpi",
        "文档格式 PDF 1.7",
        "第 12 页 Page 12",
        "文件名称 test.pdf",
        "上海 Shanghai 2026",
        "订单号 Order No. 501",
        "支持 Windows 10 和 11"
    ];

    internal static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            var previous = row[0]++;
            for (int j = 1; j <= b.Length; j++)
            {
                var old = row[j];
                row[j] = Math.Min(Math.Min(row[j - 1], row[j]) + 1, previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = old;
            }
        }
        return row[^1];
    }

    public static void Run()
    {

        var reader = new WindowsOfflineOcrService();
        foreach (var angle in Environment.GetEnvironmentVariable("INKBOARD_ANGLES")?.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)) ?? new[] { 0d, 2.8, 90, 180, 270 })
        {
            const int width = 1830, height = 2560;
            var half = angle is 90 or 270;
            var transform = new Matrix();
            transform.RotateAt(angle, width / 2d, height / 2d);
            if (half) transform.Translate((height - width) / 2d, (width - height) / 2d);
            var visual = new DrawingVisual();
            var truth = new List<(string Group, string Text, Point Center, Point[] Glyphs)>();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, half ? height : width, half ? width : height));
                ctx.PushTransform(new MatrixTransform(transform));
                void Rows(string group, string[] lines, double x, double y, string family)
                {
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var origin = new Point(x, y + 80 * i);
                        var size = new[] { 34d, 29, 24, 21 }[i % 4];
                        var fg = i % 5 == 4 ? Brushes.Gray : Brushes.Black;
                        var text = new FormattedText(lines[i], CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                            new Typeface(family), size, fg, 1);
                        ctx.DrawText(text, origin);
                        var center = transform.Transform(new Point(origin.X + text.Width / 2, origin.Y + text.Height / 2));
                        var glyphs = Enumerable.Range(0, lines[i].Length).Select(n =>
                        {
                            var r = text.BuildHighlightGeometry(origin, n, 1).Bounds;
                            return transform.Transform(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
                        }).ToArray();
                        truth.Add((group, lines[i], center, glyphs));
                    }
                }
                Rows("simplified", Chinese, 125, 160, "Microsoft YaHei");
                Rows("latin", Latin, 125, 1350, "Arial");
                Rows("traditional", Traditional, 1030, 160, "Microsoft JhengHei");
                Rows("mixed", Mixed, 1030, 1350, "DengXian");
                ctx.Pop();
            }
            var bitmap = new RenderTargetBitmap(half ? height : width, half ? width : height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            var watch = Stopwatch.StartNew();
            var ocr = reader.ReadAsync(bitmap, new(), null, default).GetAwaiter().GetResult();
            watch.Stop();
            var overall = string.Concat(truth.Select(l => l.Text));
            var actual = string.Concat(ocr.Lines.Select(l => l.Text));
            Console.WriteLine($"OCRTEST quality {angle}° elapsed={watch.ElapsedMilliseconds}ms lines={ocr.Lines.Count}/48 reading-distance={Distance(overall, actual)}/{overall.Length}");
            TestAssert.True(ocr.Lines.Count >= 46 && Distance(overall, actual) < overall.Length * .03, $"Incorrect reading order or missing text at {angle}°");
            var mapping = ocr.Lines.Select(l => (Line: l, Group: truth.MinBy(t => (t.Center - (l.Bounds.TopLeft + (l.Bounds.BottomRight - l.Bounds.TopLeft) / 2)).Length)));
            foreach (var group in truth.GroupBy(t => t.Group))
            {
                int raw = 0, compact = 0, total = 0, matched = 0, covered = 0;
                var errors = new List<double>();
                foreach (var reference in group)
                {
                    var segments = mapping.Where(pair => pair.Group == reference).Select(p => p.Line).ToArray();
                    var combined = string.Concat(segments.Select(l => l.Text));
                    var expected = reference.Text;
                    raw += Distance(combined, expected);
                    compact += Distance(combined.Replace(" ", ""), expected.Replace(" ", ""));
                    total += expected.Length;
                    if (combined != expected)
                    {
                        Console.WriteLine($"DIFF {angle} {group.Key}: [{expected}] -> [{combined}]");
                        continue;
                    }
                    var atoms = segments.SelectMany(l => l.Atoms).ToArray();
                    for (var i = 0; i < expected.Length; i++)
                    {
                        if (char.IsWhiteSpace(expected[i])) continue;
                        var q = atoms[i].Quad;
                        var p = reference.Glyphs[i];
                        errors.Add((q.Center - p).Length);
                        matched++;
                        if (q.Contains(p)) covered++;
                    }
                }
                errors.Sort();
                var p95 = errors.Count > 0 ? errors[(int)(errors.Count * .95)] : double.NaN;
                TestAssert.True(raw < total * .04 && matched > 0 && covered >= matched * .95 && p95 < 8,
                    $"Text or coordinates outside tolerance at {angle}°, {group.Key}");
                Console.WriteLine($"OCRTEST {angle} {group.Key} CER={raw}/{total} excluding-space-errors={compact} hit={covered}/{matched} p95={p95:F1}px");
            }
        }
    }
}
