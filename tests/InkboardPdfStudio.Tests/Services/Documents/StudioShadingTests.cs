using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioShadingTests
{
    public static void Run()
    {
        VerifyPixels(false);
        VerifyPixels(true);
        VerifyPixels(false, true);
        VerifySafety();
    }

    // Compare the actual image written by the desktop editor with an
    // otherwise identical scan which never contained any type.
    internal static void VerifyChineseFill(byte[] source, byte[] saved, int angle)
    {
        static byte[] Pixels(byte[] bytes)
        {
            using var doc = new PdfDocument(new PdfReader(new MemoryStream(bytes)));
            var page = doc.GetPage(1);
            var name = PdfPageAnalysis.Read(page, default).Images.Single().Name;
            return page.GetResources().GetResource(PdfName.XObject).GetAsStream(new PdfName(name)).GetBytes();
        }
        var clean = Pixels(ChineseTitle(" ", angle));
        var before = Pixels(source);
        var after = Pixels(saved);
        TestAssert.True(clean.Length == 3*RotationPage*RotationPage && before.Length == after.Length && before.Length == clean.Length);
        int count = 0, total = 0, worst = 0, rule = 0;
        for (int i = 0; i < after.Length; i += 3)
        {
            int delta = 0, ink = 0;
            for (int j = i; j < i+3; j++)
            {
                delta = Math.Max(delta,Math.Abs(after[j]-clean[j]));
                ink = Math.Max(ink,Math.Abs(before[j]-clean[j]));
            }
            worst = Math.Max(worst,delta);
            if (ink > 25) { total += delta; count++; }
            if (clean[i]<135 && clean[i+1]>95) rule=Math.Max(rule,delta);
        }
        Console.WriteLine($"RESTORE CJK {angle} ink {count} mean {total/(double)count:F4} max {worst} rule {rule}");
        TestAssert.True(count>4500 && worst<=2 && total < count*.45 && rule==0);
    }

    private static void VerifyPixels(bool grain, bool jpeg = false)
    {
        var (pdf,row) = Market(true,grain,jpeg);
        var suffix = grain ? "screen" : jpeg ? "jpeg" : "light";
        Sample("paper-before-"+suffix, pdf);
        var plan = PdfScanTextEditor.Inspect(pdf,1,[row],[row],PdfStudioState.Empty,default);
        var result = PdfContentEditor.Apply(pdf,PdfStudioState.Empty with
        {
            ScanChanges = plan.Changes,
            Boxes = [plan.Box with { X = 106, Y = 197, Text = "WINTER FAIR", Modified = true }]
        });
        Sample("paper-after-"+suffix,result);
        byte[] Raster(byte[] content) => StudioSeparationTests.Raster(content,1).GetAwaiter().GetResult();
        var clean = Raster(Market(false,grain,jpeg).Pdf);
        var original = Raster(pdf);
        var edited = Raster(result);
        long total = 0;
        int count = 0, worst = 0, outside = 0;
        for (int y=0; y<167; y++)
        for (int x=0; x<780; x++)
        for (int c=0; c<3; c++)
        {
            int i=(y*780+x)*4+c;
            if (x is < 49 or > 600 || y is < 42 or >= 130)
                outside=Math.Max(outside,Math.Abs(edited[i]-original[i]));
            var error = Math.Abs(edited[i]-clean[i]);
            worst = Math.Max(worst,error);
            if (Math.Abs(original[i]-clean[i])<35) continue;
            total+=error; count++;
        }
        Console.WriteLine($"PAPER {suffix} samples {count} avg {total/(double)count:F3} max {worst} protected {outside}");
        TestAssert.True(count>8000 && outside <= (jpeg?3:0) && worst <= (jpeg?25:3) &&
            total < count*(jpeg?4:1.2), "Background differs from the reference or a neighbour changed");
    }

    private static void VerifySafety()
    {
        const int width=270,height=70;
        var area = new Rect(0,0,width,height);
        var line = Row("EEEE", new Rect(24,10,222,50));
        for (int variant = 0; variant < 5; variant++)
        {
            var source = new Color[width*height];
            var random = new Random(63);
            for (int y=0; y<height; y++)
            for (int x=0; x<width; x++)
            {
                int offset = (x-28)%58;
                bool ink=x>=28 && x<245 && y>=15 && y<=54 && (offset<6 ||
                    offset<36 && (y<21 || y>48 || y is >=31 and <=36));
                var background=Shade((x-131)/140d,(y-34)/38d,0);
                var paper=variant switch
                {
                    0 => (x/5+y/4)%2==0 ? Colors.Turquoise : Colors.Orange,
                    1 => Color.FromRgb((byte)random.Next(10,245),(byte)random.Next(10,245),(byte)random.Next(10,245)),
                    2 when y is >= 12 and < 58 => x%2==0 ? Colors.Purple : Colors.Gold,
                    _ => background
                };
                var value = ink ? Colors.Black : paper;
                if (variant==3 && x is >= 44 and <= 45 || variant==4 && Math.Abs(x-2*y-6)<=2)
                    value = Colors.Crimson;
                source[y*width+x]=value;
            }
            try
            {
                ScanInkSeparation.Analyze(source,width,height,area,line,false,default);
                throw new InvalidOperationException("Unsafe surface accepted: "+variant);
            }
            catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("保留原图")); }
        }
        Console.WriteLine("PAPER rejected random, hatching, misleading margins, vertical line and handwritten crossing");
    }
}
