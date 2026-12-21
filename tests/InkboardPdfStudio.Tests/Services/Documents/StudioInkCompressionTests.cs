using System.IO;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;
using iText.Kernel.Geom;
using Path = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioInkCompressionTests
{
    public static void Run()
    {
        var input = new byte[1_400_000];
        for (var i = 0; i < input.Length; i++) input[i] = (byte)(i % 13);
        var fresh = new PdfStream(input);
        TestAssert.True(!PdfInkCompression.Pack(new PdfStream(new byte[400])));
        var tagged = new PdfStream(input);
        tagged.Put(PdfName.Filter, PdfName.DCTDecode);
        TestAssert.True(!PdfInkCompression.Pack(tagged) && input.SequenceEqual(tagged.GetBytes(false)));
        var cancelled = false;
        try { PdfInkCompression.Pack(fresh, token: new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        TestAssert.True(cancelled && input.SequenceEqual(fresh.GetBytes(false)));
        TestAssert.True(PdfInkCompression.Pack(fresh) && !PdfInkCompression.Pack(fresh));
        using var bytes = new MemoryStream();
        using (var pdf = new PdfDocument(new PdfWriter(bytes)))
        {
            pdf.AddNewPage();
            fresh.MakeIndirect(pdf);
            pdf.GetCatalog().GetPdfObject().Put(new PdfName("TestStream"), fresh);
        }
        using (var read = new PdfDocument(new PdfReader(new MemoryStream(bytes.ToArray()))))
        {
            var saved = read.GetCatalog().GetPdfObject().GetAsStream(new PdfName("TestStream"));
            TestAssert.True(input.SequenceEqual(saved.GetBytes()) && saved.GetBytes(false).Length < input.Length / 16);
        }

        var temp = Directory.CreateTempSubdirectory("inkboard-pressure-");
        try
        {
            var path = Path.Combine(temp.FullName, "paper.pdf");
            using (var file = new PdfDocument(new PdfWriter(path))) file.AddNewPage(new PageSize(580, 800));
            var art = Synthetic();
            var expected = new HandwritingDocumentState(path, [art]);
            var storage = new PdfHandwritingPersistenceService();
            storage.SaveEditableState(path, expected);
            var restored = storage.LoadEditableState(path).Pages.Single();
            TestAssert.Equal(74, restored.Strokes.Count);
            for (var i = 0; i < art.Strokes.Count; i++)
            {
                var a = art.Strokes[i];
                var b = restored.Strokes[i];
                TestAssert.True(a.Points.SequenceEqual(b.Points) && a.Tool == b.Tool && a.SmoothLines == b.SmoothLines &&
                    a.Color == b.Color && a.Thickness == b.Thickness && a.Opacity == b.Opacity);
            }
            int large;
            using (var read = new PdfDocument(new PdfReader(path)))
            {
                var annotations = read.GetPage(1).GetAnnotations();
                TestAssert.Equal(74, annotations.Count);
                var paths = annotations.Select(a => a.GetPdfObject().GetAsDictionary(PdfName.AP).GetAsStream(PdfName.N)).ToList();
                large = paths.Count(a => a.GetBytes().Length > 8192 && a.GetBytes(false).Length < a.GetBytes().Length);
                TestAssert.True(large > 15 && paths.All(a => a.GetBytes().Length > 0));
            }
            var drawn = Path.Combine(temp.FullName, "handout.pdf");
            using (var pdf = new PdfDocument(new PdfWriter(drawn)))
            {
                var page = pdf.AddNewPage(new PageSize(580, 800));
                PdfHandwritingPersistenceService.DrawHandoutObjects(page, art, [], default);
                TestAssert.True(page.GetLastContentStream().ContainsKey(PdfName.Filter));
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            {
                File.Copy(path, Path.Combine(folder, "pressure-annotations.pdf"), true);
                File.Copy(drawn, Path.Combine(folder, "pressure-drawing.pdf"), true);
            }
            Console.WriteLine($"PASS INK 74 strokes, 2962 samples, roundtrip appearance streams, {large} large compressed, cancellation, existing filters and exact bytes");
        }
        finally { temp.Delete(true); }
    }

    internal static HandwritingPageState Synthetic()
    {
        var strokes = new List<HandwritingStroke>();
        void Add(double width, bool smooth, IEnumerable<HandwritingPoint> points, bool highlighter = false)
        {
            strokes.Add(new(1, highlighter ? EditorToolKind.Highlighter : EditorToolKind.Pen,
                highlighter ? Colors.Gold : Colors.MidnightBlue, width, highlighter ? .5 : .88, smooth, points.ToArray()));
        }
        foreach (var (y, size) in new[]{(42, .48),(100, 1.1),(158, 2.0),(216, 4.0),(276, 6.0),(335, 8.0)})
        {
            var a = Enumerable.Range(0,140).Select(i => new HandwritingPoint(35 + 3.62 * i,
                y + 18 * Math.Sin(i * .34), .5 + .5 * Math.Sin(i * .13)));
            Add(size, true, a);
        }
        Add(2.6, false, Enumerable.Range(0,40).Select(i => new HandwritingPoint(38 + 12*i,385 + 28*(i%2), .1 + .9*(i%2))));
        Add(2, true, [new(42,449,.15),new(42,449,.9),new(120,452,.4),new(120,452,.8),new(165,485,1.0),new(175,449,0.0)]);
        Add(2, true, [new(200,445,1),new(208,445,.2),new(302,449,.8),new(207,450,.1),new(205,453,.8)]);
        Add(1.1, true, [new(395,468,1),new(395,468,.5)]);
        Add(6.5, false, [new(440,468,.8)]);
        Add(7.2, true, [new(462,460,.8),new(462.1,460,.2),new(462.2,460,.6),new(527,458,.1)]);
        for (var k=0;k<6;k++)
        {
            Add(2+k*.6,true,Enumerable.Range(0,228).Select(i=>new HandwritingPoint(
                72+k*83+28*Math.Sin(.07*i),560+33*Math.Sin(.14*i), .48+.42*Math.Cos(.1*i))));
        }
        Add(13,true, Enumerable.Range(0,36).Select(i=>new HandwritingPoint(30+i*14,624+5*Math.Cos(.25*i),.17+.72*Math.Sin(.3*i))),true);
        var random=new Random(291);
        for(var k=0;k<55;k++)
        {
            double x=26+(k%11)*48, y=663+(k/11)*26;
            Add(1.5+(k%4)*.5,k%3!=0, Enumerable.Range(0,12).Select(i=>new HandwritingPoint(x+i*2+random.NextDouble()*6,y+random.NextDouble()*19,random.NextDouble())));
        }
        return new(1, strokes, 580, 800);
    }
}
