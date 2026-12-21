using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseInlineEditing(EditorLayout layout, EditorViewModel vm, string folder)
    {
        // An optional local screenshot is used only for diagnostics, never packaged.
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SCREENSHOT") is { } sample && File.Exists(sample))
        {
            var file = Path.Combine(folder, "reference.pdf");
            using (var pdf = new PdfDocument(new PdfWriter(file)))
            {
                var image = ImageDataFactory.Create(File.ReadAllBytes(sample));
                var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(image.GetWidth(), image.GetHeight()));
                new PdfCanvas(page).AddImageFittedIntoRectangle(image, page.GetPageSize(), false);
            }
            vm.OpenDocument(file);
            vm.StartRecognition([1]);
            await vm.ActiveRecognition;
            var read = (await vm.ReadTextPageAsync(1))!;
            Console.WriteLine("INLINE reference " + string.Join(" | ", read.Lines.Select(l => $"{l.Text} ({l.Confidence:F2})")));
        }
        var path = Path.Combine(folder, "tiled.pdf");
        StudioTextTests.CreateTiledLesson(path);
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        Capture(layout, "inline-tiled");
        Console.WriteLine($"INLINE surface loaded blocks={vm.EditBlocks.Count} OCR={vm.HasAdditionalText(1)}");
        TestAssert.True(vm.HasAdditionalText(1), "Scan page not recognized in the edit workspace");

        var index = (await vm.ReadTextPageAsync(1))!;
        var surface = Find<PdfEditSurface>(layout).Single(v => v.IsVisible);
        void Press(FrameworkElement scope, string caption)
        {
            var button = Find<Button>(scope).Single(b => b.IsVisible && Equals(b.Content, caption));
            TestAssert.True(button.IsEnabled, "Disabled: " + caption);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }
        void Drag(string name, double dx, double dy, bool cancel = false)
        {
            var thumb = Find<Thumb>(surface).Single(t => t.Name == name && t.IsVisible);
            var point = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2), layout);
            DependencyObject? hit = (DependencyObject?)layout.InputHitTest(point);
            while (hit != null && !ReferenceEquals(hit, thumb)) hit = VisualTreeHelper.GetParent(hit);
            TestAssert.True(hit != null, $"Cannot grab {name} at {point}");
            var space = index.Space;
            dx *= surface.ActualWidth / space.Size.Width;
            dy *= surface.ActualHeight / space.Size.Height;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            thumb.RaiseEvent(new DragDeltaEventArgs(dx, dy) { RoutedEvent = Thumb.DragDeltaEvent });
            thumb.RaiseEvent(new DragCompletedEventArgs(dx, dy, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
        }
        async Task ClickText(Point point)
        {
            var space = index.Space;
            var p = space.ToView(point, surface.RenderSize);
            TestAssert.True(ReferenceEquals(surface, layout.InputHitTest(surface.TranslatePoint(p, layout))),
                "Another control intercepts the edit surface");
            typeof(PdfEditSurface).GetMethod("ActivateAt", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance)!.Invoke(surface, [p, space, vm]);
            await vm.ActiveEditLoad;
            await Settle();
        }
        var row = index.Lines.First(l => l.Text.Contains("MIPS"));
        var offset = row.Text.IndexOf("MIPS", StringComparison.Ordinal);
        await ClickText(row.Atoms[offset+2].Quad.Center);
        TestAssert.True(vm.IsScanDraft && !vm.HasDraftChanges, vm.RecognitionMessage);
        var input = Find<RichTextBox>(surface).Single();
        var start = new System.Windows.Documents.TextRange(input.Document.ContentStart, input.CaretPosition).Text.Length;
        Console.WriteLine($"INLINE caret={start} requested={offset+2}");
        TestAssert.True(Math.Abs(start - offset - 2) <= 2, "Caret not placed at clicked word");
        vm.CancelEditStep();
        vm.FinishEditing();
        await Settle();
        await vm.SelectTextAsync(1, row.Atoms[offset].Quad.Center, row.Atoms[offset+3].Quad.Center, index.Space.Size);
        await Settle();
        Press(Find<TextActionBar>(layout).Single(), "编辑文字");
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.HasTextDraft && vm.IsScanDraft && !vm.IsPlacingText && !vm.HasDraftChanges, vm.RecognitionMessage);
        input = Find<RichTextBox>(surface).Single();
        TestAssert.Equal("MIPS", input.Selection.Text);
        Capture(layout, "inline-selected");
        var original = vm.DraftBounds;
        Console.WriteLine($"INLINE active at {original} font={vm.BoxDraft!.Style.Size} editor={input.ActualWidth}×{input.ActualHeight}");
        input.Selection.Text = "RISC";
        await Settle();
        TestAssert.True(vm.BoxDraft.Text.Contains("RISC") && vm.HasDraftChanges, "Typing did not update the original line");
        original = vm.DraftBounds;
        Drag("MoveBlock", 2, 12, true);
        await Settle();
        TestAssert.True(vm.DraftBounds == original, $"Cancel lost original bounds {original} => {vm.DraftBounds}");
        Drag("MoveBlock", 36, 180);
        await Settle();
        TestAssert.True((vm.DraftBounds.TopLeft - original.TopLeft - new Vector(36,180)).Length < .01, $"Move: {vm.DraftBounds}");
        Drag("ResizeBlock4", 34, 7);
        await Settle();
        TestAssert.True(Math.Abs(vm.DraftBounds.Width - original.Width - 34) < .01 &&
            Math.Abs(vm.DraftBounds.Height - original.Height - 7) < .01, $"Resize: {vm.DraftBounds}");
        Capture(layout, "inline-drag");
        var changed = vm.DraftBounds;
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        Capture(layout, "inline-applied");
        TestAssert.True(vm.Studio.Boxes.Single().Text.Contains("RISC"));
        await ClickText(changed.TopLeft + new Vector(10, 10));
        TestAssert.True(vm.HasTextDraft && !vm.IsScanDraft && !vm.HasDraftChanges, "Replacement should stay editable");
        vm.CancelEditStep();
        vm.FinishEditing();
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var native = (await vm.ReadTextPageAsync(2))!;
        var mixed = native.Lines.First(l => l.Text.Contains("Inline"));
        var at = mixed.Text.IndexOf("PDF", StringComparison.Ordinal);
        await vm.SelectTextAsync(2, mixed.Atoms[at].Quad.Center, mixed.Atoms[at+2].Quad.Center, native.Space.Size);
        await Settle();
        Press(Find<TextActionBar>(layout).Single(), "编辑文字");
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.HasTextDraft && !vm.IsPlacingText && !vm.HasDraftChanges, vm.RecognitionMessage);
        input = Find<RichTextBox>(surface).Single();
        TestAssert.Equal("PDF", input.Selection.Text);
        Capture(layout, "inline-native");
        Console.WriteLine($"INLINE native width={vm.DraftBounds} actual={input.ActualWidth}×{input.ActualHeight} start={input.Selection.Start.Parent} end={input.Selection.End.Parent}");
        TestAssert.True(input.ActualHeight < 38, "A single native line wrapped on entry");
        var typing = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, input, "DOC"))
            { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
        input.RaiseEvent(typing);
        TestAssert.True(typing.Handled && vm.BoxDraft!.Text.Contains("DOC"), "Rich text input");
        TestAssert.True(ApplicationCommands.Undo.CanExecute(null, input), "Inline Undo is disabled");
        ApplicationCommands.Undo.Execute(null, input);
        TestAssert.True(vm.BoxDraft!.Text.Contains("PDF") && vm.BoxDraft.StyleAt(at).Bold && !vm.HasDraftChanges, "Undo rich text");
        TestAssert.True(ApplicationCommands.Redo.CanExecute(null, input), "Inline Redo is disabled");
        ApplicationCommands.Redo.Execute(null, input);
        TestAssert.True(vm.BoxDraft!.Text.Contains("DOC") && vm.BoxDraft.StyleAt(at).Bold, "Redo rich text");
        Console.WriteLine($"INLINE type result={vm.BoxDraft!.Text} styles={string.Join(", ", vm.BoxDraft.Formatting.Select(r=>$"{r.Start}-{r.Length} Bold={r.Style.Bold}"))}");
        await Settle();
        Drag("ResizeBlock3", 40, 0);
        await Settle();
        Drag("MoveBlock", 21, 9);
        await Settle();
        TestAssert.True(vm.BoxDraft!.StyleAt(at).Bold && !vm.BoxDraft.StyleAt(1).Bold, "Lost mixed formatting");
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        Capture(layout, "inline-native-applied");
        vm.FinishEditing();
        vm.SaveDocument();
        vm.OpenDocument(path);
        var edited = (await vm.ReadTextPageAsync(1))!;
        var clean = (await vm.ReadTextPageAsync(2))!;
        TestAssert.True(edited.Lines.Count(l => l.Text.Contains("RISC")) == 1 &&
            clean.Lines.Count(l => l.Text.Contains("DOC")) == 1 && !clean.Lines.Any(l => l.Text.Contains("PDF")));
        var saved = edited.Lines.First(l => l.Text.Contains("RISC"));
        TestAssert.True(Math.Abs(saved.Bounds.Left - changed.Left) < 3 && Math.Abs(saved.Bounds.Top - changed.Top) < 7, saved.Bounds.ToString());
        StudioInlineTests.CopySample(path, "tiled-moved");
        Console.WriteLine($"INLINE saved moved={saved.Bounds} native={string.Join(" | ",clean.Lines.Select(l => l.Text))}");
        vm.SelectPage(2);
        vm.SetPageDisplayMode(PageDisplayMode.Continuous);
        vm.ZoomToPageZoom(2.0);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var workspace = Find<PdfWorkspace>(layout).Single(w => w.IsVisible);
        var viewer = (ScrollViewer)workspace.FindName("PageScrollViewer");
        var word = clean.Lines.First(l => l.Text.Contains("CPU"));
        var anchor = word.Atoms[^2].Quad.Center;
        Point Location()
        {
            FrameworkElement host = vm.IsContinuousPageMode ? Find<ContinuousPageSurface>(workspace)
                .Single(c => c.IsLoaded && c.IsVisible && c.DataContext is ContinuousPageItemViewModel { PageNumber: 2 }) : workspace;
            var root = (FrameworkElement)host.FindName(vm.IsContinuousPageMode ? "SurfaceRoot" : "PageStage");
            return root.TranslatePoint(clean.Space.ToView(anchor, root.RenderSize), viewer);
        }
        var atWord = Location();
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + atWord.Y - viewer.ViewportHeight * .5);
        viewer.ScrollToHorizontalOffset(96);
        await Settle();
        await vm.SelectTextAsync(2, word.Atoms[^3].Quad.Center, word.Atoms[^1].Quad.Center, clean.Space.Size);
        await Settle();
        var before = Location();
        TestAssert.True(before.Y > 100 && before.Y < viewer.ViewportHeight - 100, before.ToString());
        Press(Find<TextActionBar>(layout).Single(), "编辑文字");
        await vm.ActiveEditLoad;
        await Settle();
        var during = Location();
        TestAssert.True(vm.HasTextDraft && vm.InitialCharacter == 8);
        Capture(layout, "inline-zoom");
        vm.CancelEditStep();
        vm.FinishEditing();
        await Settle();
        var after = Location();
        Console.WriteLine($"INLINE zoom page2: {before} -> {during} -> {after}");
        TestAssert.True((before - during).Length < 3 && (before - after).Length < 3,
            "Reading position lost during inline editing");
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await Settle();
        await ClickText(anchor);
        TestAssert.True(vm.HasTextDraft && vm.BoxDraft!.Text == word.Text && !vm.HasDraftChanges);
        var beforeScroll = viewer.HorizontalOffset;
        viewer.ScrollToHorizontalOffset(beforeScroll + 190);
        await Settle();
        Drag("MoveBlock", 7, 4, true);
        viewer.ScrollToHorizontalOffset(beforeScroll);
        await Settle();
        vm.CancelEditStep();
        vm.ZoomToPageZoom(1.0);
        await Settle();
        var white = clean.Lines.Single(l => l.Text.Contains("Light text"));
        await ClickText(white.Atoms[6].Quad.Center);
        var backdropField = typeof(PdfEditSurface).GetField("_backgroundPage",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        for (var pass = 0; pass < 6 && backdropField.GetValue(surface) == null; pass++) await Settle();
        TestAssert.True(backdropField.GetValue(surface) != null && vm.HasTextDraft,
            "Missing true page background");
        Capture(layout, "inline-colour");
        vm.CancelEditStep();
        TestAssert.True(backdropField.GetValue(surface) == null);
        vm.BeginAddText();
        vm.PlaceText(new Point(110, 205));
        await Settle();
        input = Find<RichTextBox>(surface).Single();
        // WPF raises the selection and text notifications as one change block for
        // each character. Preserve that ordering when testing typing and backspace.
        foreach (char ch in "abc")
        {
            using (input.DeclareChangeBlock())
            {
                input.Selection.Text = ch.ToString();
                input.CaretPosition = input.Selection.End;
            }
        }
        TestAssert.True(vm.BoxDraft!.Text == "abc", "Typing did not reach the active draft");
        TestAssert.True(vm.Undo() && vm.BoxDraft!.Text == "", "Typing was not coalesced: " + vm.BoxDraft?.Text);
        TestAssert.True(vm.Redo() && vm.BoxDraft!.Text == "abc" && input.Selection.IsEmpty);
        input.SelectAll();
        var normalSize = vm.BoxDraft!.Style.Size;
        surface.Format(System.Windows.Documents.TextElement.FontSizeProperty, 29d);
        TestAssert.True(vm.BoxDraft.Style.Size == 29 && vm.Undo() && vm.BoxDraft.Style.Size == normalSize);
        var size = input.Selection.GetPropertyValue(System.Windows.Documents.TextElement.FontSizeProperty);
        TestAssert.True(size is double restored && restored == normalSize, "WPF did not restore the font size");
        TestAssert.True(vm.Redo() && vm.BoxDraft.Style.Size == 29 && vm.Undo());
        input.SelectAll();
        input.Selection.Text = "拖动文本框 · Move me";
        TestAssert.True(!vm.CanRedo, "A new word must discard the old formatting branch");
        await Settle();
        var initial = vm.DraftBounds;
        for (int grip = 0; grip < 8; grip++)
        {
            Drag("ResizeBlock" + grip, 4, 3, true);
            TestAssert.True(vm.DraftBounds == initial);
        }
        var captured = Find<Thumb>(surface).Single(t => t.Name == "MoveBlock");
        captured.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        captured.RaiseEvent(new DragDeltaEventArgs(42, 13) { RoutedEvent = Thumb.DragDeltaEvent });
        TestAssert.True(vm.DraftBounds != initial);
        captured.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(captured)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        TestAssert.True(vm.HasDraftChanges && vm.BoxDraft!.Text.Contains("Move me") && vm.DraftBounds == initial,
            "Escape during a drag should restore only geometry");
        Drag("MoveBlock", 25, 37);
        await Settle();
        var move = Find<Thumb>(surface).Single(t => t.Name == "MoveBlock");
        move.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(move)!, 0, Key.Right)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        var final = vm.DraftBounds;
        TestAssert.True((final.TopLeft - initial.TopLeft - new Vector(26,37)).Length < .01, $"Arrow nudge {initial} => {final}");
        TestAssert.True(vm.Undo() && (vm.DraftBounds.TopLeft - initial.TopLeft - new Vector(25,37)).Length < .01);
        TestAssert.True(vm.Undo() && vm.DraftBounds == initial && vm.BoxDraft!.Text.Contains("Move me"));
        TestAssert.True(vm.Redo() && vm.Redo() && vm.DraftBounds == final);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout, "inline-new-dark");
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await Settle();
        vm.FinishEditing();
        vm.SaveDocument();
        vm.OpenDocument(path);
        var added = (await vm.ReadTextPageAsync(2))!;
        TestAssert.True(added.Lines.Count(l => l.Text.Contains("拖动文本框")) == 1);
        Console.WriteLine($"INLINE move new box {initial} => {final}, 8 handles + keyboard OK");
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        vm.OpenDocument(Path.Combine(folder, "sample.pdf"));
        vm.SelectTool(EditorToolKind.Select);
        vm.SelectPage(1);
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.CanReadEditPage && !vm.HasAdditionalText(1), "Mixed page should support on-demand image OCR");
        var recognized = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsOcrBusy) && vm.IsOcrBusy) recognized++;
        };
        Press(Find<PdfEditBar>(layout).Single(b => b.IsVisible), "识别图片文字");
        await vm.ActiveRecognition;
        await Settle();
        await vm.ActiveEditLoad;
        TestAssert.True(vm.EditBlocks.Any(b => b.Kind == PdfBlockKind.Recognized) && recognized == 1);
        vm.FinishEditing();
        await Settle();
        var mixedPage = (await vm.ReadTextPageAsync(1))!;
        var chinese = mixedPage.Lines.Single(l => l.Text.Contains("离线识别中文"));
        await vm.SelectTextAsync(1, chinese.Atoms[0].Quad.Center, chinese.Atoms[1].Quad.Center, mixedPage.Space.Size);
        await Settle();
        Press(Find<TextActionBar>(layout).Single(), "转为文本框");
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.IsScanDraft && vm.HasDraftChanges && vm.BoxDraft!.Text == "离线", vm.RecognitionMessage);
        TestAssert.Equal("离线", Find<RichTextBox>(surface).Single().Selection.Text);
        Capture(layout, "inline-phrase");
        TestAssert.True(!Find<Thumb>(surface).Any(t => t.IsVisible && t.Name == "ResizeBlock3"));
        var wordPosition = vm.DraftBounds;
        Drag("MoveBlock", 30, 51, true);
        TestAssert.Equal(wordPosition, vm.DraftBounds);
        vm.CancelEditStep();
        vm.FinishEditing();
        await Settle();
        TestAssert.True(!vm.HasUnsavedChanges && recognized == 1);
        TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Any(l => l.Text == chinese.Text));
        await vm.SelectTextAsync(1, chinese.Atoms[0].Quad.Center, chinese.Atoms[1].Quad.Center, mixedPage.Space.Size);
        await Settle();
        Press(Find<TextActionBar>(layout).Single(), "编辑文字");
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.IsScanDraft && !vm.HasDraftChanges && recognized == 1, vm.RecognitionMessage);
        input = Find<RichTextBox>(surface).Single();
        TestAssert.Equal("离线", input.Selection.Text);
        input.Selection.Text = "本地";
        surface.Format(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.RoyalBlue);
        await Settle();
        Capture(layout, "inline-cjk");
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var updated = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(updated.Lines.Count(l => l.Text.Contains("本地识别中文")) == 1 && !updated.Lines.Any(l => l.Text.Contains("离线")) &&
            updated.Lines.Any(l => l.Text.Contains("繁體中文圖片資訊")) && updated.Lines.Any(l => l.Text.Contains("Inkboard PDF Studio")));
        var existing = vm.EditBlocks.Single(b => b.TextBox?.Text.Contains("本地识别中文") == true);
        TestAssert.True(vm.SelectEditBlock(existing));
        var reposition = vm.DraftBounds;
        reposition.Offset(8,0);
        vm.SetDraftPosition(reposition);
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        var traditional = mixedPage.Lines.Single(l => l.Text.Contains("繁體中文圖片資訊"));
        var item = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds == traditional.Bounds);
        TestAssert.True(vm.SelectEditBlock(item));
        await vm.ActiveEditLoad;
        TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Text.Contains("繁體"), vm.RecognitionMessage);
        vm.CancelEditStep();
        vm.FinishEditing();
        await Settle();
        vm.SaveDocument();
        vm.OpenDocument(Path.Combine(folder, "sample.pdf"));
        var savedChinese = (await vm.ReadTextPageAsync(1))!;
        TestAssert.True(savedChinese.Lines.Count(l => l.Text.Contains("本地识别中文")) == 1 && recognized == 1);
        Console.WriteLine($"INLINE mixed page 简繁中文 · {recognized} OCR pass, original heading preserved");
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        TestAssert.True(vm.CanReadEditPage);
        var reading = vm.ReadEditPageAsync();
        for (var i = 0; i < 50 && !vm.IsOcrBusy && !reading.IsCompleted; i++) await Task.Delay(10);
        TestAssert.True(vm.IsOcrBusy, "Did not start reading the mixed page");
        vm.SelectPage(2);
        vm.FinishEditing();
        await reading;
        await vm.ActiveEditLoad;
        await vm.ActiveRecognition;
        await Settle();
        TestAssert.True(!vm.IsOcrBusy && !vm.HasEditTarget && !vm.HasAdditionalText(1) &&
            !vm.HasUnsavedChanges && !vm.IsPdfEditing && vm.CurrentPageNumber == 2, vm.RecognitionMessage);
        Console.WriteLine("INLINE rapid page switch and cancel OK");
    }
}
