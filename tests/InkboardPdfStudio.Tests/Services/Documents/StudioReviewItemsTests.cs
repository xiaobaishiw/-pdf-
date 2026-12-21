using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioReviewItemsTests
{
    internal static void AddInk(EditorViewModel vm, bool highlighter = false, double y = 265)
    {
        var points = new StylusPointCollection
        {
            new StylusPoint(48, y), new StylusPoint(84, y + 3), new StylusPoint(115, y)
        };
        vm.BeginHistoryTransaction();
        vm.CurrentPageInkStrokes.Add(new Stroke(points)
        {
            DrawingAttributes = new DrawingAttributes
            {
                IsHighlighter = highlighter, Color = highlighter ? Colors.Yellow : Colors.RoyalBlue,
                Width = highlighter ? 6 : 2, Height = highlighter ? 9 : 2
            }
        });
        vm.MarkCurrentPageInkEdited();
        vm.EndHistoryTransaction();
    }

    internal static void AddComment(EditorViewModel vm, string text)
    {
        var note = vm.AddCommentAnnotation(new Point(175 * vm.PageScale, 141 * vm.PageScale), text);
        TestAssert.True(note != null);
        vm.CreateTextComment();
        vm.CloseCommentEditor();
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-review-items-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        try
        {
            var path = Path.Combine(temp.FullName, "mixed.pdf");
            StudioTextTests.CreateDocument(path);
            var before = File.ReadAllBytes(path);
            var ocr = new StudioAreaSelectionTests.CountingOcr();
            var vm = StudioReopenTests.Create(ocr);
            vm.OpenDocument(path);
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            var browser = new EditorViewModel.ReviewBrowser(vm);
            ReviewItem[] Read()
            {
                var result = browser.ReadAsync(default).GetAwaiter().GetResult()!;
                TestAssert.True(browser.Current && !result.Limited && result.Unavailable == 0);
                return result.Items.ToArray();
            }

            var previous = Read();
            TestAssert.True(previous.Length == 2 && previous.All(r => r.External));
            TestAssert.True(previous.Single(r => r.Kind == ReviewKind.Ink).Strokes == 1 && ocr.Calls == 0);
            var inkStart = previous.Single(r => r.Kind == ReviewKind.Ink).Fraction;
            TestAssert.True(Math.Abs(inkStart.X - 20d / 600) < .001 && Math.Abs(inkStart.Y - 780d / 800) < .001);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult(), vm.OcrCacheHint);
            TestAssert.True(vm.FindTextAsync("Inkboard PDF").GetAwaiter().GetResult() != null);
            vm.ApplyTextMark(PdfTextMarkKind.Highlight);
            TestAssert.True(!browser.Current);
            var mark = Read().Single(r => !r.External);
            TestAssert.True(mark.Quote == "Inkboard PDF" && mark.Label == "高亮", mark.Quote);
            TestAssert.True(vm.Undo() && !browser.Current && Read().Length == 2);
            TestAssert.True(vm.Redo() && Read().Length == 3);
            AddComment(vm, "复习寄存器与流水线");
            AddInk(vm);
            AddInk(vm, y: 282);
            AddInk(vm, true, 315);
            TestAssert.True(vm.FindTextAsync("识别中文").GetAwaiter().GetResult() != null);
            vm.ApplyTextMark(PdfTextMarkKind.Underline);
            void Check(ReviewItem[] rows)
            {
                TestAssert.True(rows.Length == 7 && rows.Count(r => r.External) == 2,
                    string.Join("|",rows.Select(r => $"{r.Label}-{r.External}-{r.Strokes}")));
                TestAssert.True(rows.Single(r => r.Kind == ReviewKind.Comment).Text == "复习寄存器与流水线");
                TestAssert.True(rows.Single(r => r.Label == "下划线").Quote == "识别中文");
                TestAssert.True(rows.Single(r => r.Label == "手写笔迹").Strokes == 2);
                TestAssert.True(rows.Single(r => r.Label == "荧光笔").Strokes == 1);
                TestAssert.True(rows.Sum(r => r.Strokes) == 4 && rows.All(r => r.PageNumber == 1));
            }
            Check(Read());
            TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)) && vm.HasUnsavedChanges);
            vm.SaveDocument();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            Check(Read());
            TestAssert.True(!vm.HasUnsavedChanges && ocr.Calls == 1);
            vm.ClearRecognition();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            var without = Read();
            TestAssert.True(without.Single(r => r.Label == "下划线").Quote == "" && ocr.Calls == 1);
            TestAssert.True(without.Single(r => r.Label == "高亮" && !r.External).Quote == "Inkboard PDF");
            Console.WriteLine("PASS REVIEW original PDF annotations, local PDF and OCR marks, comments, ink, undo, save/reopen and cache drop");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", old);
            temp.Delete(true);
        }
    }
}
