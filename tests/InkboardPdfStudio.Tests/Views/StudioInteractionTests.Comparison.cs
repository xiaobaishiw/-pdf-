using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Ink;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task AnnotateComparison(EditorViewModel vm, FrameworkElement stage, Point start, Point end)
    {
        var selected = vm.SelectedText;
        vm.ApplyTextMark(PdfTextMarkKind.Highlight, Color.FromArgb(88,255,190,37));
        TestAssert.Equal(1,vm.Studio.Marks.Count);
        var width = vm.CurrentPageLayoutWidth;
        var height = vm.CurrentPageLayoutHeight;
        vm.CurrentPageInkStrokes.Add(new Stroke(new StylusPointCollection
        {
            new StylusPoint(width*.73, height*.85), new StylusPoint(width*.755, height*.89), new StylusPoint(width*.825, height*.815)
        }) { DrawingAttributes = new DrawingAttributes { Color = Colors.MidnightBlue, Width = 4, Height = 4 } });
        await vm.SelectTextAsync(1,start,end,stage.RenderSize);
        await Settle();
        TestAssert.Equal(selected,vm.SelectedText);
    }

    private static async Task ReviewAndApply(EditorLayout layout, EditorViewModel vm, PdfEditBar bar, RichTextBox input,
        string path, byte[] original, string tag)
    {
        var review = layout.Comparison;
        var history = vm.ReadHistory()!;
        var box = vm.BoxDraft!;
        var caret = input.Document.ContentStart.GetOffsetToPosition(input.CaretPosition);
        var studio = vm.Studio;
        var current = vm.ActiveRecognition;
        async Task Open()
        {
            var button = Find<Button>(bar).Single(b=>Equals(b.Content,"对照"));
            TestAssert.True(button.IsEnabled,"Compare stayed disabled after closing");
            await InvokeButton(bar,"对照");
            TestAssert.True(review.IsVisible);
            await WaitUntil(()=>review.Commit.IsEnabled || !review.Busy.IsIndeterminate, "building before and after");
            TestAssert.True(review.Commit.IsEnabled,review.Explanation.Text);
            await WaitUntil(()=>review.Changes.IsEnabled, "computing differences");
            TestAssert.True(review.Before.Source != null && review.After.Source != null && review.Hint.Text.Length > 0);
            TestAssert.True(review.Before.RenderTransform == review.After.RenderTransform);
        }
        void NoChange()
        {
            TestAssert.True(vm.HasDraftChanges && !vm.IsApplyingEdit && File.ReadAllBytes(path).SequenceEqual(original));
            TestAssert.Same(box,vm.BoxDraft!);
            TestAssert.Same(current,vm.ActiveRecognition);
            TestAssert.Same(studio,vm.Studio);
            TestAssert.Equal(history.Position,vm.ReadHistory()!.Position);
            TestAssert.Equal(history.Steps.Count,vm.ReadHistory()!.Steps.Count);
        }

        // Close immediately, even before the first PDF has finished rendering.
        review.Open(layout.Workspace);
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(review)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        review.Return.RaiseEvent(escape);
        TestAssert.True(escape.Handled && !review.IsVisible, "Escape should only close the comparison");
        await Settle();
        NoChange();
        await Open();
        await Settle();
        Capture(layout,tag+"-review");
        TestAssert.True(!ApplicationCommands.Save.CanExecute(null,review.Return) &&
            !ApplicationCommands.Undo.CanExecute(null,review.Return), "A review should not route document commands");
        var zoom = review.Before.RenderTransform.Value.M11;
        await InvokeButton(review,"定位原处");
        var oldPlace = review.Before.RenderTransform.Value;
        await InvokeButton(review,"定位新处");
        var newPlace = review.After.RenderTransform.Value;
        TestAssert.True(oldPlace != newPlace && review.After.RenderTransform==review.Before.RenderTransform);
        var pan = new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(review)!,0,Key.Left)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        review.Return.RaiseEvent(pan);
        TestAssert.True(pan.Handled && review.Before.RenderTransform==review.After.RenderTransform);
        await InvokeButton(review,"整页");
        TestAssert.True(review.Before.RenderTransform.Value.M11 < zoom);
        var full = review.Before.RenderTransform.Value;
        await InvokeButton(review,"放大对照");
        TestAssert.True(review.After.RenderTransform.Value.M11 > full.M11);
        await InvokeButton(review,"缩小对照");
        TestAssert.True(Math.Abs(review.Before.RenderTransform.Value.M11 - full.M11) < .001);
        await InvokeButton(review,"改动处");
        await InvokeButton(review,"标出变化");
        TestAssert.True(review.BeforeDifference.Source != null && review.BeforeDifference.Source == review.AfterDifference.Source);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,tag+"-changes-dark");
        await InvokeButton(review,"继续编辑");
        TestAssert.True(!review.IsVisible && review.After.Source == null && review.BeforeDifference.Source == null);
        NoChange();
        TestAssert.Equal(caret, input.Document.ContentStart.GetOffsetToPosition(input.CaretPosition));
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        await Open();
        TestAssert.True(review.BeforeDifference.Source == null);
        NoChange();
        await InvokeButton(review,"应用修改");
        TestAssert.True(!review.IsVisible && !vm.HasEditTarget && vm.HasUnsavedChanges);
        TestAssert.True(File.ReadAllBytes(path).SequenceEqual(original), "Preview wrote to disk");
        Console.WriteLine($"PASS UI {tag} main window external open, Escape during preflight, aligned panels, light/dark, change map, back with caret and history intact, apply");
    }
}
