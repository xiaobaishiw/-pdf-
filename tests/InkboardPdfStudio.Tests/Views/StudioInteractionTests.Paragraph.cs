using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseParagraph(EditorLayout layout, EditorViewModel vm, string folder)
    {
        var path = Path.Combine(folder, "mixed.pdf");
        StudioParagraphTests.CreateParagraphs(path);
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        var page = (await vm.ReadTextPageAsync(1))!;
        var first = page.Lines.Single(l => l.Text.StartsWith("Select"));
        var last = page.Lines.Single(l => l.Text.StartsWith("and"));
        await vm.SelectTextAsync(1, first.Atoms[^9].Quad.Center, last.Atoms[6].Quad.Center, page.Space.Size);
        await Settle();
        vm.EditSelectedText();
        await vm.ActiveEditLoad;
        await Settle();
        var surface = Find<PdfEditSurface>(layout).Single(s => s.IsVisible);
        var input = Find<RichTextBox>(surface).Single();
        var bar = Find<PdfEditBar>(layout).Single(b => b.IsVisible);
        TestAssert.Equal("this line and the", input.Selection.Text.ReplaceLineEndings("\n"));
        TestAssert.True(bar.ParagraphButton.IsVisible && bar.ParagraphButton.IsEnabled);
        Capture(layout, "paragraph-selection");
        var text = new TextCompositionEventArgs(Keyboard.PrimaryDevice,
            new TextComposition(InputManager.Current, input, "this page, then the"))
            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
        input.RaiseEvent(text);
        await Settle();
        TestAssert.True(text.Handled && vm.BoxDraft!.Text == "Select the last words of this page, then the start of the next." &&
            vm.BoxDraft.StyleAt(vm.BoxDraft.Text.Length - 1).Bold, vm.BoxDraft?.Text);
        TestAssert.True(vm.Undo());
        await Settle();
        TestAssert.Equal("this line and the", input.Selection.Text);
        // Simulate Unicode paste without touching the user's clipboard.
        void Paste(string value)
        {
            var data = new DataObject(DataFormats.UnicodeText, value);
            var e = new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText);
            input.RaiseEvent(e);
            TestAssert.True(e.CommandCancelled);
        }
        Paste("this paragraph\r\nand its");
        await Settle();
        var pending = vm.BoxDraft!;
        TestAssert.True(pending.Text == "Select the last words of this paragraph\nand its start of the next." &&
            pending.StyleAt(pending.Text.Length - 1).Bold, pending.Text);
        TestAssert.True(vm.CanFlowParagraph && vm.CanFitParagraph);
        TestAssert.True(vm.SetCharacterSpacing(.06));
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == pending.Text && vm.BoxDraft.TrackingEm == .06 &&
            vm.BoxDraft.Formatting.SequenceEqual(pending.Formatting), "Tracking changed rich text");
        Capture(layout, "tracking-paragraph");
        TestAssert.True(vm.Undo());
        await Settle();
        TestAssert.Equal(pending,vm.BoxDraft);
        async Task CheckMenu(string name)
        {
            await bar.UpdateParagraphInfoAsync();
            var menuRoot = (FrameworkElement)bar.ParagraphPopup.Child;
            menuRoot.Measure(new Size(400,600));
            menuRoot.Arrange(new Rect(menuRoot.DesiredSize));
            menuRoot.UpdateLayout();
            TestAssert.True(bar.ParagraphInfo.Text.Contains("预计占高") &&
                bar.FlowButton.IsEnabled && bar.FlowButton.DataContext == vm, bar.ParagraphInfo.Text);
            Capture(menuRoot, name);
        }
        await CheckMenu("paragraph-menu");
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        await CheckMenu("paragraph-menu-dark");
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        await Settle();
        TestAssert.True(vm.Undo() && vm.Redo());
        await Settle();
        TestAssert.True(vm.BoxDraft == pending && input.Document.Blocks.Count == 2);
        input.SelectAll();
        await Settle();
        bar.FlowButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == pending.Text.Replace("\n", " ") && input.Document.Blocks.Count == 1);
        TestAssert.True(vm.Undo());
        await Settle();
        TestAssert.True(input.Document.Blocks.Count == 2);
        TestAssert.True(vm.Redo());
        await Settle();
        var menu = (FrameworkElement)bar.ParagraphPopup.Child;
        var spacing = Find<Button>(menu).Single(b => Equals(b.Content, "2 倍"));
        spacing.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Settle();
        TestAssert.True(vm.BoxDraft!.LineSpacing == 32 && input.Document.LineHeight == 32);
        await bar.UpdateParagraphInfoAsync();
        TestAssert.True(spacing.FontWeight == FontWeights.SemiBold &&
            bar.OriginalSpacingButton.FontWeight == FontWeights.Normal);
        TestAssert.True(await vm.FitParagraphAsync(), vm.RecognitionMessage);
        await Settle();
        var expected = vm.BoxDraft!;
        var fit = await vm.MeasureParagraphAsync();
        TestAssert.True(fit != null && fit.Contains("预计占高") && !fit.Contains("增高"), fit);
        Capture(layout, "paragraph-fit");
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        Capture(layout, "paragraph-applied");
        var applied = vm.Studio.Boxes.Single();
        TestAssert.True(applied.Text == expected.Text && applied.Formatting.SequenceEqual(expected.Formatting));
        TestAssert.True(vm.Undo());
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        TestAssert.True(vm.Redo());
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        TestAssert.True(await vm.SaveDocumentAsync());
        StudioInlineTests.CopySample(path, "paragraph-ui");
        Console.WriteLine("PARAGRAPH UI selection, text input, CRLF paste, reflow, spacing, fit, apply and history OK");
        var scan = Path.Combine(folder, "ocr-paragraph.pdf");
        StudioTextTests.CreateTitleSlide(scan, jpeg: true);
        vm.OpenDocument(scan);
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var recognized = (await vm.ReadTextPageAsync(1))!;
        var top = recognized.Lines.Single(l => l.Text.Contains("INTRODUCTION"));
        var bottom = recognized.Lines.Single(l => l.Text.Contains("ORGANIZATION"));
        var sample = vm.ActiveRecognition;
        await vm.SelectTextAsync(1, top.Atoms[^8].Quad.Center, bottom.Atoms[4].Quad.Center, recognized.Space.Size);
        await Settle();
        vm.EditSelectedText();
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.IsScanDraft && vm.IsPdfEditing && vm.InitialLength > 8,vm.RecognitionMessage);
        var original = vm.BoxDraft!;
        var scanInput = Find<RichTextBox>(layout).Single(r => r.IsVisible);
        TestAssert.Equal("COMPUTER\nORGAN", scanInput.Selection.Text.ReplaceLineEndings("\n"));
        TestAssert.True(vm.FlowParagraph());
        await Settle();
        TestAssert.Equal("COMPUTER ORGAN", scanInput.Selection.Text);
        TestAssert.True(vm.Undo());
        await Settle();
        TestAssert.True(vm.BoxDraft == original);
        TestAssert.Equal("COMPUTER\nORGAN", scanInput.Selection.Text.ReplaceLineEndings("\n"));
        TestAssert.True(vm.Redo());
        await Settle();
        scanInput.Selection.Text = "DATA VISUAL";
        scanInput.CaretPosition = scanInput.Selection.End;
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == "INTRODUCTION TO DATA VISUALIZATION", vm.BoxDraft.Text);
        var originalWidth = vm.DraftBounds.Width;
        var narrower = vm.DraftBounds;
        narrower.Width -= 65;
        vm.SetDraftPosition(narrower);
        TestAssert.True(vm.Undo() && vm.DraftBounds.Width == originalWidth);
        TestAssert.True(vm.SetParagraphSpacing(1.2));
        TestAssert.True(await vm.FitParagraphAsync(), vm.RecognitionMessage);
        await Settle();
        Capture(layout, "paragraph-ocr-fit");
        TestAssert.True(await vm.ApplyEditAsync(),vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.ReadHistory()!.Position == 1 && vm.Studio.Boxes.Single().Text == "INTRODUCTION TO DATA VISUALIZATION");
        TestAssert.True(vm.GoToHistory(vm.ReadHistory()!,0));
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Any(l=>l.HasOcr && l.Text == top.Text));
        TestAssert.True(vm.GoToHistory(vm.ReadHistory()!,1));
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        TestAssert.Same(sample, vm.ActiveRecognition);
        TestAssert.True(await vm.SaveDocumentAsync());
        StudioInlineTests.CopySample(scan, "paragraph-ocr");
        vm.OpenDocument(scan);
        var reopened = await vm.ReadTextPageAsync(1);
        TestAssert.True(reopened != null && reopened.Lines.Any(l=>!l.HasOcr && l.Text.Contains("VISUALIZATION")) &&
            !reopened.Lines.Any(l=>l.Text.Contains("ORGANIZATION")));
        Console.WriteLine("PARAGRAPH UI recognized partial rows, reflow, resize, history, no second OCR and saved native text OK");
    }
}
