using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using Point = System.Windows.Point;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioDiagramTests
{
    internal static void MakeLesson(string file)
    {
        using var doc = new PdfDocument(new PdfWriter(file));
        var font = PdfFontFactory.CreateFont();
        for (var i = 0; i < 2; i++)
        {
            var page = doc.AddNewPage(new PageSize(680, 500));
            page.SetCropBox(new Rectangle(22, 33, 620, 414));
            if (i == 1) page.SetRotation(270);
            var s = PageCoordinates.FromPage(page);
            var canvas = new PdfCanvas(page);
            var zero = s.ToPdf(new Point(0,0));
            var across = s.ToPdf(new Point(1,0)) - zero;
            var up = s.ToPdf(new Point(0,-1)) - zero;
            void Label(string text, double x, double y, int pixels)
            {
                var p = s.ToPdf(new Point(x,y));
                canvas.BeginText().SetFontAndSize(font,pixels).SetFillColorRgb(.07f,.2f,.36f);
                canvas.SetTextMatrix((float)across.X,(float)across.Y,(float)up.X,(float)up.Y,(float)p.X,(float)p.Y);
                canvas.ShowText(text).EndText();
            }
            void Region(double x,double y,double w,double h)
            {
                var a = s.ToPdf(new Point(x,y));
                var b = s.ToPdf(new Point(x+w,y+h));
                canvas.SetFillColorRgb(.83f,.92f,.96f).Rectangle(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),
                    Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y)).Fill();
            }
            Label(i == 0 ? "Logic gates" : "Signal timing", 38, 50, 24);
            if (i == 0)
            {
                // A gate drawn with paths. No selectable text in the test area.
                canvas.SetStrokeColorRgb(.06f,.28f,.48f).SetLineWidth(3);
                canvas.MoveTo(69,252).LineTo(191,252).MoveTo(69,209).LineTo(191,209);
                canvas.MoveTo(326,231).LineTo(545,231).Stroke();
                canvas.SetFillColorRgb(.05f,.38f,.55f).MoveTo(176,175).LineTo(245,175)
                    .CurveTo(347,175,347,289,245,289).LineTo(176,289).ClosePathFillStroke();
                Label("A",32,201,18);
                Label("B",32,244,18);
                Label("Q",533,222,18);
            }
            else
            {
                Region(64, 180, 260, 66);
                Label("T = 1 / f", 84, 222, 27);
                Label("f  =  frequency", 64, 334, 15);
            }
        }
    }

    internal static void Run()
    {
        var size = new Size(640,400);
        var bounds = new Rect(200,100,100,80);
        var mask = RecallMask.Box(bounds,size)!;
        TestAssert.True(mask.IsArea && !mask.Uncertain && mask.Bands.Count==1);
        TestAssert.True(mask.Bands[0].TopLeft==new Point(200d/640,100d/400));
        TestAssert.True(mask.Bands[0].BottomRight==new Point(300d/640,180d/400));
        var row = new ReviewItem(2, ReviewKind.Mark, "矩形框", "查看框内图文", mask.Focus)
            { Mask = mask, Quads = [TextQuad.FromRect(bounds)] };
        TestAssert.True(RecallSet.Eligible(row) && row.Quote.Length==0);
        foreach (var invalid in new[] { row with { External=true }, row with { Partial=true },
            row with { Mask=null }, row with { Quads=[] }, row with { Kind=ReviewKind.Ink } })
            TestAssert.True(!RecallSet.Eligible(invalid));
        foreach (var r in new[] { Rect.Empty, new Rect(0,0,4,21), new Rect(18,19,44,0),
            new Rect(629,0,20,30), new Rect(-4,28,41,18), new Rect(double.NaN,12,55,34) })
            TestAssert.True(RecallMask.Box(r,size)==null);
        TestAssert.True(RecallMask.Box(bounds,new Size(0,0))==null);
        TestAssert.True(RecallMask.Box(new Rect(0,0,640,400),size)!.Bands.Single().BottomRight==new Point(1,1));

        // Same center, different dimensions. A stale bookmark cannot transfer.
        var other = new Rect(190,95,120,90);
        var changed = row with { Mask=RecallMask.Box(other,size), Quads=[TextQuad.FromRect(other)] };
        var saved = new ReviewAgain();
        var strokes = new Dictionary<int, InkboardPdfStudio.Editor.Ink.HandwritingPageState>();
        var index = ReviewAgainIndex.Build(saved,[row],strokes,default);
        index.Set(row,true);
        TestAssert.True(!ReviewAgainIndex.Build(saved,[changed],strokes,default).Contains(changed));
        TestAssert.True(ReviewAgainIndex.Build(saved,[row],strokes,default).Contains(row));
        var batch = new ReviewBatch(1,[row],strokes);
        TestAssert.True(batch.Reconcile([changed],strokes,default)==null);
        TestAssert.True(batch.Reconcile([row],strokes,default)!=null);
        Console.WriteLine("PASS DIAGRAM rectangle bounds, origin, eligibility, stale batch and bookmarks after resize");
    }
}
