using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.Kernel.Pdf;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    internal static void Pictures(string path)
    {
        using (var file = new PdfDocument(new PdfWriter(path))) file.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        var bitmap = MakeImage("移动图片识别", "Embedded picture 2026");
        var item = new ImageAnnotationViewModel(1, 20, 100, 520, 96, "img-" + Guid.NewGuid().ToString("N"));
        item.SetImageForDisplaySize(bitmap, 520, 96);
        editor.CurrentPageImageAnnotations.Add(item);
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        PageTextIndex Read() => editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var index = Read();
        var text = string.Join("|", index.Lines.Select(l => l.Text));
        TestAssert.True(text.Contains("移动图片") && text.Contains("Embedded picture"), text);
        var row = index.Lines[0];
        editor.SelectTextAsync(1, row.Atoms[0].Quad.Center, row.Atoms[3].Quad.Center, index.Space.Size).GetAwaiter().GetResult();
        TestAssert.True(editor.ActiveTextRange?.OnInsertedImage == true);
        var partial = editor.ActiveTextRange!;
        TestAssert.True(editor.ExcludeOcrSelection(partial));
        TestAssert.True(!Read().Lines.SelectMany(l => l.Atoms).Any(partial.Atoms.Contains));
        TestAssert.True(editor.Undo() && Read().Lines.Any(l => l.Text == row.Text));
        editor.SelectTextAsync(1, row.Atoms[0].Quad.Center, row.Atoms[3].Quad.Center, index.Space.Size).GetAwaiter().GetResult();
        editor.ApplyTextMark(PdfTextMarkKind.Highlight, Colors.Lime);
        var first = editor.Studio.Marks.Single();
        TestAssert.Equal(item.ImageId, first.PictureId);
        var start = first.Quads(index.Space).Single().Center;
        editor.BeginHistoryTransaction();
        item.MoveByDisplayDelta(new Vector(10, 200), 1, index.Space.Size);
        item.Rotation = 90;
        editor.EndHistoryTransaction();
        var moved = Read();
        var after = editor.Studio.Marks.Single().Quads(index.Space).Single().Center;
        TestAssert.True((after - start).Length > 50);
        TestAssert.True(moved.Lines[0].Bounds.Contains(after));
        TestAssert.True(!moved.Hit(start, 1));
        TestAssert.True(!editor.CanRememberOcr, "An unsaved inserted image must not be cached for the original PDF.");
        editor.SaveDocument();
        TestAssert.True(editor.SetRememberOcrAsync(true).GetAwaiter().GetResult(), editor.RecognitionMessage);
        editor.SaveDocument();
        CopyFixture(path, "inserted");
        using (var saved = new PdfDocument(new PdfReader(path)))
        {
            var annotations = saved.GetPage(1).GetAnnotations();
            TestAssert.Equal(1, annotations.Count(a => PdfName.Stamp.Equals(a.GetSubtype())));
            TestAssert.Equal(1, annotations.Count(a => PdfName.Highlight.Equals(a.GetSubtype())));
        }
        editor.OpenDocument(path);
        editor.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(editor.RememberOcrResults && editor.HasAdditionalText(1));
        TestAssert.True(Read().Lines[0].Bounds.Contains(after), "Cached text lost the inserted image's rotation.");
        TestAssert.True(editor.CurrentPageImageAnnotations.Single().Image is BitmapSource { PixelWidth: 1040 });
        TestAssert.True(editor.TrySelectMark(1, after, index.Space.Size));
        var export = Path.ChangeExtension(path, "search.pdf");
        TestAssert.True(editor.ExportSearchableAsync(export).GetAwaiter().GetResult(), editor.RecognitionMessage);
        CopyFixture(export, "inserted-search");
        editor.OpenDocument(export);
        TestAssert.Equal(0, editor.CurrentPageImageAnnotations.Count);
        TestAssert.True(editor.Studio.Marks.Single().PictureId == null);
        var restored = Read();
        Console.WriteLine("OCRTEST rotated inserted image " + string.Join("|", restored.Lines.Select(l => l.Text)));
        TestAssert.True(restored.Lines[0].Text.Contains("移动图片"));
        TestAssert.True(restored.Lines[0].Bounds.Contains(after));
        using var PDF = new PdfDocument(new PdfReader(export));
        TestAssert.Equal(1, PdfPageAnalysis.Read(PDF.GetPage(1), default).Images.Count);
    }
}

public static class StudioPictureTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-stamp-tests-");
        var previous = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(folder.FullName, "ocr"));
        try { StudioTextTests.Pictures(Path.Combine(folder.FullName, "sample.pdf")); }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", previous);
            folder.Delete(true);
        }
    }
}
