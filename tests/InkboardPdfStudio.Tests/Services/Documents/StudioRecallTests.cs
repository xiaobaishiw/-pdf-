using System.Windows;
using System.IO;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioRecallTests
{
    private static void CheckSizeEvents()
    {
        var file = Path.Combine(Path.GetTempPath(), "fit-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            StudioTextTests.CreateDocument(file);
            var editor = StudioReopenTests.Create(new());
            editor.OpenDocument(file);
            editor.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            var portrait = new Size(editor.CurrentPageLayoutWidth, editor.CurrentPageLayoutHeight);
            editor.SelectPage(2);
            editor.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            var wide = new Size(editor.CurrentPageLayoutWidth, editor.CurrentPageLayoutHeight);
            TestAssert.True(portrait.Width < portrait.Height && wide.Width > wide.Height);
            var notified = new List<Size>();
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(EditorViewModel.CurrentPageLayoutWidth) or nameof(EditorViewModel.CurrentPageLayoutHeight))
                    notified.Add(new(editor.CurrentPageLayoutWidth, editor.CurrentPageLayoutHeight));
            };
            for (var i = 0; i < 4; i++)
            {
                editor.SelectPage(i % 2 + 1);
                editor.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
                var size = i % 2 == 0 ? portrait : wide;
                TestAssert.True(notified.Count >= 2 && notified.All(value => value == size), "Inconsistent page width and height");
                notified.Clear();
            }
            Console.WriteLine("PASS FIT mixed portrait and wide, both dimensions valid at every notification");
        }
        finally { File.Delete(file); }
    }

    internal static void Run()
    {
        CheckSizeEvents();
        var count = 0;
        var page = new PageCoordinates(15, 28, 610, 790, 90, 1.8);
        foreach (var angle in new[] { -170, -90, -25, 0, 9, 45, 90, 136, 180 })
        foreach (var origin in new[] { TextOrigin.Native, TextOrigin.Recognized, TextOrigin.EmbeddedOcr, TextOrigin.TextBox })
        {
            var t = angle * Math.PI / 180;
            var axis = new Vector(Math.Cos(t), Math.Sin(t));
            var down = new Vector(-axis.Y, axis.X);
            Point P(double x, double y) => new Point(300, 277) + axis * x + down * y;
            TextQuad Box(double x, double y, double w = 10, double h = 17) =>
                new(P(x,y), P(x+w,y), P(x,y+h), P(x+w,y+h));
            TextAtom Letter(string text, double x, double y = 0, double h = 17) => new(text, Box(x,y,10,h), origin);
            var a = new TextLine([Letter("题",0),Letter("A",11,-1,19),Letter("B",22),Letter("答",33),Letter("案",44)]);
            var b = new TextLine([Letter("週",11,27),Letter("期",22,27)]);
            var excluded = new TextLine([Letter("秘",11,54)]) { Excluded = true };
            var index = new PageTextIndex(page, [a,b,excluded]);
            var selected = new[] { Box(10,0,22), Box(11,27,21), Box(11,54) };
            var range = index.MarkedRange(4, selected, default)!;
            TestAssert.True(range.PageNumber == 4 && range.Atoms.Count == 4 &&
                index.MarkedText(selected, default) == range.Text && !range.Text.Contains("秘"));
            var mask = RecallMask.From(range, page.Size)!;
            TestAssert.True(mask.Bands.Count == 2 && !mask.Uncertain, $"wrong band count at {angle}");
            Point Local(Point q) => new(q.X * page.Size.Width, q.Y * page.Size.Height);
            var areas = mask.Bands.Select(band => band.Map(Local)).ToArray();
            foreach (var atom in range.Atoms)
            {
                var q = atom.Quad;
                TestAssert.True(areas.Count(band => band.Contains(q.TopLeft) && band.Contains(q.TopRight) &&
                    band.Contains(q.BottomLeft) && band.Contains(q.BottomRight)) == 1, $"leak at {angle}");
            }
            foreach (var outside in new[] { P(5,8), P(38,8), P(20,22), P(16,63), P(68,20) })
                TestAssert.True(!areas.Any(area => area.Contains(outside)), $"wrong neighbour at {angle}");
            var hint = range with { Atoms = [new("A", Box(3,1), TextOrigin.Recognized, .3)] };
            TestAssert.True(RecallMask.From(hint, page.Size)!.Uncertain);
            TestAssert.True(RecallMask.From(hint with { Atoms = [hint.Atoms[0] with { Corrected = true }] }, page.Size)!.Uncertain == false);
            TestAssert.True(RecallMask.From(range with { Atoms = [new("x", default, origin)] }, page.Size) == null);
            TestAssert.True(RecallMask.From(range with { Text = "  " }, page.Size) == null);
            TestAssert.True(RecallMask.From(range with { Atoms = Enumerable.Repeat(a.Atoms[0], 513).ToArray() }, page.Size) == null);

            var columns = range with { Atoms = [Letter("甲", 0), Letter("乙", 11), Letter("丙", 120), Letter("丁", 131)] };
            var gapMask = RecallMask.From(columns, page.Size)!;
            TestAssert.True(gapMask.Bands.Count == 2 && !gapMask.Bands.Any(band => band.Map(Local).Contains(P(68, 5))));
            TestAssert.True(mask.SameAs(RecallMask.From(range, page.Size)) && !mask.SameAs(gapMask));
            TestAssert.True(RecallMask.From(range with { Atoms = [Letter("小", 1, h: .001)] }, page.Size) == null);
            TestAssert.True(RecallMask.From(range with { Atoms = [Letter("远", 1, 5090)] }, page.Size) == null);
            TestAssert.True(RecallMask.From(range, new Size(0, 800)) == null);
            TestAssert.True(RecallMask.From(range with { Atoms = Enumerable.Range(0, 65)
                .Select(i => Letter("w", i % 2 == 0 ? 0 : 120)).ToArray() }, page.Size) == null);

            var mark = new ReviewItem(4, ReviewKind.Mark, "高亮", "", new Point(.5,.5)) { Mask = mask, Quote = range.Text };
            var pen = mark with { Kind = ReviewKind.Ink, Highlighter = true, PageNumber = 8, Strokes = 2 };
            var set = new RecallSet([mark, mark with { Kind = ReviewKind.Comment }, pen,
                pen with { Highlighter = false }, mark with { Mask = null }, mark with { Partial = true }]);
            TestAssert.True(set.Questions.Length == 2 && set.OnPage(4).Count == 1 && set.OnPage(3).Count == 0);
            TestAssert.Same(mark, set.Questions[0]);
            TestAssert.Same(pen, set.OnPage(8)[0]);
            count++;
        }
        Console.WriteLine($"PASS RECALL {count} angle and text cases, all corners covered, adjacent glyphs, column and line gaps clear, excluded OCR skipped");
    }
}
