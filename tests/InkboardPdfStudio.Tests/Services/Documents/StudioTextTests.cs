using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Filespec;
using InkboardPdfStudio.Editor.Ink;
using PdfRectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-studio-tests-");
        try
        {
            CoordinatesAndSelection();
            NeuralEngine();
            var path = Path.Combine(folder.FullName, "sample.pdf");
            CreateDocument(path);
            ReadAndRecognize(path);
            MarkupRoundTrip(path);
            ContentRoundTrip(path);
            ExternalSaveConflict(path);
            PageOperations(path);
            ScanReplacement(Path.Combine(folder.FullName, "scan.pdf"));
        }
        finally { folder.Delete(true); }
    }

    private static void CoordinatesAndSelection()
    {
        foreach (var rotation in new[] { 0, 90, 180, 270 })
        {
            var map = new PageCoordinates(-30, 45, 612, 840, rotation);
            foreach (var scale in new[] { .5, 1, 1.25, 1.5, 2, 4 })
            {
                var size = new Size(map.Size.Width * scale, map.Size.Height * scale);
                var expected = new Point(72, 338);
                var actual = map.ToPdf(map.FromView(map.ToView(map.FromPdf(expected.X, expected.Y), size), size));
                TestAssert.True((actual - expected).Length < .00001);
            }
        }
        static TextLine Row(double x, double y, string s, TextOrigin origin) =>
            new(s.Select((c, i) => new TextAtom(c.ToString(), TextQuad.FromRect(new(x + i * 10, y, 10, 12)), origin)).ToArray());
        var left = Row(0, 0, "ABCDE", TextOrigin.Native);
        var composed = PageTextIndex.MergeRecognized([left, Row(100, 0, "HELLO", TextOrigin.Native)],
            [Row(0, 0, "ABCDE", TextOrigin.Recognized), Row(100, 16, "WORLD", TextOrigin.Recognized), Row(0, 16, "12345", TextOrigin.Recognized)]);
        var index = new PageTextIndex(new(0, 0, 155, 60, 0), composed);
        var header = new PageTextIndex(new(0, 0, 155, 60, 0), [left, Row(100, -1, "P01", TextOrigin.Recognized)]);
        TestAssert.Equal("ABCDE\tP01", header.Select(1, new(5, 6), new(125, 5))!.Text);
        TestAssert.Equal(4, index.Lines.Count);
        TestAssert.Equal("BCD", index.Select(1, new(15, 6), new(35, 6))!.Text);
        TestAssert.Equal("BCD", index.Select(1, new(35, 6), new(15, 6))!.Text);
        var selection = index.Select(1, new(25, 6), new(15, 22))!;
        TestAssert.Equal("CDE" + Environment.NewLine + "12", selection.Text);
        TestAssert.Equal(2, selection.Quads.Count);
        TestAssert.True(selection.HasOcr);
        TestAssert.True(!index.Hit(new(73, 1), 1));
        TestAssert.Equal("1,2,3,5", string.Join(",", EditorViewModel.ParsePageRange("1-3，2, 5", 7)));
        foreach (var invalid in new[] { "0", "1-9", "7-5", "1,", "" })
        {
            try { EditorViewModel.ParsePageRange(invalid, 7); throw new InvalidOperationException("Invalid range accepted"); }
            catch (FormatException) { }
        }
    }

    private static BitmapSource MakeImage(params string[] rows)
    {
        var visual = new DrawingVisual();
        var height = rows.Length * 84 + 24;
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1040, height));
            for (var i = 0; i < rows.Length; i++)
            {
                var text = new FormattedText(rows[i], CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei"), 48, Brushes.Black, 1.0);
                ctx.DrawText(text, new Point(32, 18 + i * 84));
            }
        }
        var bitmap = new RenderTargetBitmap(1040, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void NeuralEngine()
    {
        var reader = new WindowsOfflineOcrService();
        var image = MakeImage("简体中文测试离线识别", "繁體中文離線識別圖片資訊點擊儲存", "Inkboard PDF Studio 2026");
        var watch = Stopwatch.StartNew();
        var page = reader.ReadAsync(image, new(), null, default).GetAwaiter().GetResult();
        var text = string.Join(" | ", page.Lines.Select(l => l.Text));
        Console.WriteLine($"OCRTEST 3 lines {watch.ElapsedMilliseconds} ms {text}");
        TestAssert.True(text.Contains("简体中文") && text.Contains("圖片資訊") && text.Contains("Inkboard PDF Studio"), text);
        var index = new PageTextIndex(new(0, 0, image.PixelWidth, image.PixelHeight, 0), page.Lines);
        var chinese = index.Select(1, new(32 + 2.5 * 48, 48), new(32 + 3.5 * 48, 48));
        TestAssert.Equal("中文", chinese?.Text);
        var blank = reader.ReadAsync(MakeImage(""), new(), null, default).GetAwaiter().GetResult();
        TestAssert.Equal(0, blank.Lines.Count);
        var rotate = new TransformedBitmap(image, new RotateTransform(90));
        rotate.Freeze();
        var turned = reader.ReadAsync(rotate, new(), null, default).GetAwaiter().GetResult();
        Console.WriteLine("OCRTEST rotation " + string.Join("|", turned.Lines.Select(l => l.Text)));
        TestAssert.True(turned.Lines[0].Text.Contains("简体中文"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            reader.ReadAsync(image, new(), null, cancelled.Token).GetAwaiter().GetResult();
            throw new InvalidOperationException("A cancelled page was processed.");
        }
        catch (OperationCanceledException) { }
    }

    private static byte[] Encode(BitmapSource source)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static void CreateDocument(string path) => CreateDocument(path, repeatedPhrase: false);

    internal static void CreateDocument(string path, bool repeatedPhrase)
    {
        using var pdf = new PdfDocument(new PdfWriter(path));
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
        page.AddAnnotation(new PdfInkAnnotation(new PdfRectangle(20, 20, 30, 40),
            new PdfArray { new PdfArray(new float[] { 20, 20, 30, 40 }) }).SetName(new PdfString("outside")));
        page.AddAnnotation(PdfTextMarkupAnnotation.CreateHighLight(new PdfRectangle(120, 120, 30, 20),
            [120, 140, 150, 140, 120, 120, 150, 120]).SetName(new PdfString("foreign")));
        var attachment = PdfFileSpec.CreateEmbeddedFileSpec(pdf, new byte[] { 1, 2, 3, 4 }, "Original data", "example.bin", PdfName.Data);
        pdf.AddAssociatedFile("example.bin", attachment);
        var canvas = new PdfCanvas(page);
        canvas.BeginText().SetFontAndSize(font, 22).MoveText(30, 740).ShowText("Inkboard PDF Studio").EndText();
        canvas.AddImageFittedIntoRectangle(ImageDataFactory.Create(Encode(MakeImage("离线识别中文", "Offline image 2026"))),
            new PdfRectangle(35, 500, 520, 96), false);
        canvas.AddImageFittedIntoRectangle(ImageDataFactory.Create(Encode(MakeImage("繁體中文圖片資訊"))),
            new PdfRectangle(35, 330, 520, 54), false);
        if (repeatedPhrase)
        {
            var second = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
            new PdfCanvas(second).AddImageFittedIntoRectangle(
                ImageDataFactory.Create(Encode(MakeImage("离线识别中文", "Offline image 2026"))),
                new PdfRectangle(35, 420, 520, 96), false);
            return;
        }
        var scan = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(520, 96));
        new PdfCanvas(scan).AddImageFittedIntoRectangle(ImageDataFactory.Create(Encode(MakeImage("第二页扫描文字", "HELLO WORLD"))),
            new PdfRectangle(0, 0, 520, 96), false);
    }

    private static void ReadAndRecognize(string path)
    {
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        editor.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        editor.EnsureThumbnailPreviewsLoadedAsync().GetAwaiter().GetResult();
        var initial = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.Equal("Inkboard PDF Studio", initial.Lines.Single().Text);
        var first = initial.Lines[0].Atoms;
        editor.SelectTextAsync(1, first[9].Quad.Center, first[11].Quad.Center, initial.Space.Size).GetAwaiter().GetResult();
        TestAssert.Equal("PDF", editor.SelectedText);
        editor.ClearTextRange();
        editor.StartRecognition([1, 2]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        for (var i = 1; i <= 2; i++)
        {
            var index = editor.ReadTextPageAsync(i).GetAwaiter().GetResult()!;
            var str = string.Join("|", index.Lines.Select(l => l.Text));
            Console.WriteLine($"OCRTEST PDF page {i}: {str} {editor.RecognitionMessage}");
            TestAssert.True(i == 1 ? str.Contains("离线识别") && str.Contains("圖片資訊") && str.Contains("Offline image")
                : str.Contains("扫描文字") && str.Contains("HELLO"), str);
            TestAssert.True(editor.HasPageRecognition(i));
        }
        TestAssert.True(!editor.HasUnsavedChanges, "Background OCR dirtied the PDF");
        SearchableCopy(editor, path);
        TestAssert.True(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
    }

    private static void MarkupRoundTrip(string path)
    {
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        var page = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var a = page.Lines[0].Atoms;
        editor.SelectTextAsync(1, a[9].Quad.Center, a[11].Quad.Center, page.Space.Size).GetAwaiter().GetResult();
        editor.ApplyTextMark(PdfTextMarkKind.Highlight);
        TestAssert.Equal(1, editor.Studio.Marks.Count);
        TestAssert.True(editor.HasUnsavedChanges);
        TestAssert.True(editor.Undo());
        TestAssert.Equal(0, editor.Studio.Marks.Count);
        TestAssert.True(editor.Redo());
        TestAssert.Equal(1, editor.Studio.Marks.Count);
        for (var i = 0; i < 3; i++) editor.SaveDocument();
        var state = new PdfHandwritingPersistenceService().LoadEditableState(path);
        TestAssert.Equal(1, state.TextStudio!.Marks.Count);
        using (var pdf = new PdfDocument(new PdfReader(path)))
        {
            var annotations = pdf.GetPage(1).GetAnnotations();
            TestAssert.Equal(3, annotations.Count);
            TestAssert.True(annotations.Any(a => a.GetName()?.ToUnicodeString() == "outside"));
            TestAssert.True(annotations.Any(a => a.GetName()?.ToUnicodeString() == "foreign"));
            var mark = annotations.Single(a => a.GetName()?.ToUnicodeString().StartsWith("Inkboard:Text:") == true);
            TestAssert.Equal(PdfName.Highlight, mark.GetSubtype());
            TestAssert.Equal(8, mark.GetPdfObject().GetAsArray(PdfName.QuadPoints).Size());
            TestAssert.True(mark.GetPdfObject().GetAsDictionary(PdfName.AP).GetAsStream(PdfName.N).GetBytes().Length > 0);
            TestAssert.Equal(2, pdf.GetAssociatedFiles().Size());
            var payload = pdf.GetAssociatedFiles().GetAsDictionary(1).GetAsDictionary(PdfName.EF).GetAsStream(PdfName.F).GetBytes();
            using var metadata = System.Text.Json.JsonDocument.Parse(payload);
            TestAssert.Equal(string.Empty, metadata.RootElement.GetProperty("SourcePath").GetString());
            TestAssert.Equal(2, pdf.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Count);
        }
        editor.OpenDocument(path);
        TestAssert.True(editor.TrySelectMark(1, a[10].Quad.Center, page.Space.Size));
        editor.ApplyTextMark(PdfTextMarkKind.Underline, Colors.Red);
        editor.SaveDocument();
        TestAssert.Equal(PdfTextMarkKind.Underline, new PdfHandwritingPersistenceService().LoadEditableState(path).TextStudio!.Marks[0].Kind);
        editor.DeleteTextMark();
        editor.SaveDocument();
        using var clean = new PdfDocument(new PdfReader(path));
        TestAssert.Equal(2, clean.GetPage(1).GetAnnotations().Count);
    }
}
