using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using PageSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioParagraphTests
{
    internal static void CreateParagraphs(string path)
    {
        using var pdf = new PdfDocument(new PdfWriter(path));
        var normal = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        var mono = PdfFontFactory.CreateFont(StandardFonts.COURIER);
        var canvas = new PdfCanvas(pdf.AddNewPage(new PageSize(660, 400)));
        void Text(string text, int x, int y, PdfFont font, int size = 16)
        {
            canvas.BeginText().SetFontAndSize(font, size).MoveText(x, y).ShowText(text).EndText();
        }
        canvas.SetFillColorRgb(.12f,.25f,.45f);
        Text("Reading workshop", 42, 340, bold, 26);
        canvas.SetStrokeColorRgb(.7f,.8f,.9f).SetLineWidth(1).MoveTo(42,320).LineTo(610,320).Stroke();
        canvas.SetFillColorRgb(.1f,.15f,.24f);
        Text("Select the last words of this line", 42, 270, normal);
        canvas.SetFillColorRgb(.02f,.33f,.54f);
        Text("and the start of the next.", 42, 246, bold);
        canvas.SetFillColorRgb(.1f,.15f,.24f);
        Text("Keep this note.", 415, 270, normal);
        Text("A separate column.", 415, 246, normal);
        Text("12. A distinct list entry", 42, 96, normal);
        canvas = new PdfCanvas(pdf.AddNewPage(new PageSize(660,400)));
        canvas.SaveState().Rectangle(30,264,260,24).Clip().EndPath();
        Text("First table cell", 42, 270, normal);
        canvas.RestoreState();
        canvas.SaveState().Rectangle(30,240,260,24).Clip().EndPath();
        Text("Second table cell", 42, 246, normal);
        canvas.RestoreState();
        Text("for (i = 0; i < 3; i++)", 42, 180, mono);
        Text("    print(i)", 42, 156, mono);
    }

    public static void Run()
    {
        ReflowAndWrap();
        InsetColumnSelection();
        var folder = Directory.CreateTempSubdirectory("inkboard-paragraphs-");
        try
        {
            var path = Path.Combine(folder.FullName, "mixed.pdf");
            CreateParagraphs(path);
            StudioInlineTests.CopySample(path, "paragraph-before");
            var original = File.ReadAllBytes(path);
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var first = page.Lines.Single(l => l.Text.StartsWith("Select"));
            var last = page.Lines.Single(l => l.Text.StartsWith("and"));
            vm.SelectTextAsync(1, first.Atoms[^9].Quad.Center, last.Atoms[6].Quad.Center, page.Space.Size).GetAwaiter().GetResult();
            vm.EditSelectedText();
            void Wait()
            {
                vm.ContentPreview.GetAwaiter().GetResult();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
            }
            Wait();
            var joined = vm.EditTarget;
            TestAssert.True(joined?.JoinedIds?.Count == 2, $"Expected a verified joined target: {vm.RecognitionMessage} / {vm.SelectedText}");
            var box = vm.BoxDraft!;
            TestAssert.True(box.Replaces.Count == 2 && box.Formatting.Count == 1 && box.Formatting[0].Style.Bold &&
                box.Text.Substring(vm.InitialCharacter,vm.InitialLength) == "this line and the", box.Text);
            TestAssert.True(!vm.HasDraftChanges && !vm.CanUndo && !vm.CanFitOriginalWidth && vm.CanFitParagraph);
            var points = first.Atoms.Concat(page.Lines.First(l => l.Text.StartsWith("Keep")).Atoms).ToArray();
            TestAssert.True(PdfParagraphs.JoinSelection(vm.EditBlocks, new(1, "", [], points, [])) == null,
                "A cross-column selection must not be combined");
            var interleaved = new PdfEditBlock("graph",1,new(90,136,40,10),PdfBlockKind.Picture,null);
            TestAssert.True(PdfParagraphs.JoinSelection([..vm.EditBlocks, interleaved],
                new(1, "", [], [..first.Atoms, ..last.Atoms], [])) == null);
            var replacement = "Text can now flow across lines.\n字体、颜色和标点也会一起保留。";
            var mark = replacement.IndexOf('字');
            var emphasis = box.Formatting[0].Style with { Family = "Microsoft YaHei", Underline = true };
            vm.UpdateDraft(replacement, box.Style, [new(mark, 2, emphasis)]);
            vm.SetDraftSelection(0, replacement.Length);
            TestAssert.True(vm.FlowParagraph() && vm.BoxDraft!.Text == replacement.Replace("\n","") &&
                vm.InitialLength == replacement.Length - 1 && vm.BoxDraft.StyleAt(mark - 1) == emphasis);
            TestAssert.True(vm.SetParagraphSpacing(2) && vm.BoxDraft!.LineSpacing == 32);
            TestAssert.True(vm.Undo() && vm.BoxDraft!.LineSpacing == box.LineSpacing && vm.Undo() &&
                vm.BoxDraft!.Text == replacement && vm.InitialLength == replacement.Length);
            TestAssert.True(vm.Redo() && vm.Redo());
            TestAssert.True(vm.FitParagraphAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            var result = vm.BoxDraft!;
            var measure = PdfTextLayout.Create(result, new());
            TestAssert.True(measure.RowCount > 1 && measure.Height <= box.Height + .05 && result.Style.Size < box.Style.Size &&
                result.Formatting.Any(s => s.Style.Underline && s.Style.Bold));
            TestAssert.True(vm.Undo() && vm.BoxDraft!.Style == box.Style && vm.Redo() && vm.BoxDraft == result);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            TestAssert.True(vm.ReadHistory()!.Position == 1 && vm.Studio.Boxes.Single().Replaces.Count == 2);
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(!vm.HasUnsavedChanges && vm.Studio.Boxes.Count == 0 && vm.EditBlocks.Any(b => b.TextBox?.Text == first.Text));
            TestAssert.True(vm.Redo());
            Wait();
            TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
            vm.FinishEditing();
            vm.SaveDocument();
            StudioInlineTests.CopySample(path, "paragraph-after");
            vm.OpenDocument(path);
            vm.EnterPdfEditing();
            Wait();
            var reopened = vm.EditBlocks.Single(b => b.TextBox?.Text == result.Text).TextBox!;
            TestAssert.True(reopened.LineSpacing == result.LineSpacing && reopened.Formatting.SequenceEqual(result.Formatting));
            TestAssert.True(vm.EditBlocks.Any(b => b.TextBox?.Text.Contains("Keep this note.") == true) &&
                !vm.EditBlocks.Any(b => b.TextBox?.Text.Contains("the last words") == true));
            vm.SelectPage(2);
            Wait();
            var lines = vm.EditBlocks.Where(b => b.TextBox != null).OrderBy(b=>b.Bounds.Top).ToArray();
            TestAssert.True(lines.Length == 4 && lines.All(b => b.Editable));
            foreach (var i in new[]{0,2})
            {
                var atoms = lines.Skip(i).Take(2).SelectMany(b => b.SourceLines).SelectMany(l => l.Atoms).ToArray();
                TestAssert.True(PdfParagraphs.JoinSelection(lines, new(2, "", [], atoms, [])) == null);
            }
            // Jumping from a later page should end on the page that owns
            // the selected action, and a pending draft must return with it.
            vm.SelectPage(1);
            Wait();
            vm.BeginAddText("Note on the first page");
            vm.PlaceText(new(40,340));
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
            Wait();
            vm.SelectPage(2);
            Wait();
            vm.BeginAddText("Second page");
            vm.PlaceText(new(40,310));
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
            Wait();
            var note = vm.EditBlocks.Single(b => b.TextBox?.Text == "Second page");
            TestAssert.True(vm.SelectEditBlock(note));
            vm.UpdateDraft("Second page draft", vm.BoxDraft!.Style);
            var timeline = vm.ReadHistory()!;
            TestAssert.True(timeline.Position == 3 && vm.GoToHistory(timeline,1));
            Wait();
            TestAssert.True(vm.CurrentPageNumber == 1 && vm.Studio.Boxes.Any(b => b.Text.StartsWith("Note")) &&
                vm.Studio.Boxes.All(b => b.PageNumber == 1) && vm.CanRedo && !vm.HasEditTarget);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!,3));
            Wait();
            TestAssert.True(vm.CurrentPageNumber == 2 && vm.BoxDraft?.Text == "Second page draft");
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!,0));
            Wait();
            TestAssert.True(vm.CurrentPageNumber == 1 && !vm.HasUnsavedChanges && vm.CanRedo);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!,2));
            Wait();
            TestAssert.True(vm.CurrentPageNumber == 2 && vm.Studio.Boxes.Any(b => b.Text == "Second page"));
            TestAssert.True(vm.Redo() && vm.BoxDraft?.Text == "Second page draft");
            Console.WriteLine("PARAGRAPH multi-page jumps with pending drafts and saved baseline OK");
            Console.WriteLine($"PARAGRAPH mixed spans, cross-line, cells, code, marks, undo and reopen OK: {measure.RowCount} rows");
        }
        finally { folder.Delete(true); }
    }

    private static void InsetColumnSelection()
    {
        static TextLine Row(string value, Rect rect) => new(value.Select((ch,i) =>
        {
            var g = new Rect(rect.X + rect.Width * i / value.Length, rect.Y, rect.Width / value.Length, rect.Height);
            return new TextAtom(ch.ToString(), new(g.TopLeft, g.TopRight, g.BottomLeft, g.BottomRight), TextOrigin.Native);
        }).ToArray());
        var first = Row("First line", new(10,10,96,13));
        var last = Row("Second line", new(10,28,96,13));
        var right = Row("Sidebar", new(128,14,57,10));
        var rightTail = Row("Notes", new(128,26,50,10));
        var bridge = Row("Another full width row", new(10,45,187,13));
        var index = new PageTextIndex(new(0,0,220,95,0), [first,right,last,rightTail,bridge]);
        var a = first.Atoms[0].Quad.Center;
        var b = last.Atoms[^1].Quad.Center;
        var range = index.Select(1,a,b)!;
        TestAssert.True(range.Lines.Count == 2 && range.Text == first.Text + Environment.NewLine + last.Text,range.Text);
        TestAssert.Equal(range.Text, index.Select(1,b,a)!.Text);
        TestAssert.True(index.Select(1,a,rightTail.Atoms[^1].Quad.Center)!.Text.Contains("Sidebar"));
        TestAssert.True(index.Between(1,new(0,0),new(3,5))!.Text.Contains("Sidebar"));
        var all = index.Within(1, new(0,0,220,95))!;
        TestAssert.True(all.Lines.Count == 5 && all.Text.Contains("Sidebar") && all.Text.Contains("Notes"));
    }

    private static void ReflowAndWrap()
    {
        var style = PdfTextStyle.Default;
        var text = "First line\ncontinues now.\n\n第一行\n第二行\n12. 新项目\n• Next\n  indent";
        var box = new PdfTextBox("wrap", 1, text, 25, 50, 140, 180, style);
        var flow = PdfParagraphs.Flow(box,0,0);
        TestAssert.True(flow.Box.Text == "First line continues now.\n\n第一行第二行\n12. 新项目\n• Next\n  indent", flow.Box.Text);
        var start = text.IndexOf('第');
        var part = PdfParagraphs.Flow(box, start, 7);
        TestAssert.True(part.Box.Text.StartsWith("First line\n") && part.Start == start && part.Length == 6);
        TestAssert.True(PdfParagraphs.Flow(box with { Style = style with { Family = "Consolas" } }, 0, 0).Box.Text == text);
        var fonts = new PdfEditFonts();
        double Width(string s) => PdfTextLayout.Create(box with { Width = 500, Text = s }, fonts).Width;
        string[] Rows(string s, double width) => PdfTextLayout.Create(box with { Text = s, Width = width }, fonts).RowText.ToArray();
        TestAssert.True(Rows("small frame", Width("small")).First() == "small");
        TestAssert.True(Rows("small frame", Width("small")).All(r => !r.StartsWith(" ")));
        TestAssert.True(Rows("Fine lines, too", Width("Fine lines")).Any(r => r.Contains("lines,")));
        var chinese = Rows("中英文（混排），保持标点。", Width("汉汉汉汉"));
        TestAssert.True(chinese.All(row => !row.EndsWith('（') && !"），。".Contains(row[0])));
        TestAssert.True(Rows("one\n\nsecond", 160).Length == 3);
        Console.WriteLine("PARAGRAPH CJK punctuation, English wrapping, blank lines and list boundaries OK");
    }
}
