using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseResource(EditorLayout layout,EditorViewModel vm,string folder)
    {
        var path=Path.Combine(folder,"pictures.pdf");
        StudioTextTests.Twins(path);
        vm.OpenDocument(path);vm.SelectTool(EditorToolKind.Select);
        await vm.EnsureCurrentPagePreviewLoadedAsync();await Settle();
        vm.EnterPdfEditing();await vm.ActiveEditLoad;await Settle();
        var left=vm.EditBlocks.OrderBy(b=>b.Bounds.X).First(b=>b.Kind==PdfBlockKind.Picture);
        TestAssert.True(vm.SelectEditBlock(left));await Settle();
        var bar=Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
        await InvokeButton(bar,"向右转");await WaitUntil(()=>!vm.IsApplyingEdit,"turn");
        TestAssert.True(vm.HasDraftChanges && vm.DraftBounds.Width==104,vm.RecognitionMessage);
        var menu=(FrameworkElement)bar.CropPopup.Child;
        menu.Measure(new Size(350,370));menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
        bar.CropRight.Value=25;bar.CropBottom.Value=20;await Settle();
        Capture(menu,"crop-options");Capture(layout,"crop");
        TestAssert.True(bar.ConfirmCrop.IsEnabled);
        bar.ConfirmCrop.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await WaitUntil(()=>!vm.IsApplyingEdit,"crop");
        TestAssert.True(vm.DraftBounds.Width==78 && vm.Undo() && vm.DraftBounds.Width==104 && vm.Redo());
        await Settle();
        await InvokeButton(bar,"应用");await WaitUntil(()=>!vm.IsApplyingEdit,"image commit");
        await vm.ContentPreview;await vm.ActiveEditLoad;await Settle();
        Capture(layout,"crop-done");
        vm.SaveDocument();vm.FinishEditing();
        StudioResourceTests.CheckTwins(path,156,448,0,0,255);
        Console.WriteLine("IMAGE WPF rotate, crop, undo, redo, apply, shared images and save OK");
    }
}
