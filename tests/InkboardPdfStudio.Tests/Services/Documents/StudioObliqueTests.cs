using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioObliqueTests
{
    public static void Run()
    {
        Selection();
        NativeLines();
        RotatedPaper();
        var failures = new List<string>();
        foreach (var angle in new[] { 5, -12, 24, -38, 45, 68, -119, 158 })
        {
            try
            {
                StudioRotationTests.Verify(angle);
                StudioRotationTests.Verify(angle, tinted:true);
                StudioRotationTests.Refuse(angle);
                if (angle is -12 or 24) StudioRotationTests.Verify(angle,jpeg:true);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ANGLE {angle} {ex.Message}");
                failures.Add($"{angle} {ex.Message}");
            }
        }
        TestAssert.True(failures.Count == 0, string.Join(" / ",failures));
        var (source, line) = Oriented(-24);
        var uncertain = new TextLine(line.Atoms.Select(a => a with { Confidence = .72 }).ToArray());
        var wrong = Oriented(-15).Line;
        foreach (var row in new[] { uncertain, wrong })
        {
            try { PdfScanTextEditor.Inspect(source,1,[row],[row],PdfStudioState.Empty,default); }
            catch (InvalidDataException) { continue; }
            throw new Exception("Uncertain or mismatched angle was accepted");
        }
    }

    internal static byte[] TurnPage(byte[] pdf, int angle)
    {
        using var bytes = new MemoryStream();
        using (var doc = new PdfDocument(new PdfReader(new MemoryStream(pdf)), new PdfWriter(bytes)))
            doc.GetPage(1).SetRotation(angle);
        return bytes.ToArray();
    }

    private static void RotatedPaper()
    {
        foreach (var angle in new[] { 90,180,270 })
        {
            var (page, heading) = Market(true,texture:true);
            var document = TurnPage(page,angle);
            var geometry = new PageCoordinates(0,0,780,318,angle);
            Point Place(Point pt) => geometry.FromPdf(pt.X,318-pt.Y);
            var row = heading.Map(Place);
            var plan = PdfScanTextEditor.Inspect(document,1,[row],[row],PdfStudioState.Empty,default);
            TestAssert.Equal(angle / 90,plan.Changes.Single().ImageQuarterTurns);
            TestAssert.True(Math.Abs(Math.IEEERemainder(plan.Box.Rotation-angle,360)) < .01);
            var output = PdfContentEditor.Apply(document, PdfStudioState.Empty with { ScanChanges = plan.Changes });
            byte[] Raster(byte[] bytes) => StudioSeparationTests.Raster(bytes,1,(int)geometry.Size.Width,
                (int)geometry.Size.Height).GetAwaiter().GetResult();
            var after = Raster(output);
            var clean = Raster(TurnPage(Market(false,texture:true).Pdf,angle));
            var original = Raster(document);
            int max = 0, protectedDiff = 0;
            for (int i=0; i<after.Length; i++)
            {
                int p = i/4;
                var visible = new Point(p%(int)geometry.Size.Width+.5,p/(int)geometry.Size.Width+.5);
                var pt = geometry.ToPdf(visible);
                if (pt.X is < 49 or > 600 || 318-pt.Y is < 42 or >= 130)
                    protectedDiff=Math.Max(protectedDiff,Math.Abs(after[i]-original[i]));
                max=Math.Max(max,Math.Abs(after[i]-clean[i]));
            }
            Console.WriteLine($"PAPER TURN {angle} restored max {max} protected {protectedDiff}");
            TestAssert.True(protectedDiff==0 && max<=3);
        }
    }

    internal static byte[] Native(double deg, int pageRotation = 0, bool mirror = false, bool skew = false)
    {
        using var buffer = new MemoryStream();
        using (var document = new PdfDocument(new PdfWriter(buffer)))
        {
            var page = document.AddNewPage(new iText.Kernel.Geom.PageSize(710,710));
            page.SetRotation(pageRotation);
            var face = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
            var ax = new TextAxes(deg);
            var cos = (float)ax.C;
            var sin = (float)ax.S;
            var sign = mirror ? -1 : 1;
            var scene = new PdfCanvas(page);
            scene.BeginText().SetFontAndSize(face, 34)
                .SetTextMatrix(cos * sign, -sin * sign, sin + (skew ? .25f : 0), cos,
                    355 - 125 * cos * sign, 355 + 125 * sin * sign)
                .ShowText(Heading).EndText();
            scene.SetLineWidth(2).MoveTo(146,78).LineTo(551,78).Stroke();
            scene.BeginText().SetFontAndSize(face, 19).MoveText(42,39).ShowText("KEEP").EndText();
        }
        return buffer.ToArray();
    }

    private static void NativeLines()
    {
        foreach (var (angle,pageTurn) in new[] { (90,0), (180,0), (-90,0), (-24,0), (0,90), (17,270) })
        {
            var pdf = Native(angle,pageTurn);
            var original = pdf.ToArray();
            var block = PdfEditBlocks.Read(pdf,1,PdfStudioState.Empty,[],default)
                .Single(b => b.TextBox?.Text == Heading);
            TestAssert.True(block.Editable,block.ReadOnlyReason ?? "Uneditable native text");
            var source = block.TextBox!;
            var turn = angle + pageTurn;
            TestAssert.True(Math.Abs(Math.IEEERemainder(turn-source.Rotation,360)) < .03, $"Native {source.Rotation}");
            var delta = source.Axes.Project(new Point(0,-88));
            var enlarged = source.Reframe(new(0,0,source.Width,Math.Max(52, source.Height)));
            var moved = enlarged with
            {
                Id = Guid.NewGuid().ToString("N"), Modified = true, Text = "TRADE FAIR",
                X = enlarged.X + delta.X, Y = enlarged.Y + delta.Y,
                Style = source.Style with { Underline = true, Foreground = Colors.DarkBlue }
            };
            var output = PdfContentEditor.Apply(pdf, PdfStudioState.Empty with { Boxes = [moved] });
            TestAssert.True(original.SequenceEqual(pdf));
            using var doc = new PdfDocument(new PdfReader(new MemoryStream(output)));
            var page = PdfPageAnalysis.Read(doc.GetPage(1), default);
            TestAssert.True(page.Lines.Count == 2 && page.Lines.Any(l=>l.Text == "KEEP") &&
                !page.Lines.Any(l=>l.Text == Heading),"Native text or neighbour mismatch");
            var line = page.Lines.Single(l => l.Text == moved.Text);
            var direction = line.Atoms.First().Quad.Direction;
            TestAssert.True(Math.Abs(Math.IEEERemainder(turn - Math.Atan2(direction.Y,direction.X)*180/Math.PI,360)) < .05);
            var first = line.Atoms.First();
            var baseline = first.Quad.TopLeft + page.Runs[first.Run].Ascent * (first.Quad.BottomLeft-first.Quad.TopLeft) / first.Quad.Height;
            TestAssert.True((baseline-moved.PagePoint(new Point(0,source.FirstBaseline!.Value))).Length < .2, "Native baseline");
            Sample($"native-{angle}-{pageTurn}", output);
            Console.WriteLine($"NATIVE {angle} page {pageTurn} replacement and unmodified neighbour verified");
        }
        foreach (var file in new[] { Native(0,mirror:true), Native(0,skew:true) })
        {
            var blocks = PdfEditBlocks.Read(file,1,PdfStudioState.Empty,[],default);
            TestAssert.True(blocks.Any(b=>b.TextBox?.Text == Heading && !b.Editable), "Mirrored or sheared text must remain locked");
        }
    }

    private static void Selection()
    {
        var narrow = Row("ABCDEFG", new Rect(300,300,70,48));
        foreach (var degrees in new[] { 23, 45, -119, 161 })
        {
            var rotate = new RotateTransform(degrees,335,324);
            var row = narrow.Map(rotate.Transform);
            var index = new PageTextIndex(new PageCoordinates(0,0,710,710,0),[row]);
            var first = row.Atoms[2].Quad.Center;
            var last = row.Atoms[4].Quad.Center;
            TestAssert.Equal("CDE",index.Select(1,first,last)?.Text);
            TestAssert.Equal("CDE",index.Select(1,last,first)?.Text);
            var q = row.Atoms[2].Quad;
            TestAssert.True(q.SharedFraction(q) > .99999 && q.SharedFraction(row.Atoms[3].Quad) < .001 &&
                Math.Abs(q.SharedFraction(q.Slice(.5,1.5)) - .5) < .0001);
            var block = new PdfEditBlock("a",1,row.Bounds,PdfBlockKind.Recognized,null) { SourceLines = [row] };
            TestAssert.True(block.Contains(first) && !block.Contains(row.Bounds.TopLeft));
        }
    }
}
