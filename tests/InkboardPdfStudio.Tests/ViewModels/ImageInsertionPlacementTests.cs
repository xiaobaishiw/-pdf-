using System.Windows;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

/// <summary>
/// 插入图片初始落点回归：粘贴时以鼠标指针为中心并夹回页面内；无指针信息时回退页面居中；
/// 小图放大到最小可操作尺寸、大图等比缩小到页面可用范围。
/// </summary>
public static class ImageInsertionPlacementTests
{
    public static void Run()
    {
        WithoutPointer_ShouldCenterOnPage();
        WithPointer_ShouldCenterAtPointer();
        PointerNearEdges_ShouldClampInsidePage();
        SmallImage_ShouldScaleUpToTheMinimumDisplaySize();
        WhiteboardPlacement_MustNotClampToCanvasOrigin();
    }

    /// <summary>
    /// 真实回归：白板画布可向四周扩展、世界坐标远离原点；
    /// 若把粘贴点夹回 [0,画布宽高]，图片会被放到视口外——“粘贴没有反应”。
    /// </summary>
    private static void WhiteboardPlacement_MustNotClampToCanvasOrigin()
    {
        var raw = EditorViewModel.ComputeInitialImageBounds(
            1000, 800, 200, 100, new Point(990, 790), clampToPage: false);
        TestAssert.True(
            Math.Abs(raw.X - 890) < 0.001 && Math.Abs(raw.Y - 740) < 0.001,
            "白板粘贴必须按目标点原位放置，不得夹回画布原点区域。");

        var clamped = EditorViewModel.ComputeInitialImageBounds(
            1000, 800, 200, 100, new Point(990, 790), clampToPage: true);
        TestAssert.True(
            Math.Abs(clamped.X - 800) < 0.001 && Math.Abs(clamped.Y - 700) < 0.001,
            "PDF 粘贴仍应夹回页面边界。");
    }

    private static void WithoutPointer_ShouldCenterOnPage()
    {
        var bounds = EditorViewModel.ComputeInitialImageBounds(1000, 800, 200, 100, null);
        TestAssert.True(
            Math.Abs(bounds.Width - 200) < 0.001 && Math.Abs(bounds.Height - 100) < 0.001,
            "适配范围内的图片应保持原始显示尺寸。");
        TestAssert.True(
            Math.Abs(bounds.X - 400) < 0.001 && Math.Abs(bounds.Y - 350) < 0.001,
            "无粘贴点时应页面居中。");
    }

    private static void WithPointer_ShouldCenterAtPointer()
    {
        var bounds = EditorViewModel.ComputeInitialImageBounds(1000, 800, 200, 100, new Point(300, 250));
        TestAssert.True(
            Math.Abs(bounds.X - 200) < 0.001 && Math.Abs(bounds.Y - 200) < 0.001,
            "粘贴点应成为图片中心。");
    }

    private static void PointerNearEdges_ShouldClampInsidePage()
    {
        var nearTopLeft = EditorViewModel.ComputeInitialImageBounds(1000, 800, 200, 100, new Point(10, 5));
        TestAssert.True(
            Math.Abs(nearTopLeft.X) < 0.001 && Math.Abs(nearTopLeft.Y) < 0.001,
            "靠角粘贴时应夹回页面左上角，不得越界。");

        var nearBottomRight = EditorViewModel.ComputeInitialImageBounds(1000, 800, 200, 100, new Point(990, 790));
        TestAssert.True(
            Math.Abs(nearBottomRight.X - 800) < 0.001 && Math.Abs(nearBottomRight.Y - 700) < 0.001,
            "靠角粘贴时应夹回页面右下边界，不得越界。");
    }

    private static void SmallImage_ShouldScaleUpToTheMinimumDisplaySize()
    {
        var bounds = EditorViewModel.ComputeInitialImageBounds(1000, 800, 20, 10, null);
        TestAssert.True(
            bounds.Height >= 71.9,
            "小图应放大到最小可操作显示尺寸。");
    }
}
