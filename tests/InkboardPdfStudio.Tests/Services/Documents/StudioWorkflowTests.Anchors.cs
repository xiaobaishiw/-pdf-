using System.IO;
using System.Windows;
using iText.IO.Font.Constants;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Font;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioWorkflowTests
{
    private static void Select(EditorViewModel editor, string name)
    {
        var index = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var row = index.Lines.First(l => l.Text.Contains(name));
        var offset = row.Text.IndexOf(name, StringComparison.Ordinal);
        editor.SelectTextAsync(1, row.Atoms[offset].Quad.Center, row.Atoms[offset + name.Length - 1].Quad.Center, index.Space.Size)
            .GetAwaiter().GetResult();
        TestAssert.Equal(name, editor.SelectedText);
    }

    private static void CheckMark(EditorViewModel editor, string name)
    {
        var index = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var quads = editor.Studio.Marks.Single().Quads(index.Space).ToArray();
        var covered = string.Concat(index.Lines.SelectMany(l => l.Atoms)
            .Where(a => !a.IsSpace && quads.Any(q => q.Contains(a.Quad.Center))).Select(a => a.Value));
        TestAssert.Equal(name, covered);
    }

    private static void NativeImageMove(string path)
    {
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        Select(editor, "识别");
        editor.ApplyTextMark(PdfTextMarkKind.Highlight);
        CheckMark(editor, "识别");
        editor.EnterPdfEditing();
        editor.ActiveEditLoad.GetAwaiter().GetResult();
        var picture = editor.EditBlocks.First(b => b.Kind == PdfBlockKind.Picture);
        TestAssert.True(editor.SelectEditBlock(picture), picture.ReadOnlyReason);
        editor.SetDraftPosition(new(80, 105, 380, 75));
        TestAssert.True(editor.ApplyEditAsync().GetAwaiter().GetResult(), editor.RecognitionMessage);
        editor.ContentPreview.GetAwaiter().GetResult();
        CheckMark(editor, "识别");
        TestAssert.True(editor.Undo());
        editor.ContentPreview.GetAwaiter().GetResult();
        CheckMark(editor, "识别");
        TestAssert.True(editor.Redo());
        editor.ContentPreview.GetAwaiter().GetResult();
        CheckMark(editor, "识别");
        editor.FinishEditing();
        editor.SaveDocument();
        editor.OpenDocument(path);
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        CheckMark(editor, "识别");
    }

    private static void ReflowAndProtection(string path)
    {
        using (var file = new PdfDocument(new PdfWriter(path)))
        {
            var page = file.AddNewPage();
            var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
            var canvas = new PdfCanvas(page);
            void Write(int x, int y, string text) => canvas.BeginText().SetFontAndSize(font, 12).MoveText(x, y).ShowText(text).EndText();
            Write(40, 762, "A paragraph can wrap");
            Write(40, 746, "in a second row");
            Write(321, 762, "The second column");
            Write(321, 746, "must stay separate.");
            canvas.SaveState().Rectangle(25, 450, 500, 100).Clip().EndPath();
            Write(40, 505, "Clipped paragraph");
            canvas.RestoreState();
            Write(40, 373, "Under a link");
            page.AddAnnotation(new PdfLinkAnnotation(new iText.Kernel.Geom.Rectangle(40, 370, 95, 15)));
        }
        var editor = new EditorViewModel();
        editor.OpenDocument(path);
        var first = editor.FindTextAsync("second").GetAwaiter().GetResult()!;
        var other = editor.FindTextAsync("second").GetAwaiter().GetResult()!;
        TestAssert.True(first.Quads[0].Center.X < other.Quads[0].Center.X);
        var back = editor.FindTextAsync("second", true).GetAwaiter().GetResult()!;
        TestAssert.Equal(first.Quads[0], back.Quads[0]);
        Select(editor, "second");
        editor.ApplyTextMark(PdfTextMarkKind.Underline);
        editor.EnterPdfEditing();
        editor.ActiveEditLoad.GetAwaiter().GetResult();
        var rows = editor.EditBlocks.Where(b => b.TextBox != null).ToArray();
        TestAssert.Equal(4, rows.Length);
        TestAssert.Equal(3, rows.Count(r => r.Editable));
        TestAssert.True(rows.Single(r => r.TextBox!.Text == "Clipped paragraph").Editable);
        TestAssert.True(!rows.Single(r => r.TextBox!.Text == "Under a link").Editable);
        var block = rows.Single(r => r.TextBox!.Text.StartsWith("A paragraph"));
        TestAssert.True(block.Editable && block.TextBox!.Text.Contains("wrap in a second"), block.TextBox!.Text);
        TestAssert.True(editor.SelectEditBlock(block));
        editor.SetDraftPosition(new(45, 118, 245, 34));
        editor.UpdateDraft("The paragraph can wrap in a second row", editor.BoxDraft!.Style);
        TestAssert.True(editor.ApplyEditAsync().GetAwaiter().GetResult(), editor.RecognitionMessage);
        editor.ContentPreview.GetAwaiter().GetResult();
        CheckMark(editor, "second");
        var index = editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.True(index.Lines.Any(l => l.Text.Contains("wrap in a second row")), string.Join("|", index.Lines.Select(l => l.Text)));
        editor.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(editor.SelectEditBlock(editor.EditBlocks.Single(b => b.TextBox?.Text.StartsWith("The paragraph") == true)));
        editor.SetDraftPosition(new(45, 118, 84, 34));
        editor.UpdateDraft(editor.BoxDraft!.Text, editor.BoxDraft.Style with { Size = 14 });
        TestAssert.True(editor.ApplyEditAsync().GetAwaiter().GetResult(), editor.RecognitionMessage);
        editor.ContentPreview.GetAwaiter().GetResult();
        CheckMark(editor, "second");
        editor.FinishEditing();
        editor.SaveDocument();
        editor.OpenDocument(path);
        CheckMark(editor, "second");
    }
}
