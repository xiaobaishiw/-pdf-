using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioWorkflowTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-workflow-");
        try
        {
            var path = Path.Combine(folder.FullName, "mixed.pdf");
            StudioTextTests.CreateDocument(path);
            RegionCorrection(path);
            WriteProtection(Path.Combine(folder.FullName, "protected.pdf"));
            NativeImageMove(path);
            ReflowAndProtection(Path.Combine(folder.FullName, "reflow.pdf"));
        }
        finally { folder.Delete(true); }
    }

    private static void RegionCorrection(string path)
    {
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        editor.StartRecognition([1, 2], true);
        editor.CancelRecognition();
        editor.ActiveRecognition.GetAwaiter().GetResult();
        TestAssert.True(!editor.IsOcrBusy && !editor.HasPageRecognition(2));
        editor.ChooseOcrArea();
        editor.RecognizeArea(1, new Rect(35, 202, 118, 43), new Size(600, 800));
        editor.ActiveRecognition.GetAwaiter().GetResult();
        var partial = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var line = partial.Lines.Single(l => l.HasOcr);
        TestAssert.True(line.Text.StartsWith("离线") && !line.Text.Contains("中文"), line.Text);
        editor.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[1].Quad.Center, partial.Space.Size).GetAwaiter().GetResult();
        TestAssert.True(editor.CorrectOcrSelection("本地"));
        var match = editor.FindTextAsync("本地").GetAwaiter().GetResult();
        TestAssert.Equal("本地", match?.Text);
        var copy = Path.ChangeExtension(path, "corrected.pdf");
        TestAssert.True(editor.ExportSearchableAsync(copy).GetAwaiter().GetResult(), editor.RecognitionMessage);
        using (var pdf = new PdfDocument(new PdfReader(copy)))
        {
            var lines = PdfPageAnalysis.Read(pdf.GetPage(1), default).Lines.Select(l => l.Text).ToArray();
            TestAssert.True(lines.Count(l => l == "本地识别中文") == 1 && !lines.Any(l => l.Contains("离线")), string.Join("|", lines));
            TestAssert.True(lines.Any(l => l.Contains("圖片資訊")) && lines.Any(l => l.Contains("Offline image")));
        }
        TestAssert.Equal(1, editor.FindTextAsync("ｏＦＦｌｉｎｅ IMAGE").GetAwaiter().GetResult()?.PageNumber);
        TestAssert.Equal(2, editor.FindTextAsync("HELLO world").GetAwaiter().GetResult()?.PageNumber);
        TestAssert.Equal(1, editor.FindTextAsync("PDF", true).GetAwaiter().GetResult()?.PageNumber);
        TestAssert.Equal("PDF", editor.SelectedText);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            editor.FindTextAsync("HELLO", false, cancelled.Token).GetAwaiter().GetResult();
            throw new IOException("Search ignored cancellation");
        }
        catch (OperationCanceledException) { }
        TestAssert.Equal("PDF", editor.SelectedText);
        editor.StartRecognition([1, 2], true);
        editor.OpenDocument(copy);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        TestAssert.Equal(2, editor.FindTextAsync("扫描文字").GetAwaiter().GetResult()?.PageNumber);
        TestAssert.Equal("扫描文字", editor.SelectedText);
        TestAssert.True(!editor.HasPageRecognition(1) && !editor.HasPageRecognition(2) && !editor.IsOcrBusy);
        TestAssert.True(!editor.HasUnsavedChanges && before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
    }

    private static void WriteProtection(string path)
    {
        var properties = new WriterProperties().SetStandardEncryption(null, Encoding.UTF8.GetBytes("test-owner-password"),
            EncryptionConstants.ALLOW_PRINTING, EncryptionConstants.ENCRYPTION_AES_128);
        using (var file = new PdfDocument(new PdfWriter(path, properties))) file.AddNewPage();
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        editor.EnterPdfEditing();
        TestAssert.True(!editor.IsPdfEditing && editor.RecognitionMessage.Contains("加密"), editor.RecognitionMessage);
        TestAssert.True(!editor.CanRememberOcr && !editor.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        TestAssert.True(!editor.RememberOcrResults && editor.RecognitionMessage.Contains("加密"));
        var copy = Path.ChangeExtension(path, "export.pdf");
        TestAssert.True(!editor.ExportSearchableAsync(copy).GetAwaiter().GetResult() && !File.Exists(copy));
        try
        {
            new PdfHandwritingPersistenceService().SaveEditableState(path, new(path, []));
            throw new IOException("Unintended write to a protected document.");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("加密")) { }
        TestAssert.True(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
    }
}
