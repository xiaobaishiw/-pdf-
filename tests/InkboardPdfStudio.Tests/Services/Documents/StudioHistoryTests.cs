using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using PageSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    // A scan with two lines of red type, a thin separator close below the
    // second baseline, and unrelated text. No native text on the first sheet.
    internal static void CreateTitleSlide(string path, bool jpeg = false, bool overprint = false)
    {
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1016, 560));
            var ink = new SolidColorBrush(Color.FromRgb(211, 83, 52));
            void Type(string value, double x, double y, double size, Brush brush)
            {
                var text = new FormattedText(value, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                    new Typeface("Arial"), size, brush, 1);
                ctx.DrawText(text, new Point(x, y));
            }
            Type("INTRODUCTION TO COMPUTER", 43, 28, 54, ink);
            Type("ORGANIZATION", 43, 92, 54, ink);
            if (overprint)
                ctx.DrawLine(new Pen(Brushes.RoyalBlue, 3), new Point(186, 137), new Point(211, 110));
            ctx.DrawRectangle(ink, null, new Rect(33, 171, 918, 2));
            Type("CCIT4026", 43, 190, 36, new SolidColorBrush(Color.FromRgb(85, 89, 109)));
        }
        var bitmap = new RenderTargetBitmap(1016, 560, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        var bytes = Encode(bitmap);
        if (jpeg)
        {
            using var jpegFile = new MemoryStream();
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(jpegFile);
            bytes = jpegFile.ToArray();
        }
        using var pdf = new PdfDocument(new PdfWriter(path));
        var page = pdf.AddNewPage(new PageSize(762,420));
        var image = ImageDataFactory.Create(bytes);
        new PdfCanvas(page).AddImageFittedIntoRectangle(image, page.GetPageSize(), false);
        var next = pdf.AddNewPage(new PageSize(762,420));
        var content = new PdfCanvas(next);
        content.BeginText().SetFontAndSize(PdfFontFactory.CreateFont(StandardFonts.HELVETICA),24)
            .MoveText(50, 350).ShowText("Original title").EndText();
        content.AddImageFittedIntoRectangle(image, new iText.Kernel.Geom.Rectangle(60, 65, 254, 140), false);
    }
}

public static class StudioHistoryTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-draft-");
        try
        {
            var path = Path.Combine(temp.FullName, "history.pdf");
            StudioTextTests.CreateTitleSlide(path);
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.SelectPage(2);
            vm.SelectTool(EditorToolKind.Select);
            vm.EnterPdfEditing();
            void Wait()
            {
                vm.ContentPreview.GetAwaiter().GetResult();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
            }
            Wait();
            var original = File.ReadAllBytes(path);
            var block = vm.EditBlocks.Single(b => b.TextBox != null);
            TestAssert.True(vm.SelectEditBlock(block) && !vm.CanUndo && !vm.CanRedo, "Selecting alone created history");
            var start = vm.BoxDraft!;
            vm.UpdateDraft("New title", start.Style);
            var at = vm.DraftBounds;
            var moved = at;
            moved.Offset(42, 8);
            vm.SetDraftPosition(moved);
            var wide = moved;
            wide.Width += 110;
            vm.SetDraftPosition(wide);
            vm.UpdateDraft("New title", start.Style with { Bold = true, Italic = true, Size = 30 });
            var drafts = vm.ReadHistory()!;
            TestAssert.True(drafts.Steps.Count == 5 && drafts.Position == 4 && drafts.Steps[0].Saved &&
                drafts.Steps.Skip(1).Select(s => s.Action).SequenceEqual(["修改文字", "移动文本框", "调整文本框大小", "调整文字样式"]));
            TestAssert.True(vm.GoToHistory(drafts, 1) && vm.DraftBounds == at && vm.BoxDraft!.Text == "New title");
            TestAssert.True(!vm.GoToHistory(drafts, 2), "A stale popup navigated the history");
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 4) && vm.DraftBounds == wide && vm.BoxDraft!.Style.Bold);
            TestAssert.True(vm.CanUndo && vm.Undo() && vm.BoxDraft!.Style == start.Style && vm.DraftBounds == wide);
            TestAssert.True(vm.Undo() && vm.DraftBounds == moved);
            TestAssert.True(vm.Undo() && vm.DraftBounds == at && vm.BoxDraft!.Text == "New title");
            TestAssert.True(vm.Undo() && !vm.HasDraftChanges && !vm.HasUnsavedChanges && vm.BoxDraft == start);
            TestAssert.True(!vm.CanUndo && vm.CanRedo && vm.Redo() && vm.Redo() && vm.Redo() && vm.Redo());
            TestAssert.True(vm.BoxDraft!.Style is { Bold: true, Italic: true } && vm.DraftBounds == wide && !vm.CanRedo);
            TestAssert.True(vm.Undo());
            vm.UpdateDraft("New text", start.Style);
            TestAssert.True(!vm.CanRedo && !vm.Redo(), "A new edit must invalidate the previous future");
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            TestAssert.True(vm.CanUndo && !vm.HasEditTarget && vm.Studio.Boxes.Single().Text == "New text");
            var picture = vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture);
            TestAssert.True(vm.SelectEditBlock(picture), picture.ReadOnlyReason);
            var to = picture.Bounds;
            to.Offset(60, 10);
            vm.SetDraftPosition(to);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 0));
            Wait();
            TestAssert.True(vm.Studio.Boxes.Count == 0 && !vm.HasEditTarget && !vm.HasUnsavedChanges);
            var future = vm.ReadHistory()!;
            TestAssert.True(future.Steps.Skip(1).All(s => s.Future) && future.Position == 0);
            TestAssert.True(vm.GoToHistory(future, 2));
            Wait();
            TestAssert.True(vm.HasDraftChanges && vm.DraftBounds == to && vm.Studio.Boxes.Single().Text == "New text");
            TestAssert.True(vm.Undo() && vm.DraftBounds == picture.Bounds && !vm.HasDraftChanges && vm.CanRedo);
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.Studio.Boxes.Count == 0 && !vm.CanUndo && vm.CanRedo && !vm.HasUnsavedChanges);
            TestAssert.True(vm.Redo());
            Wait();
            TestAssert.True(vm.Redo() && vm.EditTarget?.Kind == PdfBlockKind.Picture && vm.DraftBounds == to);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            TestAssert.True(vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture).Bounds == to);
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture).Bounds == picture.Bounds);
            TestAssert.True(vm.Redo());
            Wait();
            vm.BeginAddText("Copied text");
            vm.PlaceText(new(50,140));
            TestAssert.True(vm.CanUndo && vm.Undo() && !vm.HasEditTarget && vm.CanRedo);
            TestAssert.True(vm.Redo() && vm.BoxDraft?.Text == "Copied text");
            vm.CancelEditStep();
            TestAssert.True(!vm.CanRedo && !vm.HasEditTarget);
            vm.BeginAddText();
            vm.PlaceText(new(50,140));
            var style = vm.BoxDraft!.Style;
            for (int i = 1; i <= 250; ++i) vm.UpdateDraft("Edit " + i, style);
            var count = 0;
            while (vm.HasDraftChanges && vm.Undo()) ++count;
            TestAssert.True(count is > 1 and <= 128 && vm.BoxDraft?.Text == "" && !vm.HasDraftChanges);
            vm.CancelEditStep();
            TestAssert.True(!vm.CanRedo && vm.CanUndo);
            TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)), "Preview wrote to the original PDF");
            vm.SaveDocument();
            var savedHistory = vm.ReadHistory()!;
            TestAssert.True(savedHistory.Position == 2 && savedHistory.Steps.Single(s => s.Saved).Current);
            TestAssert.True(vm.GoToHistory(savedHistory, 0) && vm.HasUnsavedChanges);
            Wait();
            TestAssert.True(vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture).Bounds == picture.Bounds);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 2));
            Wait();
            TestAssert.True(vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture).Bounds == to);
            TestAssert.True(!vm.HasUnsavedChanges && vm.Undo() && vm.HasUnsavedChanges);
            Wait();
            TestAssert.True(vm.Redo() && !vm.HasUnsavedChanges, "Returning to the saved PDF should clear the dirty flag");
            Wait();
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture).Bounds == picture.Bounds);
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.Studio.Boxes.Count == 0 && !vm.CanUndo && vm.HasUnsavedChanges);
            vm.SaveDocument();
            var previousDocument = vm.ReadHistory()!;
            vm.OpenDocument(path);
            TestAssert.True(!vm.GoToHistory(previousDocument, 1) && vm.ReadHistory()!.Steps.Count == 1);
            vm.SelectPage(2);
            var restored = vm.ReadTextPageAsync(2).GetAwaiter().GetResult()!;
            TestAssert.True(restored.Lines.Single().Text == "Original title" && !vm.CanUndo && !vm.CanRedo);
            Console.WriteLine("HISTORY native formatting, movement, resize, picture, insertion, branch, save & undo OK");
            LayerTimeline(path);
            ScanTimeline(temp.FullName);
            KeepOverprint(temp.FullName);
            RemainingRowsAfterSave(temp.FullName);
        }
        finally { temp.Delete(true); }
    }

    private static void RemainingRowsAfterSave(string folder)
    {
        // Per-row conversion must still be available on the rows left in the
        // same image after a lossless rewrite and a completely fresh session.
        var path = Path.Combine(folder, "remaining-rows.pdf");
        StudioTextTests.CreateTitleSlide(path, jpeg: true);
        var converted = 0;
        foreach (var word in new[] { "INTRODUCTION", "ORGANIZATION" })
        {
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var row = page.Lines.Single(l => l.HasOcr && l.Text.Contains(word));
            TestAssert.True(page.Lines.Count(l => !l.HasOcr) == converted && page.Lines.Count == 3);
            vm.SelectTextAsync(1, row.Atoms[0].Quad.Center, row.Atoms[^1].Quad.Center, page.Space.Size)
                .GetAwaiter().GetResult();
            TestAssert.True(vm.EditScanLineAsync(convert: true).GetAwaiter().GetResult(), vm.RecognitionMessage);
            TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Text == row.Text);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            vm.FinishEditing();
            vm.SaveDocument();
            converted++;
            TestAssert.True(vm.Studio.Boxes.Count == converted && !vm.HasUnsavedChanges && vm.CanUndo);
            TestAssert.True(vm.Undo() && vm.Studio.Boxes.Count == converted - 1 && vm.HasUnsavedChanges);
            vm.ContentPreview.GetAwaiter().GetResult();
            var undone = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.True(undone.Lines.Single(l => l.Text.Contains(word)).HasOcr);
            TestAssert.True(vm.Redo() && !vm.HasUnsavedChanges);
            vm.ContentPreview.GetAwaiter().GetResult();
        }
        var opened = new EditorViewModel();
        opened.OpenDocument(path);
        var reopened = opened.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.True(reopened.Lines.Count == 2 && reopened.Lines.All(l => !l.HasOcr));
        TestAssert.True(reopened.Lines.Count(l => l.Text.Contains("INTRODUCTION")) == 1 &&
            reopened.Lines.Count(l => l.Text.Contains("ORGANIZATION")) == 1);
        StudioInlineTests.CopySample(path, "title-reopened-rows");
        Console.WriteLine("HISTORY JPEG: convert first row, save, fresh session, convert next row, undo/redo and reopen OK");
    }

    private static void KeepOverprint(string folder)
    {
        var path = Path.Combine(folder, "overprint.pdf");
        StudioTextTests.CreateTitleSlide(path, jpeg: true, overprint: true);
        var original = File.ReadAllBytes(path);
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var originalState = vm.Studio;
        var title = page.Lines.OrderBy(l => l.Bounds.Y).Take(2).ToArray();
        TestAssert.True(title.Length == 2 && title[1].Bounds.Contains(new Point(145,94)));
        vm.SelectTextAsync(1, title[0].Atoms[0].Quad.Center, title[1].Atoms[^1].Quad.Center, page.Space.Size)
            .GetAwaiter().GetResult();
        TestAssert.True(vm.CanRequestScanEdit && !vm.EditScanLineAsync(convert:true).GetAwaiter().GetResult());
        TestAssert.True(!vm.HasEditTarget && !vm.IsPlacingText && !vm.CanUndo && !vm.HasUnsavedChanges &&
            ReferenceEquals(vm.Studio, originalState) && !vm.Studio.HasContent && File.ReadAllBytes(path).SequenceEqual(original));
        Console.WriteLine("HISTORY protected two-row JPEG with blue overprint: " + vm.RecognitionMessage);
    }

    private static void LayerTimeline(string path)
    {
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.SelectPage(2);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox?.Text == "Original title")));
        vm.UpdateDraft("Parent text", vm.BoxDraft!.Style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.FinishEditing();
        TestAssert.True(vm.AddCommentAnnotation(new Point(155,180)) != null);
        vm.CreateLayer("Child");
        TestAssert.True(vm.IsEmbeddedWhiteboardDocument);
        TestAssert.True(!vm.CanUndo && !vm.Undo(), "The child whiteboard must never undo parent PDF content");
        vm.BeginInteractiveEdit();
        vm.AddShapeAnnotation(new Rect(66,77,122,48));
        vm.EndInteractiveEdit();
        TestAssert.True(vm.CurrentPageShapeAnnotations.Count == 1 && vm.Undo());
        TestAssert.True(vm.CurrentPageShapeAnnotations.Count == 0 && !vm.CanUndo && vm.CanRedo);
        TestAssert.True(vm.Redo() && vm.CurrentPageShapeAnnotations.Count == 1);
        vm.CloseLayerEditor();
        TestAssert.True(vm.Studio.Boxes.Single().Text == "Parent text" && vm.CurrentPageShapeAnnotations.Count == 0);
        var layer = vm.DocumentLayers.Single();
        var id = layer.Id;
        TestAssert.True(layer.Content.Shapes?.Count == 1 && vm.CurrentPageCommentAnnotations.Single().LayerId == id);
        TestAssert.True(vm.Undo() && vm.DocumentLayers.Single().Content.Shapes?.Count is null or 0 &&
            vm.Studio.Boxes.Single().Text == "Parent text", "Leaving a layer should create one undoable edit");
        TestAssert.True(vm.Redo() && vm.DocumentLayers.Single().Content.Shapes?.Count == 1);
        vm.SelectPage(1);
        vm.RequestDeleteLayer(vm.DocumentLayers.Single());
        vm.ConfirmDeleteComment();
        TestAssert.True(vm.DocumentLayers.Count == 0 && vm.Undo() && vm.DocumentLayers.Single().Id == id);
        vm.SelectPage(2);
        TestAssert.True(vm.CurrentPageCommentAnnotations.Single().LayerId == id &&
            vm.DocumentLayers.Single().Content.Shapes?.Count == 1);
        TestAssert.True(vm.Redo() && vm.DocumentLayers.Count == 0);
        vm.SelectPage(2);
        TestAssert.True(vm.CurrentPageCommentAnnotations.Count == 0 && vm.Studio.Boxes.Single().Text == "Parent text");
        TestAssert.True(vm.Undo() && vm.Undo() && vm.Undo());
        TestAssert.True(vm.DocumentLayers.Count == 0 && vm.Studio.Boxes.Single().Text == "Parent text");
        TestAssert.True(vm.Undo() && !vm.CanUndo && !vm.HasUnsavedChanges);
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.True(vm.Studio.Boxes.Count == 0);
        Console.WriteLine("HISTORY isolated child whiteboard, parent edits and cross-page layer deletion OK");
    }

    private static void ScanTimeline(string folder)
    {
        var path = Path.Combine(folder,"compressed.pdf");
        var searchable = Path.Combine(folder,"search.pdf");
        StudioTextTests.CreateTitleSlide(path, jpeg: true);
        StudioInlineTests.CopySample(path, "title-jpeg-before");
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        PageTextIndex Index()
        {
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            return vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        }
        void Select(TextLine first, TextLine second) =>
            vm.SelectTextAsync(1, first.Atoms.First().Quad.Center, second.Atoms.Last().Quad.Center, Index().Space.Size)
                .GetAwaiter().GetResult();
        var page = Index();
        Console.WriteLine("HISTORY JPEG " + string.Join(" | ", page.Lines.Select(l => l.Text)));
        TestAssert.True(vm.ExportSearchableAsync(searchable).GetAwaiter().GetResult(), vm.RecognitionMessage);
        var title = page.Lines.Single(l => l.Text.Contains("INTRODUCTION"));
        var course = page.Lines.Single(l => l.Text.Contains("CCIT"));
        Select(title,course);
        TestAssert.True(!vm.EditScanLineAsync().GetAwaiter().GetResult() && !vm.HasUnsavedChanges &&
            !vm.IsPlacingText && !vm.IsPdfEditing && !vm.CanUndo, "Unrelated rows should never be erased");
        Select(title,title);
        TestAssert.True(vm.CorrectOcrSelection("INTRODUCTION TO COMPUTERS"));
        var corrected = Index().Lines.Single(l => l.Text.Contains("INTRODUCTION"));
        // Cross the OCR correction boundary with a pending draft on the redo stack.
        Select(corrected,Index().Lines.Single(l => l.Text.Contains("ORGANIZATION")));
        vm.EditSelectedText();
        Index();
        TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Text.StartsWith(corrected.Text), vm.RecognitionMessage);
        var preview = vm.DraftBounds;
        preview.Offset(15,185);
        vm.SetDraftPosition(preview);
        TestAssert.True(vm.Undo() && !vm.HasDraftChanges && vm.Undo() && !vm.CanUndo);
        TestAssert.True(Index().Lines.Any(l => l.Text == title.Text));
        TestAssert.True(vm.Redo() && Index().Lines.Any(l => l.Text == corrected.Text) && vm.CanRedo);
        TestAssert.True(vm.Redo() && vm.IsScanDraft && vm.DraftBounds == preview && !vm.CanRedo);
        vm.CancelEditStep();
        vm.FinishEditing();
        vm.SelectTool(EditorToolKind.Select);
        vm.SelectTextAsync(1, corrected.Atoms[0].Quad.Center,corrected.Atoms["INTRODUCTION".Length-1].Quad.Center, page.Space.Size)
            .GetAwaiter().GetResult();
        TestAssert.Equal("INTRODUCTION", vm.SelectedText);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        var originalMark = vm.Studio.Marks.Single().Quads(page.Space).Single().Bounds;
        TestAssert.True(vm.Studio.Marks.Count == 1);
        Select(corrected,Index().Lines.Single(l => l.Text.Contains("ORGANIZATION")));
        vm.EditSelectedText();
        Index();
        TestAssert.True(vm.HasTextDraft && vm.IsScanDraft && vm.BoxDraft!.Text.StartsWith(corrected.Text),vm.RecognitionMessage);
        var moved = vm.DraftBounds;
        moved.Offset(17,190);
        vm.SetDraftPosition(moved);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        TestAssert.True(Index().Lines.Count(l => l.Text.Contains("COMPUTERS")) == 1);
        var movedMark = vm.Studio.Marks.Single().Quads(page.Space).Single().Bounds;
        TestAssert.True(Math.Abs(movedMark.Y - originalMark.Y - 190) < 9 && Math.Abs(movedMark.X - originalMark.X - 17) < 6 &&
            movedMark.Width < moved.Width * .6, $"Word highlight drifted: {originalMark} -> {movedMark}");
        vm.SaveDocument();
        StudioInlineTests.CopySample(path, "title-jpeg-after");
        var edits = vm.ReadHistory()!;
        TestAssert.True(edits.Steps.Count == 4 && edits.Steps[1].Action == "校对 OCR 文字" &&
            edits.Steps[2].Action == "添加高亮" && edits.Steps[3].Action == "替换扫描文字");
        TestAssert.True(vm.GoToHistory(edits, 0) && Index().Lines.Any(l => l.Text == title.Text) &&
            vm.Studio.Boxes.Count == 0 && vm.Studio.Marks.Count == 0);
        TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 3) && Index().Lines.Count(l => l.Text == corrected.Text) == 1 &&
            vm.Studio.Marks.Single().Quads(page.Space).Single().Bounds == movedMark && !vm.HasUnsavedChanges);
        TestAssert.True(vm.Undo() && Index().Lines.Any(l => l.HasOcr && l.Text == corrected.Text) && vm.Studio.Boxes.Count == 0);
        TestAssert.True(vm.Studio.Marks.Single().Quads(page.Space).Single().Bounds == originalMark);
        TestAssert.True(vm.Undo() && vm.Studio.Marks.Count == 0);
        TestAssert.True(vm.Undo() && Index().Lines.Any(l => l.Text == title.Text) && !vm.CanUndo);
        TestAssert.True(vm.EditBlocks.Any(b => b.IsRecognition && b.Bounds == title.Bounds));
        TestAssert.True(vm.Redo() && Index().Lines.Any(l => l.Text == corrected.Text));
        TestAssert.True(vm.Redo() && vm.Studio.Marks.Count == 1);
        TestAssert.True(vm.Redo() && Index().Lines.Count(l => l.Text == corrected.Text) == 1 && !vm.CanRedo);
        TestAssert.True(vm.Studio.Marks.Single().Quads(page.Space).Single().Bounds == movedMark);
        vm.FinishEditing();
        vm.OpenDocument(searchable);
        vm.SelectTool(EditorToolKind.Select);
        var layer = Index();
        TestAssert.True(layer.Lines.Count(l => l.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr)) >= 2);
        Select(layer.Lines.First(l => l.Text.Contains("INTRODUCTION")),layer.Lines.First(l => l.Text.Contains("ORGANIZATION")));
        vm.EditSelectedText();
        Index();
        TestAssert.True(vm.IsScanDraft, vm.RecognitionMessage);
        vm.UpdateDraft("EDITABLE TITLE\nON TWO LINES", vm.BoxDraft!.Style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        var output = Index();
        TestAssert.True(!output.Lines.Any(l => l.Text.Contains("INTRODUCTION") || l.Text.Contains("ORGANIZATION")) &&
            output.Lines.Count(l => l.Text.Contains("EDITABLE")) == 1 && output.Lines.Any(l => l.Text.Contains("CCIT")));
        vm.SaveDocument();
        StudioInlineTests.CopySample(searchable, "title-search-after");
        TestAssert.True(vm.Undo() && Index().Lines.Count(l => l.Text.Contains("INTRODUCTION")) == 1);
        TestAssert.True(vm.Redo() && Index().Lines.Count(l => l.Text.Contains("EDITABLE")) == 1);
        Console.WriteLine("HISTORY JPEG: correction, highlight, move, undo ×3, redo ×3, invisible search layer OK");
        TestAssert.True(vm.Undo());
        Index();
        var row = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds.Top < 48);
        TestAssert.True(vm.SelectEditBlock(row));
        Index();
        TestAssert.True(vm.IsScanDraft && vm.CanRemoveEdit && vm.BoxDraft!.Text.Contains("ORGANIZATION"),vm.RecognitionMessage);
        TestAssert.True(vm.DeleteEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        TestAssert.True(Index().Lines.Single().Text.Contains("CCIT"),"Deleting both rows left an obsolete search layer");
        vm.SaveDocument();
        StudioInlineTests.CopySample(searchable, "title-deleted");
        TestAssert.True(vm.Undo() && Index().Lines.Count == 3 && vm.HasUnsavedChanges);
        TestAssert.True(vm.Redo() && Index().Lines.Count == 1 && !vm.HasUnsavedChanges);
        Console.WriteLine("HISTORY explicit deletion, hidden text removal and return to saved state OK");
    }
}
