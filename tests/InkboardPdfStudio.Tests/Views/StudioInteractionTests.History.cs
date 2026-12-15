using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseHistory(EditorLayout layout, EditorViewModel vm, string folder)
    {
        var path = Path.Combine(folder, "title.pdf");
        StudioTextTests.CreateTitleSlide(path);
        StudioInlineTests.CopySample(path, "title-before");
        var original = File.ReadAllBytes(path);
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var page = (await vm.ReadTextPageAsync(1))!;
        Console.WriteLine("TITLE " + string.Join(" | ",page.Lines.Select(l => $"{l.Text} ({l.Confidence:F2}) {l.Bounds}")));
        var first = page.Lines.First(l => l.Text.Contains("INTRODUCTION"));
        var second = page.Lines.First(l => l.Text.Contains("ORGANIZATION"));
        var course = page.Lines.First(l => l.Text.Contains("CCIT"));
        await Settle();
        Capture(layout,"title-before");
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await Settle();
        var direct = Find<PdfEditSurface>(layout).Single(s => s.IsVisible);
        var secondBlock = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds == second.Bounds);
        var point = page.Space.ToView(second.Atoms[4].Quad.Center, direct.RenderSize);
        var delta = page.Space.ToView(new Point(18, 187), direct.RenderSize);
        var methods = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        // Simulate a complete fast drag before the inspection task can return.
        // Mouse capture on the offscreen window produces an unrelated synthetic
        // move, so the release location, not the global cursor, is authoritative.
        var loading = (Task)typeof(PdfEditSurface).GetMethod("ActivateTextAsync", methods)!
            .Invoke(direct, [point, page.Space, vm, secondBlock, true])!;
        TestAssert.True(direct.IsMouseCaptured, "Missed the beginning of a fast drag");
        typeof(PdfEditSurface).GetMethod("EndPointer", methods)!.Invoke(direct, [point + (Vector)delta]);
        await loading;
        await Settle();
        TestAssert.True(vm.IsScanDraft && vm.HasDraftChanges && vm.BoxDraft!.Text == first.Text + "\n" + second.Text, vm.RecognitionMessage);
        var origin = vm.EditTarget!.Bounds;
        TestAssert.True((vm.DraftBounds.TopLeft - origin.TopLeft - new Vector(18,187)).Length < .05);
        Capture(layout,"title-direct");
        TestAssert.True(vm.Undo() && vm.DraftBounds == origin && !vm.HasDraftChanges && !vm.CanUndo);
        TestAssert.True(vm.Redo() && vm.HasDraftChanges);
        vm.CancelEditStep();
        TestAssert.True(!vm.CanRedo && !vm.CanUndo && !vm.HasUnsavedChanges);
        vm.FinishEditing();
        await Settle();
        Console.WriteLine("TITLE early mouse-up, two-line move from second row, undo/redo, cancel OK");
        await vm.SelectTextAsync(1, first.Atoms[0].Quad.Center, second.Atoms[^1].Quad.Center, page.Space.Size);
        await Settle();
        TestAssert.True(vm.SelectedText.Contains("INTRODUCTION") && vm.SelectedText.Contains("ORGANIZATION"));
        var bar = Find<TextActionBar>(layout).Single();
        async Task Convert()
        {
            var convert = Find<Button>(bar).Single(b => b.IsVisible && Equals(b.Content, "转为文本框"));
            TestAssert.True(convert.IsEnabled);
            var invoke = (IInvokeProvider)new ButtonAutomationPeer(convert).GetPattern(PatternInterface.Invoke)!;
            invoke.Invoke();
            await Settle();
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.HasDraftChanges && vm.CanUndo && vm.IsScanDraft && !vm.IsPlacingText &&
                vm.BoxDraft!.Text == first.Text + "\n" + second.Text &&
                vm.BoxDraft.Style.Foreground is { R: > 190, G: < 110, B: < 80 },vm.RecognitionMessage);
        }
        Capture(layout,"title-selection");
        await Convert();
        Capture(layout,"title-convert");
        var converted = vm.BoxDraft!;
        TestAssert.True(Math.Abs(converted.X - 32) < 4 && Math.Abs(converted.Y - 21) < 6 && converted.Style.Size > 37);
        TestAssert.True(vm.Undo() && !vm.HasEditTarget && !vm.HasUnsavedChanges && vm.CanRedo);
        TestAssert.True(vm.Redo() && vm.IsScanDraft && vm.BoxDraft == converted);
        await Settle();
        var surface = Find<PdfEditSurface>(layout).Single(s => s.IsVisible);
        await Drag("MoveBlock", 20, 195);
        var convertedPosition = vm.DraftBounds;
        TestAssert.True((convertedPosition.TopLeft - converted.Bounds.TopLeft - new Vector(20,195)).Length < .01);
        Capture(layout, "title-convert-drag");
        var inPlace = Find<RichTextBox>(surface).Single();
        inPlace.SelectAll();
        inPlace.Selection.Text = "TWO LINES\r\nEDITED IN PLACE";
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == "TWO LINES\nEDITED IN PLACE");
        await Ribbon(true, bottom:true);
        TestAssert.True(vm.BoxDraft!.Text == converted.Text && vm.DraftBounds == convertedPosition);
        await Ribbon(true);
        TestAssert.True(vm.BoxDraft == converted && vm.HasDraftChanges);
        TestAssert.True(await vm.ApplyEditAsync(),vm.RecognitionMessage);
        await Ready();
        TestAssert.True(vm.Studio.Boxes.Single().Text == converted.Text);
        var convertedPage = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(convertedPage.Lines.Count(l => l.Text == first.Text && !l.HasOcr) == 1 &&
            convertedPage.Lines.Count(l => l.Text == second.Text && !l.HasOcr) == 1);
        Capture(layout,"title-converted");
        await Ribbon(true);
        await Ready();
        TestAssert.True(!vm.HasUnsavedChanges && !vm.CanUndo && vm.Studio.Boxes.Count == 0);
        vm.FinishEditing();
        await Settle();
        Console.WriteLine("TITLE actual conversion button, drag, type, undo, unchanged conversion, apply, restore OK");
        await vm.SelectTextAsync(1, first.Atoms[0].Quad.Center, second.Atoms[^1].Quad.Center, page.Space.Size);
        await Settle();
        var edit = Find<Button>(bar).Single(b => b.IsVisible && Equals(b.Content, "编辑文字"));
        TestAssert.True(edit.IsEnabled);
        edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, edit));
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.IsScanDraft && !vm.IsPlacingText && vm.HasTextDraft && !vm.HasDraftChanges, vm.RecognitionMessage);
        TestAssert.True(!vm.CanUndo, "Selecting must not change the document");
        surface = Find<PdfEditSurface>(layout).Single(s => s.IsVisible);
        var input = Find<RichTextBox>(surface).Single();
        var source = vm.BoxDraft!;
        Console.WriteLine($"TITLE active {source.Bounds} {source.Style} leading={source.LineSpacing} actual={input.ActualHeight} sel={input.Selection.Text}");
        TestAssert.True(source.Text == first.Text + "\n" + second.Text);
        TestAssert.True(input.Selection.Text.ReplaceLineEndings("\n").TrimEnd('\n') == source.Text);
        TestAssert.True(source.Style.Foreground is { R: > 190, G: < 110, B: < 80 } && source.Style.Size is > 37 and < 44);
        TestAssert.True(Math.Abs(source.X - 32) < 4 && Math.Abs(source.Y - 21) < 6 && input.ActualHeight < 110);
        Capture(layout, "title-active");

        void Shortcut(Key key, ModifierKeys modifiers = ModifierKeys.Control)
        {
            var routed = (bool)typeof(EditorLayout).GetMethod("TryPdfHistoryShortcut", methods)!
                .Invoke(layout,[key,modifiers])!;
            TestAssert.True(routed, "Shortcut was not handled: " + key);
        }
        async Task Ribbon(bool undo, bool bottom = false)
        {
            await Settle();
            var caption = (undo ? "撤回" : "重做") + (bottom ? "编辑" : "");
            var button = Find<Button>(layout).Single(b => b.IsVisible && AutomationProperties.GetName(b) == caption);
            TestAssert.True(button.IsEnabled && button.Command is RoutedCommand, "Ribbon unavailable: " + caption);
            var command = (RoutedCommand)button.Command;
            TestAssert.True(command.CanExecute(null,button.CommandTarget), "History routed to wrong focus");
            var invoke = (IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!;
            invoke.Invoke();
            await Settle();
        }
        async Task Drag(string name, double dx, double dy, bool cancel = false)
        {
            var thumb = Find<Thumb>(surface).Single(t => t.IsVisible && t.Name == name);
            var center = thumb.TranslatePoint(new(thumb.ActualWidth * .5, thumb.ActualHeight * .5),layout);
            var hit = layout.InputHitTest(center) as DependencyObject;
            while (hit != null && hit != thumb) hit = VisualTreeHelper.GetParent(hit);
            TestAssert.True(hit == thumb, "Blocked handle: " + name);
            dx *= surface.ActualWidth / page.Space.Size.Width;
            dy *= surface.ActualHeight / page.Space.Size.Height;
            thumb.RaiseEvent(new DragStartedEventArgs(0,0){ RoutedEvent=Thumb.DragStartedEvent });
            for (var i=0; i<5; ++i)
                thumb.RaiseEvent(new DragDeltaEventArgs(dx/5,dy/5){ RoutedEvent=Thumb.DragDeltaEvent });
            thumb.RaiseEvent(new DragCompletedEventArgs(dx,dy,cancel){ RoutedEvent=Thumb.DragCompletedEvent });
            await Settle();
        }

        const string replacement = "INTRODUCTION TO DIGITAL\nSYSTEMS";
        input.Selection.Text = replacement.ReplaceLineEndings("\r\n");
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == replacement && vm.CanUndo && !vm.CanRedo);
        var typed = vm.BoxDraft;
        await Drag("MoveBlock", 20, 195);
        var moved = vm.BoxDraft!;
        TestAssert.True((moved.Bounds.TopLeft - typed.Bounds.TopLeft - new Vector(20,195)).Length < .01);
        Capture(layout,"title-drag");
        await Drag("ResizeBlock3", 32, 0);
        var sized = vm.BoxDraft!;
        TestAssert.True(Math.Abs(sized.Width - moved.Width - 32) < .01);
        await Ribbon(true);
        TestAssert.True(vm.BoxDraft == moved, "Five resize events must undo in one step");
        await Drag("MoveBlock",15,7,true);
        TestAssert.True(vm.BoxDraft == moved && vm.CanRedo, "Esc should keep redo");
        await Ribbon(true, bottom:true);
        TestAssert.True(vm.BoxDraft == typed, "Moving must undo separately from text");
        ApplicationCommands.Undo.Execute(null,input);
        await Settle();
        TestAssert.True(vm.BoxDraft == source && !vm.HasDraftChanges && !vm.HasUnsavedChanges && !vm.CanUndo);
        TestAssert.True(new TextRange(input.Document.ContentStart,input.Document.ContentEnd).Text.Contains("ORGANIZATION"));
        Capture(layout,"title-undo");
        await Ribbon(false, bottom:true);
        Shortcut(Key.Y);
        TestAssert.True(vm.BoxDraft == moved);
        Shortcut(Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
        TestAssert.True(vm.BoxDraft == sized && !vm.CanRedo);
        Shortcut(Key.Z);
        TestAssert.True(vm.BoxDraft == moved);
        await Ribbon(false);
        TestAssert.True(vm.BoxDraft == sized && !vm.CanRedo);
        input.SelectAll();
        surface.Toggle(Key.B);
        await Settle();
        TestAssert.True(vm.BoxDraft!.Style.Bold);
        await Ribbon(true);
        TestAssert.True(vm.BoxDraft == sized && !vm.BoxDraft!.Style.Bold && vm.BoxDraft.Style.Foreground == source.Style.Foreground);
        TestAssert.True(await vm.ApplyEditAsync(),vm.RecognitionMessage);
        async Task Ready()
        {
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
        }
        await Ready();
        TestAssert.True(vm.Studio.Boxes.Single().Text == replacement);
        Capture(layout,"title-applied");
        var after = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(after.Lines.Count(l => l.Text.Contains("DIGITAL")) == 1 && !after.Lines.Any(l => l.Text.Contains("ORGANIZATION")) &&
            after.Lines.Any(l => l.Text == course.Text));
        await Ribbon(true);
        await Ready();
        var prior = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(!vm.CanUndo && vm.CanRedo && vm.Studio.Boxes.Count == 0 &&
            prior.Lines.Count(l => l.Text == first.Text || l.Text == second.Text) == 2);
        Capture(layout,"title-restored");
        await Ribbon(false);
        await Ready();
        TestAssert.True(vm.Studio.Boxes.Single().Text == replacement);
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
        await vm.SaveDocumentAsync();
        StudioInlineTests.CopySample(path,"title-after");
        await Ribbon(true);
        await Ready();
        await vm.SaveDocumentAsync();
        StudioInlineTests.CopySample(path,"title-reverted");
        await Ribbon(false);
        await Ready();
        await vm.SaveDocumentAsync();
        vm.OpenDocument(path);
        var final = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(final.Lines.Count(l => l.Text.Contains("DIGITAL")) == 1 && final.Lines.Count(l => l.Text.Contains("SYSTEMS")) == 1);
        vm.EnterPdfEditing();
        await Ready();
        var saved = vm.EditBlocks.Single(b => b.TextBox?.Text == replacement);
        TestAssert.True(vm.SelectEditBlock(saved) && !vm.IsScanDraft && !vm.HasDraftChanges);
        await Settle();
        Capture(layout,"title-reopened");
        Console.WriteLine("TITLE ribbon, rich editor, gesture undo/redo, save/undo/save, reopen OK");
        vm.CancelEditStep();
        vm.FinishEditing();
        var copy = Path.Combine(folder,"conversion.pdf");
        File.WriteAllBytes(copy, original);
        vm.OpenDocument(copy);
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        await vm.SelectTextAsync(1, first.Atoms[0].Quad.Center, second.Atoms[^1].Quad.Center, page.Space.Size);
        await Settle();
        await Convert();
        await vm.SaveDocumentAsync();
        await Ready();
        StudioInlineTests.CopySample(copy, "title-converted");
        vm.OpenDocument(copy);
        var single = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(single.Lines.Count(l => l.Text == first.Text) == 1 && single.Lines.Count(l => l.Text == second.Text) == 1 &&
            vm.Studio.Boxes.Single().Text == source.Text && vm.Studio.Boxes.Single().Style.Foreground == source.Style.Foreground);
        Console.WriteLine("TITLE conversion without typing, Ctrl+S path, persisted colour, one native copy OK");
    }
}
