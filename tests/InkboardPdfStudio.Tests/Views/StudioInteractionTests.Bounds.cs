using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseEmptyBox(EditorViewModel vm, PdfEditSurface surface, PdfEditBar bar)
    {
        var boxes = vm.Studio.Boxes.Count;
        vm.BeginAddText();
        vm.PlaceText(new(26, 440));
        await Settle();
        vm.SetDraftPosition(new(33, 444, 310, 55));
        surface.Toggle(Key.B);
        await Settle();
        TestAssert.True(!vm.HasDraftChanges);
        var input = Find<RichTextBox>(surface).Single();
        TestAssert.True(input.Background == Brushes.Transparent);
        input.Selection.Text = "临时文字";
        await Settle();
        TestAssert.True(vm.HasDraftChanges && vm.BoxDraft?.Text == "临时文字");
        input.SelectAll();
        input.Selection.Text = "";
        await Settle();
        TestAssert.True(!vm.HasDraftChanges && string.IsNullOrWhiteSpace(vm.BoxDraft?.Text));
        var apply = Find<Button>(bar).Single(b => b.IsVisible && Equals(b.Content, "应用"));
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, apply));
        await Settle();
        TestAssert.True(!vm.HasEditTarget && !Find<RichTextBox>(surface).Any(), vm.RecognitionMessage);
        TestAssert.Equal(boxes, vm.Studio.Boxes.Count);
        Console.WriteLine("PASS WPF empty draft: resize, bold, type, erase, apply");
    }
}
