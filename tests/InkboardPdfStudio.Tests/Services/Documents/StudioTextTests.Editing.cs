using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    private static void SearchableCopy(EditorViewModel editor, string path)
    {
        var copy = Path.ChangeExtension(path, "searchable.pdf");
        var selection = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var line = selection.Lines.First(l => l.Text.Contains("离线识别"));
        editor.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[1].Quad.Center, selection.Space.Size).GetAwaiter().GetResult();
        TestAssert.Equal("离线", editor.SelectedText);
        TestAssert.True(editor.CorrectOcrSelection("本地"));
        TestAssert.True(editor.Undo() && !editor.HasUnsavedChanges);
        TestAssert.True(editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Any(l => l.Text.Contains("离线识别")));
        TestAssert.True(editor.Redo() && !editor.HasUnsavedChanges);
        TestAssert.True(!editor.ExportSearchableAsync(path).GetAwaiter().GetResult());
        TestAssert.True(editor.ExportSearchableAsync(copy).GetAwaiter().GetResult(), editor.RecognitionMessage);
        TestAssert.True(!editor.HasUnsavedChanges);
        using var file = new PdfDocument(new PdfReader(copy));
        TestAssert.Equal(1, file.GetAssociatedFiles().Size());
        TestAssert.Equal(1, file.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Count);
        var read = PdfPageAnalysis.Read(file.GetPage(1), default);
        var full = string.Join("|", read.Lines.Select(l => l.Text));
        Console.WriteLine("OCRTEST exported " + full);
        TestAssert.True(full.Contains("本地识别中文") && full.Contains("圖片資訊") && full.Contains("Offline image"), full);
        TestAssert.Equal(1, read.Lines.Count(l => l.Text.Contains("Inkboard PDF")));
        TestAssert.Equal(2, read.Images.Count);
        var written = read.Lines.First(l => l.Text.Contains("本地识别"));
        TestAssert.True(written.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr));
        for (var i = 0; i < line.Atoms.Count; i++)
            TestAssert.True((line.Atoms[i].Quad.Center - written.Atoms[i].Quad.Center).Length < .5, "Misaligned OCR text");
        var reopened = new EditorViewModel();
        reopened.OpenDocument(copy);
        reopened.StartRecognition([1]);
        reopened.ActiveRecognition.GetAwaiter().GetResult();
        var merged = reopened.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.Equal(read.Lines.Count, merged.Lines.Count);
        TestAssert.True(!merged.Lines.Any(l => l.HasOcr), "Existing invisible layer duplicated.");
        CopyFixture(path, "original");
        CopyFixture(copy, "searchable");
    }

    private static void CopyFixture(string path, string suffix)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } samples)
        {
            Directory.CreateDirectory(samples);
            File.Copy(path, Path.Combine(samples, $"test-{suffix}.pdf"), true);
        }
    }

    private static void ContentRoundTrip(string path)
    {
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(vm.IsPdfEditing && vm.IsSinglePageMode);
        Console.WriteLine("OCRTEST blocks " + string.Join(" | ", vm.EditBlocks.Select(b => b.Kind + "/" + b.ReadOnlyReason)));
        var native = vm.EditBlocks.Single(b => b.TextBox?.Text == "Inkboard PDF Studio");
        TestAssert.True(native.Editable, native.ReadOnlyReason);
        TestAssert.True(vm.SelectEditBlock(native));
        var style = vm.BoxDraft!.Style with { Size = 18, Family = "Arial" };
        vm.SetDraftPosition(new(48, 50, 355, 34));
        vm.UpdateDraft("New title 中文 2026", style,
            [new TextStyleSpan(4, 5, style with { Bold = true, Italic = true, Background = Colors.LightGreen, Underline = true })]);
        var result = vm.ApplyEditAsync().GetAwaiter().GetResult();
        TestAssert.True(result, vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.True(vm.HasUnsavedChanges);
        string Read() => string.Join("\n", vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Select(l => l.Text));
        Console.WriteLine("OCRTEST edited " + Read());
        TestAssert.True(Read().Contains("New title") && Read().Contains("中文") && !Read().Contains("Inkboard"), Read());
        vm.SaveDocument();
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.True(Read().Contains("Inkboard PDF Studio"));
        vm.SaveDocument();
        TestAssert.True(vm.Redo());
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(!Read().Contains("Inkboard"));
        var picture = vm.EditBlocks.First(b => b.Kind == PdfBlockKind.Picture);
        TestAssert.True(vm.SelectEditBlock(picture), picture.ReadOnlyReason);
        vm.SetDraftPosition(new(47, 180, 425, 78));
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        vm.BeginAddText();
        vm.PlaceText(new(52, 554));
        vm.SetDraftPosition(new(52, 554, 175, 24));
        vm.UpdateDraft("新增文本框 Line 1\n繁體中文測試 extra long line 2026", PdfTextStyle.Default);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.FinishEditing();
        TestAssert.True(!vm.IsPdfEditing && vm.IsContinuousPageMode);
        TestAssert.Equal(2, vm.Studio.Boxes.Count);
        TestAssert.True(vm.Studio.Boxes[1].Height > 32);
        vm.SaveDocument();
        vm.SaveDocument();
        CopyFixture(path, "edited");
        using (var saved = new PdfDocument(new PdfReader(path)))
        {
            var analysis = PdfPageAnalysis.Read(saved.GetPage(1), default);
            TestAssert.True(Math.Abs(analysis.Images[0].Quad.Bounds.X - 47) < .05);
            TestAssert.True(Math.Abs(analysis.Images[0].Quad.Bounds.Y - 180) < .05);
            TestAssert.True(analysis.Runs.Any(r => r.Text.Contains("title") && r.Font.Contains("Bold")));
            TestAssert.True(!analysis.Runs.Any(r => r.Text.Contains("Inkboard")));
            TestAssert.Equal(2, saved.GetPage(1).GetAnnotations().Count);
        }
        vm.OpenDocument(path);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        var changed = vm.EditBlocks.Single(b => b.TextBox?.Text.StartsWith("New title") == true);
        TestAssert.True(vm.SelectEditBlock(changed), changed.ReadOnlyReason);
        TestAssert.Equal(1, vm.BoxDraft!.Formatting.Count);
        vm.UpdateDraft("After reopening", style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        vm.SaveDocument();
        TestAssert.True(Read().Contains("After reopening") && !Read().Contains("New title"));
        vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox?.Text.StartsWith("新增") == true));
        TestAssert.True(vm.DeleteEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.SaveDocument();
        vm.OpenDocument(path);
        TestAssert.Equal(1, vm.Studio.Boxes.Count);
        TestAssert.True(!Read().Contains("新增文本"));
    }

    private static void ExternalSaveConflict(string path)
    {
        var a = new EditorViewModel();
        var b = new EditorViewModel();
        a.OpenDocument(path);
        b.OpenDocument(path);
        var index = a.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var line = index.Lines[0];
        a.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[2].Quad.Center, index.Space.Size).GetAwaiter().GetResult();
        a.ApplyTextMark(PdfTextMarkKind.StrikeOut);
        a.SaveDocument();
        var before = File.ReadAllBytes(path);
        try
        {
            b.SaveDocument();
            throw new Exception("A stale snapshot overwrote the last saved version.");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("其他程序")) { }
        TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)));
    }

    private static void PageOperations(string path)
    {
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        var original = editor.Studio.Boxes.Single();
        void Verify(int page, double dx = 0)
        {
            TestAssert.Equal(page, editor.Studio.Marks.Single().PageNumber);
            TestAssert.Equal(page, editor.Studio.Boxes.Single().PageNumber);
            TestAssert.True(Math.Abs(original.X + dx - editor.Studio.Boxes.Single().X) < .01);
            using var saved = new PdfDocument(new PdfReader(path));
            for (var i = 1; i <= saved.GetNumberOfPages(); i++)
            {
                var current = saved.GetPage(i);
                TestAssert.Equal(i == page ? 1 : 0, current.GetAnnotations().Count(a =>
                    a.GetName()?.ToUnicodeString().StartsWith("Inkboard:Text:") == true));
                var analysis = PdfPageAnalysis.Read(current, default);
                TestAssert.Equal(i == page, analysis.Lines.Any(l => l.Text.Contains("After reopening")));
                if (i == page) TestAssert.True(Math.Abs(analysis.Lines[0].Bounds.Left - original.X - dx) < .1);
            }
        }
        editor.MovePageTransactionalAsync(1, 2).GetAwaiter().GetResult();
        Verify(2);
        editor.InsertBlankPageTransactionalAsync(1, 600, 800).GetAwaiter().GetResult();
        TestAssert.Equal(3, editor.TotalPages);
        Verify(3);
        editor.DeletePageTransactionalAsync(1).GetAwaiter().GetResult();
        Verify(2);
        editor.SelectPage(2);
        editor.AddWhiteMarginAsync(40, "left", Colors.White, false).GetAwaiter().GetResult();
        Verify(2, 40);
    }
}
