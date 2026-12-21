using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioTypographyTests
{
    internal const string Caption = "MUSEUM NORTH";
    private const int Width = 920, Height = 280;
    private const double Size = 54;
    internal sealed record Print(string Text, string Family, double Tracking = 0, bool Bold = false,
        bool Italic = false, double Squeeze = 1)
    {
        internal string Name => Family.Replace(" ", "") + (Bold ? "-bold" : "") + (Italic ? "-italic" : "") +
            "-"+Math.Round(Tracking*1000) + (Squeeze != 1 ? "-scale" : "");
    }

    internal static (byte[] Pdf, TextLine Row) Typeset(Print sample)
    {
        var text = sample.Text;
        var brush = new SolidColorBrush(Color.FromRgb(198,65,43));
        FormattedText Layout(string t) => Type(t,Size,sample.Family,sample.Bold,sample.Italic,brush);
        var setting = Layout(text);
        var left = 67d;
        var top = 34d;
        var width = 0d;
        var pdf = Page(Width,Height,dc =>
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,Width,Height));
            dc.PushTransform(new TranslateTransform(left,top));
            dc.PushTransform(new ScaleTransform(sample.Squeeze,1));
            if (sample.Tracking == 0)
            {
                dc.DrawText(setting,new Point(0,0));
                width = setting.Width;
            }
            else
            {
                for (int i=0; i<text.Length; i++)
                {
                    var glyph=Layout(text.Substring(i,1));
                    if (i>0) width += Size * sample.Tracking;
                    dc.DrawText(glyph,new Point(width,0));
                    width += glyph.WidthIncludingTrailingWhitespace;
                }
            }
            dc.Pop();
            dc.Pop();
            dc.DrawRectangle(Brushes.SteelBlue,null,new Rect(50,123,812,3));
        });
        var cjk = text.Any(c => c > 255);
        var line = Row(text,new Rect(left,top+setting.Baseline-(cjk?49:43),width*sample.Squeeze,cjk?59:51));
        return (pdf,line);
    }

    public static void Run()
    {
        Print[] samples = [
            new(Caption,"Arial",.085),
            new("SUMMER DAY","Arial",.14),
            new("LETTER PRESS","Arial",.055,true),
            new("CITY GUIDE","Arial",.11,false,false,.84),
            new("STUDIO 2026","Arial",0,false,false,1.14),
            new("GARDEN CLUB","Georgia",.075),
            new("WEEKLY JOURNAL","Times New Roman",.06,true),
            new("ARTS FESTIVAL","Times New Roman",.052,false,true),
            new("DESIGN NOTES","Arial Black"),
            new("DATA TABLE","Impact"),
            new("Keyboard layout","Trebuchet MS"),
            new("Screen reader","Segoe UI Light"),
            new("Figure 12","Segoe UI Semibold"),
            new("Reading room","Calibri Light"),
            new("文字识别和排版","Microsoft YaHei Light"),
            new("簡繁文字測試","Microsoft JhengHei"),
            new("简体文字测试","Microsoft YaHei",.09),
            new("章节标题 2026","Microsoft YaHei",0,true)
        ];
        int matched=0, actual=0, available=0;
        double combined=0;
        var failures = new List<string>();
        foreach (var print in samples)
        {
            if (!PdfEditFonts.Available.Contains(print.Family)) continue;
            available++;
            var (pdf,line) = Typeset(print);
            Sample("type-source-"+print.Name,pdf);
            try
            {
                var plan = PdfScanTextEditor.Inspect(pdf,1,[line],[line],PdfStudioState.Empty,default);
                var box = plan.Box;
                var style = box.Style;
                var same = style.Family==print.Family && style.Bold==print.Bold && style.Italic==print.Italic;
                var output = PdfContentEditor.Apply(pdf,PdfStudioState.Empty with
                {
                    ScanChanges = plan.Changes, Boxes = [box with {Modified=true}]
                });
                using var reader = new PdfDocument(new PdfReader(new MemoryStream(output)));
                var lines = PdfPageAnalysis.Read(reader.GetPage(1),default).Lines;
                Sample("type-result-"+print.Name,output);
                TestAssert.True(lines.Count == 1 && lines[0].Text == print.Text,
                    "Incorrect selectable characters: " + string.Join("|",lines.Select(l => l.Text)));
                byte[] Raster(byte[] file) => StudioSeparationTests.Raster(file,1,Width,Height).GetAwaiter().GetResult();
                var source = Raster(pdf);
                var saved = Raster(output);
                long error=0,total=0;
                for (int i=0; i<source.Length; i+=4)
                {
                    if (i>=Width*4*114)
                    {
                        TestAssert.True(source[i]==saved[i] && source[i+1]==saved[i+1] && source[i+2]==saved[i+2],
                            "Line or adjacent page pixels changed");
                        continue;
                    }
                    total += 255-source[i];
                    error += Math.Abs(saved[i]-source[i]);
                }
                var mismatch = error/(double)Math.Max(1L,total);
                Console.WriteLine($"TYPE {print.Name} {(same?"OK":"SUB")} {style.Family} {style.Bold} {style.Italic} em {style.Size:F2} tracking {box.Tracking:F4} stretch {box.WidthScale:F3} diff {mismatch:F4}");
                TestAssert.True(same && Math.Abs(box.Tracking-print.Tracking)<.028 && mismatch<.38,
                    $"Unexpected face, letter advance or raster error in {print.Name}");
                combined+=mismatch;
                actual++;
                if (same) matched++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TYPE {print.Name} BLOCKED {ex.Message}");
                failures.Add(print.Name);
            }
        }
        Console.WriteLine($"TYPE-CHECK {matched}/{actual} available {available} of {samples.Length} mean {combined/Math.Max(1,actual):F4}");
        TestAssert.True(failures.Count==0 && actual==available && matched==actual && combined<=.24*actual,
            "Typography failures: "+string.Join(", ",failures));
    }
}
