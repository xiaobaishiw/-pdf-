using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private sealed record GlyphProbe(string Text, string Part, Point[] ImagePoints);

    private static GlyphProbe[] CreateGlyphPages(string path)
    {
        var probes = new List<GlyphProbe>();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1080, 1180));
            var transform = new RotateTransform(2.8, 540, 590);
            dc.PushTransform(transform);
            void Row(int y, string text, string part, bool italic = false)
            {
                var start = new Point(96, y);
                var face = new Typeface(new FontFamily("Arial"), italic ? FontStyles.Italic : FontStyles.Normal,
                    FontWeights.Normal, FontStretches.Normal);
                var line = new FormattedText(text, CultureInfo.GetCultureInfo("en-US"),
                    FlowDirection.LeftToRight, face, 42, Brushes.Black, 1);
                dc.DrawText(line, start);
                var glyphs = Enumerable.Range(0, text.Length).Select(i =>
                {
                    var r = line.BuildHighlightGeometry(start, i, 1).Bounds;
                    var pt = transform.Transform(r.TopLeft + (r.BottomRight - r.TopLeft) * .5);
                    return new Point(30 + pt.X / 2, 695 - pt.Y / 2);
                }).ToArray();
                probes.Add(new(text, part, glyphs));
            }
            Row(131, "Introduction to Digital Systems", "Digital");
            Row(270, "Build a reliable digital clock.", "liable");
            Row(408, "Copy, highlight and edit text.", "light");
            Row(550, "Find the limit of a sequence.", "limit", true);
            Row(690, "The left shift instruction", "ift");
            Row(835, "A bit flip in main memory", "flip");
            Row(976, "Follow the instruction.", "llow");
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(1080, 1180, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        using var image = new MemoryStream();
        var codec = new PngBitmapEncoder();
        codec.Frames.Add(BitmapFrame.Create(bitmap));
        codec.Save(image);
        using var pdf = new PdfDocument(new PdfWriter(path));
        foreach (int angle in new[] { 0, 90 })
        {
            var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
            new PdfCanvas(page).AddImageFittedIntoRectangle(ImageDataFactory.Create(image.ToArray()),
                new iText.Kernel.Geom.Rectangle(30, 105, 540, 590), false);
            page.SetRotation(angle);
        }
        return probes.ToArray();
    }

    private static async Task ExerciseGlyphDrag(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var probes = CreateGlyphPages(path);
        var library = new DocumentLibraryService(path + ".library", path + ".metadata");
        var shell = new MainWindowViewModel(new HomeViewModel(libraryService: library), vm,
            sessionStore: new DocumentSessionStore(path + ".session"));
        window.DataContext = shell;
        vm.OpenDocument(path);
        vm.SelectedRibbonTab = EditorRibbonTab.Start;
        window.Show();
        await vm.ActiveOcrCache;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        var viewer = (ScrollViewer)workspace.FindName("PageScrollViewer");
        var scans = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsOcrBusy) && vm.IsOcrBusy) scans++;
        };
        var checks = new List<(int Page, Point First, Point Last, Point Left, Point Right)>();
        for (int number = 1; number <= 2; number++)
        {
            bool rotated = number == 2;
            vm.SetPageDisplayMode(rotated ? PageDisplayMode.Continuous : PageDisplayMode.SinglePage);
            vm.SelectPage(number);
            vm.ZoomToPageZoom(rotated ? 1.6 : 1.45);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            await InvokeButton(layout, "识别文字");
            await vm.ActiveRecognition;
            await Settle();
            var page = (await vm.ReadTextPageAsync(number))!;
            TestAssert.Equal(number, scans);
            vm.SelectTool(EditorToolKind.Select);
            FrameworkElement host = !rotated ? workspace : Find<ContinuousPageSurface>(workspace)
                .Single(c => c.IsLoaded && c.IsVisible && c.DataContext is ContinuousPageItemViewModel item && item.PageNumber == number);
            var root = (FrameworkElement)host.FindName(rotated ? "SurfaceRoot" : "PageStage");

            // Pointer positions come from the original WPF glyph advances,
            // independent of OCR and the application's selection geometry.
            foreach (var probe in probes.OrderBy(p => p.Part == "light" ? 1 : 0))
            {
                TestAssert.True(page.Lines.Any(l => l.Text == probe.Text),
                    $"{probe.Text} not recognized. Actual: {string.Join(" / ", page.Lines.Select(l => l.Text))}");
                int first = probe.Text.IndexOf(probe.Part, StringComparison.Ordinal);
                int last = first + probe.Part.Length - 1;
                Point Position(int i) => page.Space.FromPdf(probe.ImagePoints[i].X, probe.ImagePoints[i].Y);
                Point View(int i) => page.Space.ToView(Position(i), root.RenderSize);
                var center = root.TranslatePoint(View(first), viewer);
                viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + center.X - viewer.ViewportWidth * .38);
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + center.Y - viewer.ViewportHeight * .38);
                await Settle();
                foreach (var reverse in new[] { false, true })
                {
                    vm.ClearTextRange();
                    await Settle();
                    var x = viewer.HorizontalOffset;
                    var y = viewer.VerticalOffset;
                    var a = View(reverse ? last : first);
                    var b = View(reverse ? first : last);
                    await AreaPointer(host, root, "DownAsync", a);
                    await AreaPointer(host, root, "Move", b);
                    await AreaPointer(host, root, "UpAsync", b);
                    await Settle();
                    TestAssert.True(vm.SelectedText == probe.Part && vm.ShowTextBar,
                        $"page={number} reverse={reverse} expected [{probe.Part}] got [{vm.SelectedText}]");
                    TestAssert.True(Math.Abs(x - viewer.HorizontalOffset) <= 1 && Math.Abs(y - viewer.VerticalOffset) <= 1);
                }
                if (probe.Part == "light")
                    checks.Add((number, Position(first), Position(last), Position(first - 1), Position(last + 1)));
            }
            Capture(layout, "glyph-selection-" + number);
            await InvokeButton((TextActionBar)layout.FindName("SelectionTools"), "高亮");
            TestAssert.True(vm.HasUnsavedChanges && vm.Studio.Marks.Count == number);
            await InvokeButton(layout, "撤回");
            TestAssert.Equal(number - 1, vm.Studio.Marks.Count);
            await InvokeButton(layout, "重做");
            TestAssert.Equal(number, vm.Studio.Marks.Count);
            TestAssert.Equal(number, scans);
        }
        TestAssert.Same(shell.SaveActiveDocumentCommand, Find<Button>(layout).First(b => b.IsVisible &&
            System.Windows.Automation.AutomationProperties.GetName(b) == "保存").Command);
        await InvokeButton(layout, "保存");
        await WaitUntil(() => !vm.IsSaving && !vm.HasUnsavedChanges, "save selection marks");
        vm.OpenDocument(path);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.Equal(2, vm.Studio.Marks.Count);
        foreach (var check in checks)
        {
            var quad = vm.Studio.Marks.Single(m => m.PageNumber == check.Page).Quads(vm.PageSpace(check.Page)!.Value).Single();
            TestAssert.True(quad.Contains(check.First) && quad.Contains(check.Last) && !quad.Contains(check.Left) &&
                !quad.Contains(check.Right), $"Saved mark touches a neighbouring glyph, page={check.Page}");
        }
        TestAssert.True(checks.Count == 2 && scans == 2);
        Console.WriteLine("PASS GLYPH WPF 28 original-centre pointer drags in both directions, 2.8 degree image, 0 and 90 page rotation, two OCR runs, stable scroll, highlight, undo/redo, save and reopen excluding neighbours");
    }
}
