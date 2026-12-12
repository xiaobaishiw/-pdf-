using System.ComponentModel;
using System.Windows;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

/// <summary>
/// 真实回归：白板模板把 Canvas.Left/Top 与宽高直接绑定到 BaseX/BaseY/BaseWidth/BaseHeight，
/// 而这些属性原先没有变更通知——拖动/缩放时只有选框手柄跟着更新（它们由代码逐次重画），
/// 图片/形状/批注本体纹丝不动。Base* 必须与显示属性一样触发 PropertyChanged。
/// </summary>
public static class AnnotationBaseBoundsNotificationTests
{
    public static void Run()
    {
        Image_BaseBoundsMustNotifyOnMoveResizeAndWorldShift();
        Shape_BaseBoundsMustNotify();
        Comment_BaseAnchorMustNotify();
    }

    private static List<string> Track(object viewModel, out Action unsubscribe)
    {
        var changed = new List<string>();
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName is not null)
            {
                changed.Add(e.PropertyName);
            }
        };
        var notifier = (INotifyPropertyChanged)viewModel;
        notifier.PropertyChanged += handler;
        unsubscribe = () => notifier.PropertyChanged -= handler;
        return changed;
    }

    private static void Image_BaseBoundsMustNotifyOnMoveResizeAndWorldShift()
    {
        var image = new ImageAnnotationViewModel(1, 10, 20, 100, 80, "img");
        var changed = Track(image, out var unsubscribe);
        try
        {
            image.MoveByDisplayDelta(new Vector(5, 7), 1.0, new Size(1000, 1000));
            TestAssert.True(
                changed.Contains("BaseX") && changed.Contains("BaseY"),
                "Dragging an image must notify BaseX/BaseY (the whiteboard canvas binds them).");

            changed.Clear();
            image.ResizeByDisplayDelta(0, 0, 12, 6, 1.0, new Size(1000, 1000));
            TestAssert.True(
                changed.Contains("BaseWidth") && changed.Contains("BaseHeight"),
                "Resizing an image must notify BaseWidth/BaseHeight.");

            changed.Clear();
            image.TranslateInWorld(new Vector(3, 4));
            TestAssert.True(
                changed.Contains("BaseX") && changed.Contains("BaseY"),
                "World shifts must notify BaseX/BaseY.");
        }
        finally
        {
            unsubscribe();
        }
    }

    private static void Shape_BaseBoundsMustNotify()
    {
        var shape = new ShapeAnnotationViewModel(1, 0, 0, 10, 10);
        var changed = Track(shape, out var unsubscribe);
        try
        {
            shape.MoveByDisplayDelta(new Vector(5, 7), 1.0, new Size(1000, 1000));
            TestAssert.True(
                changed.Contains("BaseX") && changed.Contains("BaseY"),
                "Dragging a shape must notify BaseX/BaseY.");

            changed.Clear();
            shape.TranslateInWorld(new Vector(1, 1));
            TestAssert.True(changed.Contains("BaseX"), "Shape world shifts must notify BaseX.");
        }
        finally
        {
            unsubscribe();
        }
    }

    private static void Comment_BaseAnchorMustNotify()
    {
        var comment = new CommentAnnotationViewModel(1, 50, 60, "hello");
        var changed = Track(comment, out var unsubscribe);
        try
        {
            comment.MoveByDisplayDelta(new Vector(2, 3), 1.0, new Size(1000, 1000), new Size(200, 120));
            TestAssert.True(
                changed.Contains("BaseX") && changed.Contains("BaseY"),
                "Dragging a comment must notify BaseX/BaseY.");
        }
        finally
        {
            unsubscribe();
        }
    }
}
