using System.IO;
using Colors = System.Windows.Media.Colors;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using PDFtoImage;
using SkiaSharp;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioHighlighterAppearanceTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-marker-display-");
        try
        {
            var path = Path.Combine(temp.FullName, "editable.pdf");
            var merged = Path.Combine(temp.FullName, "merged.pdf");
            var handout = Path.Combine(temp.FullName, "handout.pdf");
            using (var file = new PdfDocument(new PdfWriter(path))) Sheet(file);
            File.Copy(path, merged);
            var dot = new HandwritingStroke(1, EditorToolKind.Highlighter,Colors.Gold,12,1,true,[new(57,100,.5)]);
            HandwritingStroke Line(int y, double alpha, bool marker = true) =>
                new(1, marker ? EditorToolKind.Highlighter : EditorToolKind.Pen,Colors.Gold,12,alpha,true,
                    [new(24,y,.5),new(97,y,.5),new(174,y,.5)]);
            var group = new HandwritingPageState(1, [Line(20,1),Line(40,1),Line(40,1),Line(60,.28),Line(80,1,false),dot],200,120);
            var storage = new PdfHandwritingPersistenceService();
            var snapshot = new HandwritingDocumentState(path,[group]);
            storage.SaveEditableState(path,snapshot);
            storage.MergeIntoPdf(merged,snapshot with { SourcePath = merged });
            var stored = storage.LoadEditableState(path).Pages.Single().Strokes;
            TestAssert.True(stored.Select(s => s.Opacity).SequenceEqual(group.Strokes.Select(s => s.Opacity)) &&
                stored.Select(s => s.Tool).SequenceEqual(group.Strokes.Select(s => s.Tool)));
            using (var file = new PdfDocument(new PdfWriter(handout)))
                PdfHandwritingPersistenceService.DrawHandoutObjects(Sheet(file), group, [], default);
            foreach (var name in new[]{path,merged,handout})
            {
                Check(name).GetAwaiter().GetResult();
                if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                    File.Copy(name,Path.Combine(folder,"marker-"+Path.GetFileName(name)),true);
            }
            Console.WriteLine("PASS MARKER PDFium editable, merged and handout, opaque and repeated highlighter over black, dark paper, pressure dot, pen and original opacity");
        }
        finally { temp.Delete(true); }
    }

    private static PdfPage Sheet(PdfDocument file)
    {
        var page = file.AddNewPage(new iText.Kernel.Geom.PageSize(200,120));
        var canvas = new PdfCanvas(page);
        canvas.SetFillColorRgb(0,0,0).Rectangle(50,5,14,110).Fill();
        canvas.SetFillColorRgb(.1f,.12f,.16f).Rectangle(96,5,84,110).Fill();
        canvas.SetFillColorRgb(1,1,1).Rectangle(125,5,12,110).Fill();
        return page;
    }

    private static async Task Check(string path)
    {
        var options = new RenderOptions { Dpi = 144, WithAnnotations = true, BackgroundColor = SKColors.White };
        await foreach (var bitmap in Conversion.ToImagesAsync(File.ReadAllBytes(path), [0], null, options, default))
        {
            using (bitmap)
            {
                TestAssert.True(bitmap.Width == 400 && bitmap.Height == 240);
                SKColor At(int x,int y) => bitmap.GetPixel(x * 2,y * 2);
                foreach (var y in new[] {20,40,60,100})
                {
                    var black = At(57,y);
                    TestAssert.True(black.Red < 15 && black.Green < 15 && black.Blue < 15,
                        $"Highlighter obscures black glyph at {y} on {Path.GetFileName(path)}: {black}");
                }
                var light = At(40,20);
                TestAssert.True(light.Red >= 245 && light.Blue is >= 118 and <= 141, $"Unexpected opacity {light}");
                TestAssert.True(At(40,60).Blue is >= 176 and <= 195, "The user's low opacity was not preserved.");
                TestAssert.True(At(130,40).Green > At(110,40).Green + 130, "Reverse text contrast lost.");
                TestAssert.True(At(57,80).Red >= 245 && At(57,80).Blue < 12, "Normal pen changed.");
                return;
            }
        }
        throw new InvalidDataException("Missing page");
    }
}
