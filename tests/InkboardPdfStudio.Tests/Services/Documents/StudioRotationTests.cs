using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioRotationTests
{
    public static void Run()
    {
        foreach (var angle in new[] { 90, 180, -90 })
        {
            Verify(angle);
            Verify(angle, tinted: true);
            Refuse(angle);
            Refuse(angle, true);
        }
    }

    internal static void Verify(double angle, bool tinted = false, bool jpeg = false)
    {
        var (pdf, row) = Oriented(angle,tinted:tinted,jpeg:jpeg);
        var pristine = pdf.ToArray();
        var id = $"angle-{angle}" + (tinted ? "-tint" : jpeg ? "-jpeg" : "");
        Sample(id+"-before",pdf);
        var edit = PdfScanTextEditor.Inspect(pdf,1,[row],[row],PdfStudioState.Empty,default);
        var box = edit.Box;
        TestAssert.True(Math.Abs(Math.IEEERemainder(angle - box.Rotation,360)) < .1, $"Wrong angle {box.Rotation}");
        TestAssert.True(box.Width > 370 && box.Height < 75 && row.Bounds.IntersectsWith(box.Bounds));
        var delta = box.Axes.Project(new Point(0,-126));
        const string changed = "COAST ROAD";
        var moved = box with { X = box.X+delta.X, Y = box.Y+delta.Y, Text = changed, Modified = true };
        TestAssert.True((moved.PagePoint(new(0,0))-box.PagePoint(new(0,-126))).Length<.001);
        var output = PdfContentEditor.Apply(pdf, PdfStudioState.Empty with
        {
            ScanChanges = edit.Changes, Boxes = [moved]
        });
        TestAssert.True(pristine.SequenceEqual(pdf));
        Sample(id+"-after",output);
        using var document = new PdfDocument(new PdfReader(new MemoryStream(output)));
        var lines = PdfPageAnalysis.Read(document.GetPage(1),default).Lines;
        TestAssert.True(lines.Count == 1 && lines[0].Text == changed,
            "Unexpected text: " + string.Join(" | ",lines.Select(l=>l.Text)));
        var dir = lines[0].Atoms[0].Quad.Direction;
        var direction = Math.Atan2(dir.Y,dir.X)*180/Math.PI;
        TestAssert.True(Math.Abs(Math.IEEERemainder(angle-direction,360)) < .1, $"Printed at {direction}");
        TestAssert.True(moved.Bounds.IntersectsWith(lines[0].Bounds));
        byte[] Raster(byte[] content) => StudioSeparationTests.Raster(content,1,RotationPage,RotationPage).GetAwaiter().GetResult();
        var clean = Raster(Oriented(angle,false,tinted:tinted,jpeg:jpeg).Pdf);
        var original = Raster(pdf);
        var after = Raster(output);
        int worst=0, count=0, outside=0, printed=0, rule=0, changedOutside=0;
        long total=0;
        var mid = RotationPage / 2d;
        for (int y=0; y<RotationPage; y++)
        for (int x=0; x<RotationPage; x++)
        {
            var pt = new Point(x+.5,y+.5);
            var local = box.Axes.Align(new Vector(pt.X-mid,pt.Y-mid));
            var index=(y*RotationPage+x)*4;
            if (local.Y < -75)
            {
                if (after[index] < 128 && moved.Bounds.Contains(pt)) printed++;
                else if (after[index] < 128) outside++;
                continue;
            }
            for (int c=0; c<3; c++)
            {
                int i=index+c;
                var err=Math.Abs(after[i]-clean[i]);
                if (Math.Abs(local.X)>236 || local.Y is < -38 or > 34)
                {
                    outside=Math.Max(outside, Math.Abs(original[i]-after[i]));
                    if (original[i]!=after[i])
                    {
                        changedOutside++;
                        TestAssert.True(jpeg && original[i] >= 248, "A protected non-white pixel was changed");
                    }
                    if (local.Y is >= 39 and <= 48) rule=Math.Max(rule, Math.Abs(original[i]-after[i]));
                }
                worst=Math.Max(worst,err);
                if (Math.Abs(original[i]-clean[i])<35) continue;
                total+=err; count++;
            }
        }
        Console.WriteLine($"ROTATION {id} measured {direction:F3} samples {count} avg {total/(double)count:F3} max {worst} protected {outside} changed {changedOutside} rule {rule} new {printed}");
        TestAssert.True(count>6500 && printed>1900 && rule==0 &&
            // A DCT round trip can shift white background by a single
            // channel level. No such tolerance for line art or lossless pages.
            outside <= (jpeg ? 1 : 0) && changedOutside <= (jpeg ? 32 : 0) && worst <= (jpeg ? 28 : 4) &&
            total < count*(jpeg?4:1.2), "Only print may move, and the original area must match the empty page");
    }

    internal static void Refuse(double angle, bool divider = false)
    {
        var (pdf,row) = Oriented(angle, cross:!divider, divider:divider);
        try { PdfScanTextEditor.Inspect(pdf,1,[row],[row],PdfStudioState.Empty,default); }
        catch (InvalidDataException) { return; }
        throw new Exception(divider ? "Mistook a divider for a printed I" : "A handwritten stroke crossed rotated text");
    }
}
