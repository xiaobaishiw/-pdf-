using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using Colors = System.Windows.Media.Colors;
using Rectangle = iText.Kernel.Geom.Rectangle;
using PageSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioInkSpaceTests
{
    private static void Sample(string path, string name)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.Copy(path, Path.Combine(folder, "inkspace-" + name + ".pdf"), true);
    }

    private static void CheckPoints(string path, HandwritingDocumentState state)
    {
        // View points are always (48,62) and (168,62). The page origin is
        // (47,62) with visible size 390 x 300 on the first four sheets.
        int[][] expected = [[95,300,215,300], [109,110,109,230], [389,124,269,124],
            [375,314,375,194], [472,62,352,62]];
        using var pdf = new PdfDocument(new PdfReader(path));
        for (var i = 0; i < 5; i++)
        {
            var page = pdf.GetPage(i + 1);
            var rows = page.GetAnnotations().Where(a => PdfMarkupWriter.Owned(a, PdfMarkupWriter.InkPrefix)).ToArray();
            TestAssert.Equal(state.Pages[i].Strokes.Count, rows.Length);
            var list = rows[0].GetPdfObject().GetAsArray(PdfName.InkList).GetAsArray(0);
            for (int n = 0; n < 4; n++)
                TestAssert.True(Math.Abs(list.GetAsNumber(n).DoubleValue() - expected[i][n]) < .01,
                    $"PDF ink space page {i+1} #{n}, expected {expected[i][n]}, got {list.GetAsNumber(n)}");
        }
    }

    private static void Migration(string path, string old, string copy)
    {
        var writer = new PdfHandwritingPersistenceService();
        var data = new byte[4 * 1024 * 1024];
        new Random(63).NextBytes(data);
        var key = new PdfName("TestResource");
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var page = pdf.AddNewPage(new PageSize(520,420));
            page.SetCropBox(new Rectangle(47,62,390,300));
            page.SetRotation(180);
            var resource = new PdfStream(data);
            resource.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
            resource.MakeIndirect(pdf);
            page.GetPdfObject().Put(key,resource);
            pdf.AddNewPage();
        }
        static Stroke Line(int y) => new(new StylusPointCollection { new StylusPoint(48,y), new StylusPoint(168,y) });
        var first = new StrokeCollection { Line(62) };
        var initial = new HandwritingDocumentState(path, [InkSnapshotCache.Capture(first, 1, 390, 300)]);
        writer.SaveEditableState(path, initial);
        using (var pdf = new PdfDocument(new PdfReader(path), new PdfWriter(old)))
        {
            var ink = pdf.GetPage(1).GetAnnotations().Single();
            var obj = ink.GetPdfObject();
            obj.Remove(new PdfName("InkboardInkSpace"));
            // Encode the original MediaBox mapping, which also reflected Y on a 180 degree sheet.
            obj.Put(PdfName.InkList, new PdfArray { new PdfArray(new double[] { 456,333.2,296,333.2 }) });
            obj.Put(PdfName.Rect, new PdfArray(new double[] { 293,330.2,459,336.2 }));
        }
        var source = File.ReadAllBytes(old);
        var revision = new PdfFileRevision(source);
        var opened = writer.LoadEditableState(old) with { FileRevision = revision };
        PdfHandwritingPersistenceService.RecordOpened(revision, opened);
        TestAssert.True(revision.Current.Base != null);
        writer.SaveEditableState(old, opened);
        TestAssert.True(FileContent.Matches(old, source));

        void Corrected(string path, bool appended, int count)
        {
            using var pdf = new PdfDocument(new PdfReader(path));
            var page = pdf.GetPage(1);
            var ink = page.GetAnnotations().Single();
            var xy = ink.GetPdfObject().GetAsArray(PdfName.InkList).GetAsArray(0);
            TestAssert.True(PdfMarkupWriter.Owned(ink, PdfMarkupWriter.InkPrefix) &&
                Math.Abs(xy.GetAsNumber(0).DoubleValue() - 389) < .01 &&
                Math.Abs(xy.GetAsNumber(1).DoubleValue() - 124) < .01 &&
                Math.Abs(xy.GetAsNumber(2).DoubleValue() - 269) < .01 &&
                Math.Abs(xy.GetAsNumber(3).DoubleValue() - 124) < .01);
            TestAssert.True(data.AsSpan().SequenceEqual(page.GetPdfObject().GetAsStream(key).GetBytes()));
            TestAssert.True(pdf.GetTrailer().ContainsKey(PdfName.Prev) == appended);
            TestAssert.Equal(count, pdf.GetPage(2).GetAnnotations().Count);
        }
        PdfHandwritingPersistenceService.ExportSearchable(old, copy, opened, new Dictionary<int,TextLine[]>(),default);
        Corrected(copy,false,0);
        TestAssert.True(FileContent.Matches(old,source));
        var second = new StrokeCollection { Line(90) };
        HandwritingDocumentState State() => opened with
        {
            Pages = [opened.Pages.Single(),InkSnapshotCache.Capture(second, 2, 595, 842)]
        };
        writer.SaveEditableState(old,State());
        Corrected(old,false,1);
        var baseline = File.ReadAllBytes(old);
        second.Add(Line(123));
        writer.SaveEditableState(old,State());
        Corrected(old,true,2);
        TestAssert.True(File.ReadAllBytes(old).AsSpan().StartsWith(baseline));
        Console.WriteLine("PASS INKSPACE old crop+180 untouched on no-op, repaired in search-copy path and after new pen input, then bounded incremental save");
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-inkspace-");
        var path = Path.Combine(temp.FullName, "editable.pdf");
        var flat = Path.Combine(temp.FullName, "flattened.pdf");
        var hand = Path.Combine(temp.FullName, "handout.pdf");
        var writer = new PdfHandwritingPersistenceService();
        try
        {
            var states = new List<HandwritingPageState>();
            using (var doc = new PdfDocument(new PdfWriter(path)))
            using (var lift = new PdfDocument(new PdfWriter(hand)))
            {
                for (int i = 0; i < 5; i++)
                {
                    var page = doc.AddNewPage(new PageSize(520,420));
                    if (i < 4) page.SetCropBox(new Rectangle(47,62,390,300));
                    page.SetRotation(i == 4 ? 180 : i * 90);
                    new PdfCanvas(page).ConcatMatrix(1,0,0,1,14,-12);
                    var w = i == 4 ? 520 : i % 2 == 0 ? 390 : 300;
                    var h = i == 4 ? 420 : i % 2 == 0 ? 300 : 390;
                    var n = i + 1;
                    var line = new HandwritingStroke(n, EditorToolKind.Pen, Colors.Blue, 14, 1, false,
                        [new(96,124,.8), new(336,124,.8)]);
                    var curve = new HandwritingStroke(n, EditorToolKind.Pen, Colors.DarkGreen, 17, 1, true,
                        [new(114,322,.3), new(192,246,.6), new(336,292,.9)]);
                    var gold = new HandwritingStroke(n, EditorToolKind.Highlighter, Colors.Gold, 16, .3, true,
                        [new(104,456,.3), new(336,456,.65)]);
                    var state = new HandwritingPageState(n,[line,curve,gold],2*w,2*h);
                    states.Add(state);
                    var sheet = lift.AddNewPage(new PageSize(w,h));
                    PdfHandwritingPersistenceService.DrawHandoutObjects(sheet,state,[],default);
                }
            }

            Sample(path,"source");
            var initial = new HandwritingDocumentState(path, states);
            writer.SaveEditableState(path, initial);
            File.Copy(path,flat);
            writer.MergeIntoPdf(flat, writer.LoadEditableState(flat));
            Sample(path,"editable");
            Sample(flat,"merged");
            Sample(hand,"handout");
            CheckPoints(path,initial);
            var restored = writer.LoadEditableState(path);
            TestAssert.True(restored.Pages.Count == 5 && restored.Pages.All(p => p.Strokes.Count == 3));
            var added = initial with { Pages = states.Select(p => p with { Strokes = [..p.Strokes, p.Strokes[0]] }).ToArray() };
            writer.SaveEditableState(path, added);
            CheckPoints(path, added);
            writer.SaveEditableState(path, initial);
            CheckPoints(path, initial);
            Sample(path,"again");
            var migration = Path.Combine(temp.FullName,"old.pdf");
            try { Migration(path, migration, flat); }
            finally { File.Delete(migration); }
            Console.WriteLine("PASS INKSPACE four crop rotations and uncropped half-turn, pen, pressure, highlighter, merge, handout and round trip");
        }
        finally
        {
            foreach (var file in new[] { path,flat,hand }) File.Delete(file);
            temp.Delete();
        }
    }
}
