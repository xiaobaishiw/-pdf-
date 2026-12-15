using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioBoundsTests
{
    private static readonly PdfTextStyle Arial = PdfTextStyle.Default with { Family = "Arial", Size = 14 };

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-edit-");
        try
        {
            var failures = new List<string>();
            foreach (var check in new Action<EditorViewModel, string>[]
                { EmptyBox, ExistingText, BlankSpace, PageEdge, NativeBottom, NeighborMark })
            {
                var path = Path.Combine(temp.FullName, check.Method.Name + ".pdf");
                using (var pdf = new PdfDocument(new PdfWriter(path)))
                {
                    var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
                    new PdfCanvas(page).BeginText().SetFontAndSize(PdfFontFactory.CreateFont(StandardFonts.HELVETICA), 12)
                        .MoveText(150, 688).ShowText("Neighbor").EndText().Release();
                    if (check.Method.Name == nameof(NativeBottom))
                        new PdfCanvas(page).BeginText().SetFontAndSize(PdfFontFactory.CreateFont(StandardFonts.HELVETICA), 12)
                            .MoveText(30, 1.5).ShowText("BOTTOM").EndText().Release();
                    pdf.AddNewPage();
                }
                var vm = new EditorViewModel();
                vm.OpenDocument(path);
                vm.EnterPdfEditing();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
                try { check(vm, path); }
                catch (Exception ex)
                {
                    Console.WriteLine($"FAIL {check.Method.Name}: {ex.Message} [{vm.RecognitionMessage}]");
                    failures.Add($"{check.Method.Name}: {ex}");
                }
            }
            TestAssert.True(failures.Count == 0, string.Join("\n", failures));
        }
        finally { temp.Delete(true); }
    }

    private static void Place(EditorViewModel vm, string text, Rect bounds)
    {
        vm.BeginAddText(text);
        vm.PlaceText(bounds.TopLeft);
        vm.SetDraftPosition(bounds);
        vm.UpdateDraft(text, Arial);
    }

    private static void Apply(EditorViewModel vm)
    {
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
    }

    private static void EmptyBox(EditorViewModel vm, string path)
    {
        var bytes = File.ReadAllBytes(path);
        Place(vm, "", new Rect(50, 55, 200, 30));
        Apply(vm);
        TestAssert.True(!vm.HasEditTarget && !vm.HasUnsavedChanges);
        Place(vm, " \n　", new Rect(20, 150, 200, 30));
        TestAssert.True(!vm.HasDraftChanges);
        vm.BeginAddText();
        TestAssert.True(vm.IsPlacingText);
        vm.PlaceText(new(200, 200));
        vm.UpdateDraft("先输入", Arial);
        TestAssert.True(vm.HasDraftChanges);
        vm.UpdateDraft("", Arial with { Bold = true });
        TestAssert.True(!vm.HasUnsavedChanges);
        vm.SelectPage(2);
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.Equal(2, vm.CurrentPageNumber);
        TestAssert.True(!vm.HasEditTarget);
        Place(vm, "\t", new Rect(60, 20, 120, 25));
        vm.FinishEditing();
        TestAssert.True(!vm.IsPdfEditing && !vm.HasUnsavedChanges && vm.Studio.Boxes.Count == 0);
        TestAssert.True(File.ReadAllBytes(path).SequenceEqual(bytes));
    }

    private static void ExistingText(EditorViewModel vm, string path)
    {
        var before = File.ReadAllBytes(path);
        var native = vm.EditBlocks.Single(b => b.TextBox?.Text == "Neighbor");
        TestAssert.True(vm.SelectEditBlock(native), native.ReadOnlyReason);
        vm.UpdateDraft("", Arial);
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult());
        TestAssert.True(vm.RecognitionMessage.Contains("删除") && !vm.RecognitionMessage.Contains("宽度"));
        TestAssert.True(vm.HasDraftChanges && vm.CanRemoveEdit);
        vm.CancelEditStep();
        TestAssert.True(!vm.HasUnsavedChanges && vm.RecognitionMessage == "");
        TestAssert.True(vm.SelectEditBlock(native));
        vm.UpdateDraft("Neighbor", native.TextBox!.Style, []);
        TestAssert.True(!vm.HasDraftChanges);
        vm.CancelEditStep();
        Place(vm, new string('a', 100001), new Rect(10, 200, 250, 20));
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult());
        TestAssert.True(vm.RecognitionMessage.Contains("100000") && !vm.RecognitionMessage.Contains("删除"));
        vm.CancelEditStep();
        TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)));
    }

    private static void BlankSpace(EditorViewModel vm, string path)
    {
        Place(vm, "Left", new Rect(30, 100, 225, 30));
        Apply(vm);
        Place(vm, "Mid", new Rect(93, 100, 55, 30));
        Apply(vm);
        Place(vm, "Overlap", new Rect(146, 100, 150, 30));
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult());
        TestAssert.True(vm.HasDraftChanges && vm.RecognitionMessage.Contains("相邻"));
        vm.CancelEditStep();
        vm.FinishEditing();
        vm.SaveDocument();
        var reopened = new EditorViewModel();
        reopened.OpenDocument(path);
        var text = string.Concat(reopened.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Select(l => l.Text));
        TestAssert.True(text.Contains("Left") && text.Contains("Mid") && text.Contains("Neighbor") && !text.Contains("Overlap"), text);
    }

    private static void PageEdge(EditorViewModel vm, string path)
    {
        Place(vm, "TEST\n", new Rect(10, 785, 130, 15));
        Apply(vm);
        Place(vm, "First\nSecond", new Rect(150, 785, 150, 15));
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult());
        TestAssert.True(vm.RecognitionMessage.Contains("本页") && vm.HasDraftChanges);
        vm.UpdateDraft("TEST", Arial with { Background = Colors.LightBlue });
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult(), "A painted background must fit too.");
        vm.UpdateDraft("ggg", Arial);
        TestAssert.True(vm.RecognitionMessage == "");
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult(), "Real letter descenders must fit.");
        vm.SetDraftPosition(new Rect(150, 786, 150, 14));
        vm.UpdateDraft("TEST", Arial with { Underline = true });
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult(), "An underline must stay on the page.");
        vm.UpdateDraft("TEST", Arial);
        Apply(vm);
        vm.FinishEditing();
        vm.SaveDocument();
        var reopened = new EditorViewModel();
        reopened.OpenDocument(path);
        TestAssert.Equal(2, reopened.Studio.Boxes.Count);
    }

    private static void NativeBottom(EditorViewModel vm, string path)
    {
        var native = vm.EditBlocks.Single(b => b.TextBox?.Text == "BOTTOM");
        TestAssert.True(native.Bounds.Bottom > 800 && vm.SelectEditBlock(native), "Expected an overhanging font descent.");
        vm.UpdateDraft("TEST", vm.BoxDraft!.Style);
        Apply(vm);
        TestAssert.True(vm.Studio.Boxes.Single().Bounds.Bottom <= 800);
        vm.FinishEditing();
        vm.SaveDocument();
        var reopened = new EditorViewModel();
        reopened.OpenDocument(path);
        TestAssert.True(reopened.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Any(l => l.Text == "TEST"));
    }

    private static void NeighborMark(EditorViewModel vm, string path)
    {
        vm.FinishEditing();
        var index = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var line = index.Lines.Single();
        vm.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[^1].Quad.Center, index.Space.Size).GetAwaiter().GetResult();
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        var points = vm.Studio.Marks.Single().Points.ToArray();
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        Place(vm, "A", new Rect(30, 100, 225, 30));
        Apply(vm);
        bool Select() => vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox?.Text == "A"));
        TestAssert.True(Select());
        vm.UpdateDraft("This line would cover the neighboring text", Arial);
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult());
        vm.UpdateDraft("A", Arial);
        vm.SetDraftPosition(new Rect(40, 100, 230, 30));
        Apply(vm);
        TestAssert.True(points.SequenceEqual(vm.Studio.Marks.Single().Points));
        TestAssert.True(Select() && vm.DeleteEditAsync().GetAwaiter().GetResult());
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.True(points.SequenceEqual(vm.Studio.Marks.Single().Points));
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.Equal("A", vm.Studio.Boxes.Single().Text);
        TestAssert.True(vm.Redo());
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.FinishEditing();
        vm.SaveDocument();
        var reopened = new EditorViewModel();
        reopened.OpenDocument(path);
        TestAssert.True(points.SequenceEqual(reopened.Studio.Marks.Single().Points));
        TestAssert.Equal("Neighbor", reopened.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Single().Text);
    }
}
