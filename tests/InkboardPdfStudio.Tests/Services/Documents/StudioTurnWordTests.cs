using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioTurnWordTests
{
    public static void Run()
    {
        var failures = new List<string>();
        foreach (var turn in new[] { 90, -90, 180, 24, -38, 45, -119 })
        {
            foreach (var second in new[] { false, true })
            {
                try { Verify(turn,second); }
                catch (Exception error)
                {
                    Console.WriteLine($"TURN WORD {turn} {second} {error}");
                    failures.Add($"{turn} {(second ? "last" : "first")} {error.Message}");
                }
            }
            void Refuse((byte[] Pdf,TextLine Line) page, int length)
            {
                try
                {
                    var part = ScanTextFragment.Create(page.Line,page.Line.Atoms.Take(length).ToArray());
                    PdfScanTextEditor.Inspect(page.Pdf,1,[page.Line],[page.Line],PdfStudioState.Empty,default,part);
                }
                catch (InvalidDataException) { return; }
                failures.Add($"{turn} should have blocked unsafe cut {length}");
            }
            Refuse(Oriented(turn,cross:true),6);
            Refuse(Oriented(turn),4);
        }
        TestAssert.True(failures.Count==0,string.Join(" / ",failures));
        foreach (int direction in new[] { -1, 1 })
        {
            foreach (var jpeg in new[] { false, true })
            {
                PackedRows(direction, false, jpeg);
                PackedRows(direction, true, jpeg);
            }
        }
    }

    private static void PackedRows(int direction, bool crossed, bool jpeg)
    {
        // The detector's two rows overlap by 45% of their height. Their
        // actual print has a small band of unprinted stock in between.
        var title = Type("NORTH",32);
        var next = Type("GREEN",32);
        var y = 105;
        var gap = 33 * direction;
        var origin = new Point(84,y - title.Baseline + 11);
        const int w = 436, h = 204;
        byte[] Create(bool print) => Page(w,h,dc =>
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));
            if (print) dc.DrawText(title,origin);
            dc.DrawText(next,origin + new Vector(0,gap));
            dc.DrawText(Type("WEST",32),new Point(222, origin.Y));
            dc.DrawLine(new Pen(Brushes.Blue,3), new Point(235,65),new Point(264,152));
            if (crossed) dc.DrawLine(new Pen(Brushes.MidnightBlue,2),new Point(107,100),new Point(127,y+gap));
        }, jpeg);
        var a = Row("NORTH",new Rect(84,y-30,title.Width,60));
        var b = Row(" WEST",new Rect(84+title.Width,y-30,222+Type("WEST",32).Width-84-title.Width,60));
        var full = new TextLine([..a.Atoms,..b.Atoms]);
        var neighbour = Row("GREEN",new Rect(84,y+gap-30,next.Width,60));
        var selection = ScanTextFragment.Create(full,a.Atoms)!;
        var pdf = Create(true);
        PdfScanTextEditor.Candidate isolated;
        try { isolated = PdfScanTextEditor.Inspect(pdf,1,[full],[full,neighbour],PdfStudioState.Empty,default,selection); }
        catch (InvalidDataException) when (crossed) { return; }
        TestAssert.True(!crossed, "An independent stroke crossed the sampling boundary");
        TestAssert.Equal("NORTH",isolated.Box.Text);
        var output = PdfContentEditor.Apply(pdf,PdfStudioState.Empty with { ScanChanges = isolated.Changes });
        byte[] Pixels(byte[] bytes) => StudioSeparationTests.Raster(bytes,1,w,h).GetAwaiter().GetResult();
        var final = Pixels(output);
        var blank = Pixels(Create(false));
        if (!jpeg)
        {
            TestAssert.True(final.SequenceEqual(blank), "The selected strip should exactly match the page without NORTH");
            Console.WriteLine($"TIGHT ROW {direction} exact clean image and neighbour");
            return;
        }
        // JPEG blocks along the word can change even when rendering the
        // blank control. Compare the protected print with the source itself.
        var source = Pixels(pdf);
        int retained = 0, maxResidual = 0, maxProtected = 0, erased = 0, maxInk = 0;
        for (int row = 0; row < h; row++)
        for (int column = 0; column < w; column++)
        {
            var i = (row*w + column)*4;
            var onSelection = Math.Abs(row-y) <= 15 && column is >= 80 and < 204;
            if (!onSelection && source[i]<200) retained++;
            if (onSelection && source[i]<115) erased++;
            for (int c = 0; c < 3; c++)
            {
                if (!onSelection && (source[i] < 200 || column>=212 || Math.Abs(row-y)>18 && (row-y)*direction>0))
                {
                    var delta = Math.Abs(source[i+c]-final[i+c]);
                    maxProtected = Math.Max(maxProtected,delta);
                    if (source[i]<200) maxInk = Math.Max(maxInk,delta);
                }
                if (onSelection)
                    maxResidual = Math.Max(maxResidual,Math.Abs(blank[i+c]-final[i+c]));
            }
        }
        Console.WriteLine($"TIGHT JPEG {direction} cleared {erased} residual {maxResidual} retained {retained} outside {maxProtected} ink {maxInk}");
        Sample("dense-source"+direction, pdf);
        Sample("dense-final"+direction, output);
        TestAssert.True(retained>500 && erased>500 && maxResidual<=12 && maxProtected<=4);
        TestAssert.Equal(0,maxInk);
    }

    private static void Verify(int turn, bool second)
    {
        var (pdf,line) = Oriented(turn,tinted:true);
        var pristine = pdf.ToArray();
        var part = ScanTextFragment.Create(line,line.Atoms.Skip(second?7:0).Take(6).ToArray())!;
        var candidate = PdfScanTextEditor.Inspect(pdf,1,[line],[line],PdfStudioState.Empty,default,part);
        var box = candidate.Box;
        TestAssert.Equal(second ? "MARKET" : "SPRING", box.Text);
        TestAssert.True(Math.Abs(Math.IEEERemainder(box.Rotation-turn,360)) < .01);
        var patch = candidate.Changes.First();
        var protectedInk = patch.Fragment!.ProtectedInk;
        TestAssert.True(protectedInk.Length > 0 && patch.Includes(part.Selected.Atoms[2].Quad.Center));
        TestAssert.True(!patch.Includes(part.Remaining().Single().Atoms[2].Quad.Center));
        var delta = box.Axes.Project(new Point(0,-120));
        var moved = box with { Text = "EAST", X = box.X + delta.X, Y = box.Y + delta.Y, Modified=true };
        var after = PdfContentEditor.Apply(pdf,PdfStudioState.Empty with { ScanChanges = candidate.Changes, Boxes = [moved] });
        TestAssert.True(pristine.SequenceEqual(pdf));
        using (var doc = new PdfDocument(new PdfReader(new MemoryStream(after))))
        {
            var analysis=PdfPageAnalysis.Read(doc.GetPage(1),default);
            TestAssert.Equal("EAST",analysis.Lines.Single().Text);
        }
        byte[] Raster(byte[] bytes) => StudioSeparationTests.Raster(bytes,1,RotationPage,RotationPage).GetAwaiter().GetResult();
        var source = Raster(pdf);
        var empty = Raster(Oriented(turn,false,tinted:true).Pdf);
        var result = Raster(after);
        var mid = RotationPage*.5;
        var split = (Type("SPRING",48).Width - Type("MARKET",48).Width) / 2;
        int worst=0, selected=0, retained=0, outside=0;
        for (int y=0; y<RotationPage; y++)
        for (int x=0; x<RotationPage; x++)
        {
            var local = box.Axes.Align(new Vector(x+.5-mid,y+.5-mid));
            if (local.Y < -65) continue;
            int i=(y*RotationPage+x)*4;
            var onWord = (local.X >= split)==second && local.Y <= 32 && Math.Abs(local.X)<235;
            if (Math.Abs(source[i]-empty[i])>75)
            {
                if (onWord) selected++;
                else retained++;
            }
            for (int k=i;k<i+3;k++)
            {
                if (onWord) worst=Math.Max(worst, Math.Abs(result[k]-empty[k]));
                else if (result[k]!=source[k]) outside++;
            }
        }
        Console.WriteLine($"TURN WORD {turn} {box.Text} selected {selected} neighbour {retained} max {worst} changed outside {outside}");
        TestAssert.True(selected>950 && retained>950 && worst<=4 && outside==0,
            "Unexpected ink or a changed neighbour or border");
        if (turn is 90 or 24 && second) Sample($"word-{turn}-after",after);
    }
}
