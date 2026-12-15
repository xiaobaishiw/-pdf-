using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioHoldoutTests
{
    private static readonly string[] Sample =
    [
        "城市图书馆开放通知",
        "开放日期：2026年12月16日（星期三）",
        "一楼服务台受理图书借阅、归还和续借。",
        "如需前往三楼阅览室，请从东侧电梯进入。",
        "读者可通过自助终端查找馆藏和打印清单。",
        "每人每次限借8册，借期30天。",
        "新書推薦與讀者意見調查",
        "歡迎您在離館前填寫問卷，協助改善服務品質。",
        "請勿在室內使用擴音設備，手機請調至靜音。",
        "預約座位後，請於15分鐘內完成報到。",
        "服務時間如有變動，將在入口處另行公告。",
        "兒童閱讀區需由家長陪同入場。",
        "Library services and facilities",
        "Opening hours: 08:45 to 18:30, Monday to Friday.",
        "Access to the reading room is free of charge.",
        "New members should bring a photo ID.",
        "Please return all items before the due date.",
        "Your reference is LIB-2048-CN.",
        "馆藏查询 Catalogue",
        "自助终端 Terminal 03",
        "日均借阅量 1,856 册",
        "记录编号 BK-2026-1185",
        "二楼 Wi-Fi 仅供读者使用",
        "资料更新于 2026/12/14 16:25"
    ];

    public static void Run()
    {

        var reader = new WindowsOfflineOcrService();
        foreach (var degraded in new[] { false, true })
        {
            var visual = new DrawingVisual();
            var scale = degraded ? .53 : 1;
            using (var c = visual.RenderOpen())
            {
                c.PushTransform(new ScaleTransform(scale, scale));
                c.DrawRectangle(degraded ? new LinearGradientBrush(Color.FromRgb(220, 220, 214), Colors.White, 30) :
                    Brushes.White, null, new(0, 0, 1730, 2400));
                if (degraded) c.PushTransform(new RotateTransform(-1.65, 865, 1200));
                for (int i = 0; i < Sample.Length; i++)
                {
                    var title = i % 6 == 0;
                    var family = i switch { < 6 => "SimSun", < 12 => "Microsoft JhengHei", < 18 => "Times New Roman", _ => "Microsoft YaHei" };
                    var text = new FormattedText(Sample[i], CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                        new Typeface(new FontFamily(family), FontStyles.Normal, title ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                        title ? 47 : 32, degraded ? Brushes.DimGray : Brushes.Black, 1d);
                    var y = 115 + i * 84 + (i / 6) * 66;
                    c.DrawText(text, new Point(148, y));
                    if (title) c.DrawLine(new Pen(Brushes.Silver, 1.6), new Point(148, y + 68), new Point(1492, y + 68));
                }
                if (degraded) c.Pop();
                c.Pop();
            }
            BitmapSource bitmap = new RenderTargetBitmap((int)(1730 * scale), (int)(2400 * scale), 96, 96, PixelFormats.Pbgra32);
            ((RenderTargetBitmap)bitmap).Render(visual);
            if (degraded)
            {
                var codec = new JpegBitmapEncoder { QualityLevel = 44 };
                codec.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = new System.IO.MemoryStream();
                codec.Save(output);
                output.Position = 0;
                bitmap = new JpegBitmapDecoder(output, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            }
            bitmap.Freeze();
            var timer = Stopwatch.StartNew();
            var result = reader.ReadAsync(bitmap, new OcrRequest(), null, default).GetAwaiter().GetResult();
            timer.Stop();
            var gold = string.Concat(Sample);
            var textOut = string.Concat(result.Lines.Select(l => l.Text));
            var errors = StudioQualityTests.Distance(gold, textOut);
            var withoutSpaces = StudioQualityTests.Distance(gold.Replace(" ", ""), textOut.Replace(" ", ""));
            Console.WriteLine($"OCRTEST holdout degraded={degraded} elapsed={timer.ElapsedMilliseconds}ms lines={result.Lines.Count}/{Sample.Length} CER={errors}/{gold.Length} excluding-space-errors={withoutSpaces}");
            foreach (var pair in Sample.Zip(result.Lines))
                if (pair.First != pair.Second.Text) Console.WriteLine($"DIFF [{pair.First}] -> [{pair.Second.Text}] {pair.Second.Confidence:F2}");
            TestAssert.True(errors < gold.Length * (degraded ? .15 : .06), "Unexpected OCR degradation on the held-out page");
        }
    }
}
