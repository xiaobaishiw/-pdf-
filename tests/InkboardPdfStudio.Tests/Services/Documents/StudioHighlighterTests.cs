using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioHighlighterTests
{
    private static void Geometry()
    {
        var space = new PageCoordinates(54, 23, 610, 790, 90, 1.75);
        var cases = 0;
        foreach (var angle in new[] { 0, 3, -23, 67, 90, 179, 180, -90 })
        foreach (var reverse in new[] { true, false })
        foreach (var origin in new[] { TextOrigin.Native, TextOrigin.Recognized, TextOrigin.EmbeddedOcr })
        {
            var theta = Math.PI * angle / 180;
            var axis = new Vector(Math.Cos(theta), Math.Sin(theta));
            var cross = new Vector(-axis.Y, axis.X);
            Point P(double x, double y) => new Point(302, 290) + x * axis + y * cross;
            TextLine Line(string value, int y = 0, int x = 0, double confidence = 1) =>
                new(value.Select((ch, i) => new TextAtom(ch.ToString(), new TextQuad(
                    P(x + 10*i, y-6), P(x + 10*i+9, y-6), P(x + 10*i, y+6), P(x + 10*i+9,y+6)),
                    origin, confidence)).ToArray());
            var target = Line("原文 CPU 週期");
            var other = Line("不能读到下一行", 15);
            var index = new PageTextIndex(space, [other, target]);
            HighlighterPath Sweep(double y = 0, double width = 9)
            {
                Point[] path = [P(11,y), P(12,y), P(12,y), P(11.8,y), P(24,y+1), P(46,y-1), P(65,y), P(79,y)];
                if (reverse) Array.Reverse(path);
                return new(path, width, width);
            }
            var range = index.HighlightedText(7, Sweep(), default);
            TestAssert.True(range is { Text: "文 CPU 週", PageNumber: 7 } && range.Quads.Count == 1 &&
                (range.Quads[0].TopLeft - P(10,-6)).Length < .001, $"angle={angle} reverse={reverse} got '{range?.Text}'");
            TestAssert.True(index.HighlightedText(1, Sweep(2), default)?.Text == "文 CPU 週");
            TestAssert.True(index.HighlightedText(1, Sweep(7.5,12), default) == null);
            TestAssert.True(index.HighlightedText(1, Sweep(0,40), default) == null);
            TestAssert.True(index.HighlightedText(1, new([P(1,0),P(35,-27),P(76,0),P(25,6),P(1,0)],8,8), default) == null);
            TestAssert.True(index.HighlightedText(1, new([P(2,0),P(55,0),P(4,1),P(80,1)],9,9), default) == null);
            TestAssert.True(index.HighlightedText(1, new([P(1,0),P(1,1)],7,7), default) == null);
            var columns = new PageTextIndex(space, [Line("LEFT"), Line("RIGHT",0,70)]);
            TestAssert.True(columns.HighlightedText(1, new([P(1,0),P(116,1)],10,10), default) == null);
            var adjacent = new PageTextIndex(space, [Line("LEFT"), Line("SIDE",0,46)]);
            var pair = adjacent.HighlightedText(1, new([P(1,0),P(85,1)],9,9), default);
            TestAssert.True(pair?.Text == "LEFT SIDE", $"adjacent at {angle}° {origin}, order={string.Join("/",adjacent.Lines.Select(l=>l.Text))} result={pair?.Text}");
            var ambiguous = new PageTextIndex(space, [target, Line("邻行不能混入", 10)]);
            TestAssert.True(ambiguous.HighlightedText(1, Sweep(5), default) == null);
            TestAssert.True(new PageTextIndex(space,[target with { Excluded = true }]).HighlightedText(1,Sweep(),default) == null);
            var low = Line("原文 CPU 週期", confidence: .5);
            if (origin == TextOrigin.Recognized)
            {
                TestAssert.True(new PageTextIndex(space,[low]).HighlightedText(1,Sweep(),default) == null);
                var corrected = new TextLine(low.Atoms.Select(a => a with { Corrected = true }).ToArray());
                TestAssert.True(new PageTextIndex(space,[corrected]).HighlightedText(1,Sweep(),default)?.Text == "文 CPU 週");
            }
            var cancelled = false;
            try { index.HighlightedText(1,Sweep(),new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            TestAssert.True(cancelled);
            cases++;
        }
        Console.WriteLine($"PASS HIGHLIGHTER {cases} orientation, direction and text-source combinations, neighboring rows and columns, loops, uncertain text, cancellation");
    }

    internal static void Draw(EditorViewModel vm, PageTextIndex page, TextQuad quad, bool reverse = false, bool marker = true)
    {
        var view = new Size(vm.CurrentPageLayoutWidth, vm.CurrentPageLayoutHeight);
        var points = new StylusPointCollection();
        var a = quad.TopLeft + .5 * (quad.BottomLeft - quad.TopLeft);
        var b = quad.TopRight + .5 * (quad.BottomRight - quad.TopRight);
        for (int i = 0; i <= 12; i++)
        {
            double t = reverse ? 1 - i / 12d : i / 12d;
            var point = page.Space.ToView(a + t * (b - a), view);
            points.Add(new StylusPoint(point.X, point.Y + Math.Sin(t * Math.PI) * (reverse ? -1.2 : .8)));
        }
        var width = marker ? .64 * quad.Height * view.Height / page.Space.Size.Height : 2;
        vm.BeginHistoryTransaction();
        vm.CurrentPageInkStrokes.Add(new Stroke(points)
        {
            DrawingAttributes = new DrawingAttributes
            {
                Color = marker ? Colors.Gold : Colors.RoyalBlue,
                Width = width, Height = width, IsHighlighter = marker, FitToCurve = marker
            }
        });
        vm.MarkCurrentPageInkEdited();
        vm.EndHistoryTransaction();
    }

    public static void Run()
    {
        Geometry();
        var temp = Directory.CreateTempSubdirectory("inkboard-pen-quotes-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        try
        {
            var path = Path.Combine(temp.FullName, "mixed.pdf");
            StudioTextTests.CreateDocument(path);
            var original = File.ReadAllBytes(path);
            var recognizer = new StudioAreaSelectionTests.CountingOcr();
            var vm = StudioReopenTests.Create(recognizer);
            vm.OpenDocument(path);
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult(), vm.OcrCacheHint);
            var browser = new EditorViewModel.ReviewBrowser(vm);
            ReviewItem[] Read()
            {
                var rows = browser.ReadAsync(default).GetAwaiter().GetResult()!;
                TestAssert.True(browser.Current && !rows.Limited && rows.Unavailable == 0);
                return rows.Items.Where(x => x.Kind == ReviewKind.Ink && !x.External).ToArray();
            }
            var index = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var title = vm.FindTextAsync("Inkboard PDF").GetAwaiter().GetResult()!.Quads.Single();
            vm.ClearTextRange();
            Draw(vm, index, title);
            Draw(vm, index, title, reverse:true);
            Draw(vm, index, title, marker:false);
            Draw(vm, index, TextQuad.FromRect(new Rect(40,210,119,25)));
            StudioReviewItemsTests.AddInk(vm, true, 338);
            var before = Read();
            TestAssert.True(recognizer.Calls == 0 && before.Length == 3 && before.Sum(i => i.Strokes) == 5);
            TestAssert.True(before.Single(i => i.Quote == "Inkboard PDF").Strokes == 2 &&
                before.Single(i => i.Label == "手写笔迹").Quote == "");
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            void After()
            {
                var rows = Read();
                var sample = string.Join("|",rows.Select(i => $"{i.DisplayText}/{i.Strokes}"));
                TestAssert.True(recognizer.Calls == 1 && rows.Length == 4 && rows.Sum(i => i.Strokes) == 5, sample);
                var item = rows.Single(i => i.Quote == "离线识别中文");
                TestAssert.True(item.DisplayText == item.Quote && item.Label == "荧光笔" &&
                    Math.Abs(item.Fraction.Y - 222.5 / 800) < .004 && item.Quads.Length == 1);
                var md = Encoding.UTF8.GetString(new ReviewSelection(rows,false,false).Markdown(path,default));
                TestAssert.True(md.Contains("离线识别中文") && md.Split("Inkboard PDF").Length == 2 &&
                    md.Contains("5 笔") && md.Contains("荧光笔摘录") && !md.Contains(temp.FullName));
            }
            After();
            TestAssert.True(vm.Undo() && !browser.Current && Read().Sum(i => i.Strokes) == 4);
            TestAssert.True(vm.Redo());
            After();
            TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
            vm.SaveDocument();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            After();
            vm.ClearRecognition();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            TestAssert.True(Read().All(i => i.Quote != "离线识别中文") && recognizer.Calls == 1);
            Console.WriteLine("PASS HIGHLIGHTER native and OCR quotes, duplicate sweep, regular ink, undo, redo, saved ink, recognition cleared, no rescans");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath",old);
            temp.Delete(true);
        }
    }
}
