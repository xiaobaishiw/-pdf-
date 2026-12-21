using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Services.Text;
using StandardFonts = iText.IO.Font.Constants.StandardFonts;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using PdfRect = iText.Kernel.Geom.Rectangle;
using PdfSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

/// <summary>A shareable local exercise, generated from typography only, with no source documents, paths or attachments.</summary>
public static class StudioGuideTests
{
    private const int W = 600, H = 800, Scale = 3;
    private static readonly Brush Ink = BrushOf(21, 40, 75);
    private static readonly Brush Blue = BrushOf(30, 92, 218);
    private static readonly Brush Slate = BrushOf(56, 73, 100);
    private static readonly Brush Rule = BrushOf(190, 207, 232);
    private static Brush BrushOf(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static BitmapSource Raster(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var c = visual.RenderOpen())
        {
            c.PushTransform(new ScaleTransform(Scale, Scale));
            c.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            draw(c);
            c.Pop();
        }
        var result = new RenderTargetBitmap(width * Scale, height * Scale, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    private static void Line(DrawingContext c, double x, double y, string text, double size, Brush brush,
        bool bold = false, string family = "Microsoft YaHei")
    {
        var type = new Typeface(new FontFamily(family), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var row = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, type, size, brush, 1);
        c.DrawText(row, new Point(x, y));
    }

    private static void AddImage(PdfCanvas canvas, BitmapSource bitmap, int x, int top)
    {
        using var buffer = new MemoryStream();
        var rgb = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rgb));
        encoder.Save(buffer);
        float w = (float)bitmap.PixelWidth / Scale, h = (float)bitmap.PixelHeight / Scale;
        canvas.AddImageFittedIntoRectangle(ImageDataFactory.Create(buffer.ToArray()), new PdfRect(x, H - top - h, w, h), false);
    }

    internal static void Guide(string path)
    {
        using var document = new PdfDocument(new PdfWriter(path));
        document.GetDocumentInfo().SetTitle("Inkboard PDF Studio · 文字功能体验").SetAuthor("Inkboard");
        var canvas = new PdfCanvas(document.AddNewPage(new PdfSize(W, H)));
        var heading = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        void Native(float x, float top, float size, string text, bool blue = false) =>
            canvas.BeginText().SetFontAndSize(heading, size).SetFillColorRgb(blue ? .12f : .08f, blue ? .36f : .15f, blue ? .85f : .29f)
                .MoveText(x, H - top).ShowText(text).EndText();
        Native(48, 50, 12, "INKBOARD    /    PDF STUDIO", true);
        Native(510, 50, 12, "01 / 02", true);
        Native(48, 105, 35, "Edit this title");
        void RuleAt(float y) => canvas.SetStrokeColorRgb(.76f, .82f, .9f).SetLineWidth(.7f)
            .MoveTo(48, H - y).LineTo(552, H - y).Stroke();
        RuleAt(139);
        void Exercise(int top, string title, string line1, string line2, string example)
        {
            var card = Raster(520, 160, c =>
            {
                Line(c, 8, 10, title, 19, Blue, true);
                Line(c, 8, 49, line1, 14, Slate);
                Line(c, 8, 75, line2, 14, Slate);
                Line(c, 8, 115, example, 18, Brushes.Black);
            });
            AddImage(canvas, card, 40, top);
        }
        Exercise(153, "01    选中图片里的字", "点击「开始」里的「识别文字」，再用鼠标拖选下面一行。", "用底部工具条复制或高亮，也可以只选其中几个字。", "在原图上选择文字，试试高亮和复制。");
        RuleAt(345);
        Exercise(361, "02    校对繁体字", "选中下面的繁体字，点击「校对」，把其中一个词改掉。", "再复制一次，看看剪贴板里的变化。原图仍然保留。", "離線辨識圖片中的繁體中文與英文。");
        RuleAt(552);
        Exercise(566, "03    改一改标题", "页面最上方的英文大标题是原生文字。选中其中一个词，", "点击「编辑文字」调整样式。按 Ctrl + Enter 应用。", "Inkboard PDF Studio 2026");
        RuleAt(751);
        Native(48, 778, 11, "NEXT    /    Try a scanned page", true);

        var scan = Raster(W, H, c =>
        {
            Line(c, 48, 35, "INKBOARD    /    SCAN", 13, Blue, true, "Arial");
            Line(c, 508, 35, "02 / 02", 12, Blue, true, "Arial");
            Line(c, 48, 77, "这是一页扫描件", 32, Ink, true);
            c.DrawLine(new Pen(Rule, 1), new(48, 146), new(552, 146));
            Line(c, 48, 172, "本页由多张图片拼接而成。点击「识别文字」，", 16, Slate);
            Line(c, 48, 203, "然后选中以下某一行，试试校对、复制和添加批注。", 16, Slate);
            Line(c, 48, 275, "一行文字，两种编辑方式", 20, Blue, true);
            Line(c, 48, 328, "下次讨论安排在周一下午", 22, Brushes.Black);
            Line(c, 48, 397, "选中「周一」，点「编辑文字」改成「周五」。检查整行后点「应用」。", 15, Slate);
            Line(c, 48, 429, "「转为文本框」会在原位转换。拖蓝色手柄移动，按 Ctrl+Z 撤销。", 15, Slate);
            Line(c, 48, 461, "要保留原图并另放一份文字，请点「复制为新框」。", 15, Slate);
            Line(c, 48, 509, "应用前请核对整行的字体、颜色和换行。按 Esc 可放弃编辑。", 15, Slate);
            Line(c, 48, 541, "文字与图线重叠时，可先校对识别结果，保留原图。", 15, Slate);
            c.DrawLine(new Pen(Rule, 1), new(48, 589), new(552, 589));
            Line(c, 48, 619, "带走可搜索的副本", 20, Blue, true);
            Line(c, 48, 673, "点击「识别文字」旁的箭头，选择「导出可搜索 PDF 副本」。", 15, Slate);
            Line(c, 48, 702, "重新打开副本，试试搜索这行里的关键词。", 15, Slate);
            Line(c, 48, 758, "INKBOARD    /    LOCAL OCR", 12, Blue, true, "Arial");
        });
        var page = document.AddNewPage(new PdfSize(W, H));
        var back = new PdfCanvas(page);
        // Cut through the heading and a body sentence to exercise seam-free page recognition.
        var splits = new[] { 0, 99, 216, 484, H };
        for (var i = 1; i < splits.Length; i++)
        {
            var top = splits[i - 1];
            AddImage(back, new CroppedBitmap(scan, new Int32Rect(0, top * Scale, W * Scale, (splits[i] - top) * Scale)), 0, top);
        }
    }

    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-guide-");
        try
        {
            var original = Path.Combine(folder.FullName, "Inkboard-0.4.2-tryout.pdf");
            Guide(original);
            var before = SHA256.HashData(File.ReadAllBytes(original));
            var editor = new EditorViewModel();
            editor.OpenDocument(original);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 1; i <= 2; i++)
            {
                watch.Restart();
                editor.StartRecognition([i]);
                editor.ActiveRecognition.GetAwaiter().GetResult();
                var read = editor.ReadTextPageAsync(i).GetAwaiter().GetResult()!;
                Console.WriteLine($"OCRTEST guide p{i} {watch.ElapsedMilliseconds} ms {string.Join("|", read.Lines.Select(l => l.Text))}");
                TestAssert.True(read.Lines.Count(l => l.HasOcr) >= 12);
                if (i == 1)
                {
                    TestAssert.Equal(1, read.Lines.Count(l => l.Text.Contains("Edit this title")));
                    TestAssert.True(read.Lines.Any(l => l.Text.Contains("繁體中文")));
                }
                else
                {
                    TestAssert.True(read.Lines.First().Text.Contains("INKBOARD"), "Header was sorted after the page number.");
                    TestAssert.True(read.Lines.Any(l => l.Text.Contains("这是一页扫描件")));
                    var line = read.Lines.Single(l => l.Text.Contains("安排在周一下午"));
                    editor.SelectTextAsync(2, line.Atoms[0].Quad.Center, line.Atoms[^1].Quad.Center, read.Space.Size).GetAwaiter().GetResult();
                    TestAssert.True(editor.EditScanLineAsync(s => s.Replace("周一", "周五")).GetAwaiter().GetResult(), editor.RecognitionMessage);
                    editor.CancelEditStep();
                    editor.FinishEditing();
                }
            }
            var output = Path.Combine(folder.FullName, "guide-search.pdf");
            TestAssert.True(editor.ExportSearchableAsync(output).GetAwaiter().GetResult(), editor.RecognitionMessage);
            TestAssert.True(!editor.HasUnsavedChanges && before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(original))));
            using var file = new PdfDocument(new PdfReader(output));
            var second = PdfPageAnalysis.Read(file.GetPage(2), default);
            TestAssert.True(second.Lines.Any(l => l.Text.Contains("安排在周一下午")));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } samples)
            {
                Directory.CreateDirectory(samples);
                File.Copy(original, Path.Combine(samples, Path.GetFileName(original)), true);
                File.Copy(output, Path.Combine(samples, Path.GetFileName(output)), true);
            }
        }
        finally { folder.Delete(true); }
    }
}
