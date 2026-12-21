using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseObjects(EditorLayout layout,EditorViewModel vm,string folder)
    {
        var path=Path.Combine(folder,"objects.pdf");
        StudioObjectTests.Make(path);
        vm.OpenDocument(path);vm.SelectTool(EditorToolKind.Select);
        await vm.EnsureCurrentPagePreviewLoadedAsync();await Settle();
        vm.EnterPdfEditing();await vm.ActiveEditLoad;await Settle();
        await StudioObjectTests.CreateThree(vm);await Settle();
        var bar=Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
        var surface=Find<PdfEditSurface>(layout).Single(s=>s.IsVisible);
        Point P(double x,double y)=>vm.PageSpace(1)!.Value.ToView(new Point(x,y),surface.RenderSize);
        await InvokeButton(bar,"多选");
        TestAssert.True(surface.StartObjectGesture(P(34,135),ModifierKeys.None));
        surface.MoveObjects(P(308,423),ModifierKeys.None);
        await Settle();
        Capture(layout,"marquee");
        await surface.EndObjectsAsync(P(308,423),ModifierKeys.None);
        TestAssert.True(vm.Picked.Count==3,vm.Picked.Count.ToString());
        var menu=(FrameworkElement)bar.ArrangePopup.Child;
        menu.Measure(new Size(340,300));menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
        var left=Find<Button>(menu).Single(b=>Equals(b.Content,"左对齐"));
        TestAssert.True(left.IsEnabled);
        left.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(()=>!vm.IsApplyingEdit,"align");await vm.ContentPreview;await Settle();
        TestAssert.True(vm.Picked.Count==3 && vm.Studio.Boxes.All(b=>b.X==54),vm.RecognitionMessage);
        TestAssert.True(surface.StartObjectGesture(P(80,163),ModifierKeys.None));
        surface.MoveObjects(P(438,175),ModifierKeys.None);await Settle();
        Capture(layout,"object-guides");
        await surface.EndObjectsAsync(P(438,175),ModifierKeys.None);await vm.ContentPreview;await Settle();
        TestAssert.True(vm.Studio.Boxes.All(b=>b.X>=408 && b.X<=416),vm.RecognitionMessage);
        await InvokeButton(bar,"组合");
        await WaitUntil(()=>!vm.IsApplyingEdit,"group");await vm.ContentPreview;await Settle();
        await InvokeButton(bar,"锁定");await WaitUntil(()=>!vm.IsApplyingEdit,"lock");await vm.ContentPreview;await Settle();
        TestAssert.True(vm.Studio.Boxes.All(b=>b.Locked && b.GroupId!=null));
        await InvokeButton(bar,"解锁");await WaitUntil(()=>!vm.IsApplyingEdit,"unlock");await vm.ContentPreview;await Settle();
        await InvokeButton(bar,"退出多选");await Settle();
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b=>b.TextBox?.Text=="Bravo")));
        await Settle();
        await InvokeButton(bar,"文字删除线");await InvokeButton(bar,"文字下划线");
        TestAssert.True(vm.BoxDraft!.Style.Strike && vm.BoxDraft.Style.Underline);
        void Style(string value)
        {
            var tools=(FrameworkElement)bar.StylePopup.Child;
            tools.Measure(new Size(252,288));tools.Arrange(new Rect(tools.DesiredSize));tools.UpdateLayout();
            var b=Find<Button>(tools).Single(b=>Equals(b.Content,value));
            TestAssert.True(b.IsEnabled);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Style("复制格式");Style("清除格式");await Settle();
        TestAssert.True(vm.BoxDraft!.Style is { Strike:false,Underline:false });
        Style("套用格式");await Settle();
        TestAssert.True(vm.BoxDraft!.Style is { Strike:true,Underline:true });
        TestAssert.True(vm.Undo() && !vm.BoxDraft!.Style.Strike && vm.Redo());
        await Settle();
        Capture(layout,"object-style");
        TestAssert.True(await vm.ApplyEditAsync(),vm.RecognitionMessage);await vm.ContentPreview;
        vm.SaveDocument();vm.FinishEditing();vm.OpenDocument(path);
        TestAssert.True(vm.Studio.Boxes.Single(b=>b.Text=="Bravo").Style is {Strike:true,Underline:true});
        Console.WriteLine("OBJECT WPF marquee, align, snap, group, lock, format copy, clear, apply, undo and reopen OK");
    }
}
