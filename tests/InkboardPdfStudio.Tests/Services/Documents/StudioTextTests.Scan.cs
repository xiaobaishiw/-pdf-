using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    private static void ScanReplacement(string path)
    {
        var sample = MakeImage("离线识别中文", "Offline image 2026");
        var decorated = new DrawingVisual();
        using (var ctx = decorated.RenderOpen())
        {
            ctx.DrawImage(sample, new Rect(0, 0, sample.PixelWidth, sample.PixelHeight));
            ctx.DrawLine(new Pen(Brushes.Red, 3), new Point(135, 5), new Point(135, 100));
        }
        var stamp = new RenderTargetBitmap(sample.PixelWidth, sample.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        stamp.Render(decorated);
        stamp.Freeze();
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 600));
            var picture = new PdfImageXObject(ImageDataFactory.Create(Encode(sample)));
            var canvas = new PdfCanvas(page);
            canvas.AddXObjectWithTransformationMatrix(picture, 520, 0, 0, 96, 30, 470);
            canvas.AddXObjectWithTransformationMatrix(picture, 520, 0, 0, 96, 30, 280);
            canvas.AddXObjectWithTransformationMatrix(new PdfImageXObject(ImageDataFactory.Create(Encode(stamp))), 520, 0, 0, 96, 30, 90);
        }
        CopyFixture(path, "scan-before");
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        var index = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.True(index.Lines.Count >= 6, string.Join("|", index.Lines.Select(l => l.Text)));
        var first = index.Lines.First();
        var last = index.Lines.First(l => l.Bounds.Top > 410);
        void Select(TextLine l) => editor.SelectTextAsync(1, l.Atoms.First().Quad.Center, l.Atoms.Last().Quad.Center, index.Space.Size)
            .GetAwaiter().GetResult();
        Select(last);
        TestAssert.True(editor.CanRequestScanEdit);
        var reviewed = false;
        TestAssert.True(!editor.EditScanLineAsync(s => { reviewed = true; return s; }).GetAwaiter().GetResult());
        TestAssert.True(!reviewed && !editor.HasUnsavedChanges && !editor.IsPdfEditing, "Coloured stamp should block pixel editing.");
        var original = File.ReadAllBytes(path);
        Select(first);
        TestAssert.True(!editor.EditScanLineAsync(_ => null).GetAwaiter().GetResult());
        TestAssert.True(!editor.HasUnsavedChanges);
        Select(first);
        TestAssert.True(editor.EditScanLineAsync(_ => "本地编辑测试").GetAwaiter().GetResult(), editor.RecognitionMessage);
        var scan = editor.BoxDraft!;
        editor.UpdateDraft(" ", scan.Style);
        TestAssert.True(!editor.ApplyEditAsync().GetAwaiter().GetResult());
        TestAssert.True(editor.HasDraftChanges && editor.RecognitionMessage.Contains("保留原图") &&
            !editor.RecognitionMessage.Contains("删除") && !editor.RecognitionMessage.Contains("宽度"));
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
        editor.UpdateDraft(scan.Text, scan.Style);
        TestAssert.True(editor.ApplyEditAsync().GetAwaiter().GetResult(), editor.RecognitionMessage);
        editor.ContentPreview.GetAwaiter().GetResult();
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)), "Preview must not write the document.");
        editor.SaveDocument();
        CopyFixture(path, "scan-after");
        byte[][] ReadImages()
        {
            using var pdf = new PdfDocument(new PdfReader(path));
            var p = pdf.GetPage(1);
            return PdfPageAnalysis.Read(p, default).Images
                .Select(i => ((PdfStream)p.GetResources().GetResourceObject(PdfName.XObject, new PdfName(i.Name))).GetBytes()).ToArray();
        }
        var images = ReadImages();
        TestAssert.True(!images[0].SequenceEqual(images[1]));
        for (int y = 0; y < sample.PixelHeight; y++)
            for (int x = 0; x < sample.PixelWidth; x++)
            {
                if (y < 92 && x < 360) continue;
                int k = (y * sample.PixelWidth + x) * 3;
                if (!images[0].AsSpan(k, 3).SequenceEqual(images[1].AsSpan(k, 3))) throw new Exception("Changed pixels outside the selected line.");
            }
        TestAssert.True(editor.Undo());
        editor.ContentPreview.GetAwaiter().GetResult();
        editor.SaveDocument();
        var restored = ReadImages();
        TestAssert.True(restored[0].SequenceEqual(images[1]) && restored[1].SequenceEqual(images[1]) && restored[2].SequenceEqual(images[2]));
        TestAssert.True(editor.Redo());
        editor.ContentPreview.GetAwaiter().GetResult();
        editor.SaveDocument();
        editor.OpenDocument(path);
        var after = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.True(after.Lines.Any(l => l.Text.Contains("本地编辑测试")));
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        after = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var text = string.Join("|", after.Lines.Select(l => l.Text));
        Console.WriteLine("OCRTEST scan edit " + text);
        TestAssert.Equal(1, after.Lines.Count(l => l.Text.Contains("本地编辑测试")));
        TestAssert.True(after.Lines.Count(l => l.Text.Contains("离线识别中文")) >= 1);
    }
}
