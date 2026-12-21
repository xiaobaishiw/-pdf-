using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using PageSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

// Build both the scan and its ground truth without text. Pixel tests must
// compare the actual saved PDF against a clean reference, not a white box.
internal static class StudioScanFixtures
{
    internal const string Heading = "SPRING MARKET";
    internal static TextLine Row(string value, Rect area) => new(value.Select((ch, i) =>
        new TextAtom(ch.ToString(), TextQuad.FromRect(area).Slice(i / (double)value.Length, (i + 1d) / value.Length),
            TextOrigin.Recognized, .995)).ToArray());

    internal static FormattedText Type(string value, double size, string family = "Arial", bool bold = false,
        bool italic = false, Brush? paint = null) =>
        new(value, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily(family), italic ? FontStyles.Italic : FontStyles.Normal,
                bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            size, paint ?? new SolidColorBrush(Color.FromRgb(22, 39, 62)), 1);

    internal static Color Shade(double x, double y, int grain)
    {
        // Two-axis illumination and a low-contrast printed screen.
        static byte Byte(double c) => (byte)Math.Clamp(Math.Round(c), 0, 255);
        return Color.FromRgb(Byte(232 - 46*x*x - 65*y*y + 18*x*y + grain),
            Byte(237 - 60*x*x - 27*y*y + 9*x - 7*y + grain), Byte(243 - 31*x*x - 64*y*y - 14*x*y + grain));
    }

    internal static int Grain(int x, int y) => (x % 6, y % 5) switch
    {
        (0 or 1, 1 or 2) => -11,
        (3 or 4, 3 or 4) => 8,
        _ => 0
    };

    internal static (byte[] Pdf, TextLine Line) Market(bool print, bool texture = false, bool jpeg = false)
    {
        const int width = 780, height = 318;
        var data = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var c = y is >= 18 and < 155 ?
                Shade((x-328)/350d, (y-85)/68d, texture ? Grain(x, y) : 0) : Colors.White;
            var n = (y * width + x)*3;
            data[n] = c.R; data[n+1] = c.G; data[n+2] = c.B;
        }
        var image = BitmapSource.Create(width,height,96,96,PixelFormats.Rgb24,null,data,width*3);
        var text = Type(Heading, 58);
        var pdf = Page(width, height, dc =>
        {
            dc.DrawImage(image, new Rect(0,0,width,height));
            if (print) dc.DrawText(text, new Point(76, 52));
            dc.DrawRectangle(Brushes.Teal, null, new Rect(26,134,709,3));
            dc.DrawText(Type("KEEP", 30), new Point(623,64));
            dc.DrawText(Type("01", 19), new Point(709,265));
        },jpeg);
        return (pdf, Row(Heading, new Rect(76, 52 + text.Baseline - 45, text.Width, 49)));
    }

    internal const int RotationPage = 710;
    internal static (byte[] Pdf, TextLine Line) Oriented(double degrees, bool print = true,
        bool cross = false, bool jpeg = false, bool tinted = false, bool divider = false, bool neighbour = false)
    {
        const double mid = RotationPage / 2d;
        var text = Type(Heading, 48);
        var rotate = new RotateTransform(degrees, mid, mid);
        var start = new Point(mid - text.Width / 2, mid - 26);
        var pdf = Page(RotationPage, RotationPage, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0,0,RotationPage,RotationPage));
            dc.PushTransform(rotate);
            if (tinted)
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(224,233,244),Color.FromRgb(193,216,224),34),
                    null, new Rect(70,260,570,190));
            if (print) dc.DrawText(text, start);
            dc.DrawRectangle(Brushes.Teal, null, new Rect(72, mid+42, 566, 3));
            if (divider)
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(22,39,62)),null,
                    new Rect(Math.Round(start.X+Type("SPRING ",48).WidthIncludingTrailingWhitespace-9),336,4,36));
            if (cross) dc.DrawLine(new Pen(Brushes.Navy, 3),new Point(174,286), new Point(245,401));
            dc.Pop();
            if (neighbour) dc.DrawText(Type("KEEP", 26), new Point(422,402));
        },jpeg);
        var line = Row(Heading, new Rect(start.X, start.Y + text.Baseline - 38, text.Width, 41));
        return (pdf, line.Map(rotate.Transform));
    }

    internal static byte[] ChineseTitle(string title, double angle)
    {
        var text = Type(title,48,"Microsoft YaHei");
        var mid=RotationPage*.5;
        return Page(RotationPage,RotationPage,dc=>
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,RotationPage,RotationPage));
            dc.PushTransform(new RotateTransform(angle,mid,mid));
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(229,241,255),Color.FromRgb(203,225,238),48),
                null,new Rect(74,260,562,185));
            dc.DrawText(text,new Point(mid-text.Width/2,mid-text.Height/2));
            dc.DrawRectangle(Brushes.Teal,null,new Rect(80,mid+52,550,3));
            dc.Pop();
        });
    }

    internal static byte[] Page(int width, int height, Action<DrawingContext> draw, bool jpeg = false)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder {QualityLevel = 91} : new PngBitmapEncoder();
        using var bytes = new MemoryStream();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(bytes);
        using var output = new MemoryStream();
        using (var document = new PdfDocument(new PdfWriter(output)))
        {
            var page = document.AddNewPage(new PageSize(width,height));
            new PdfCanvas(page).AddImageFittedIntoRectangle(ImageDataFactory.Create(bytes.ToArray()),page.GetPageSize(),false);
        }
        return output.ToArray();
    }

    internal static void Sample(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dir)
            File.WriteAllBytes(Path.Combine(dir, name + ".pdf"), bytes);
    }
}
