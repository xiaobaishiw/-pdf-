using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Tests;
using System.Windows;

namespace InkboardPdfStudio.Tests.Editor.Core;

public static class ToolbarDockMathTests
{
    public static void Run()
    {
        Move_ShouldClampOffsetToCurrentEdge();
        Move_ShouldSwitchEdgeWhenDraggedAcrossCorner();
    }

    private static void Move_ShouldClampOffsetToCurrentEdge()
    {
        var state = new ToolbarDockState(ToolbarDockEdge.Right, 120);

        var next = ToolbarDockMath.Move(state, new Size(1400, 900), new Point(1890, 400), new Size(72, 280));

        TestAssert.Equal(ToolbarDockEdge.Right, next.Edge);
        TestAssert.True(next.Offset >= 0);
    }

    private static void Move_ShouldSwitchEdgeWhenDraggedAcrossCorner()
    {
        var state = new ToolbarDockState(ToolbarDockEdge.Right, 120);

        var next = ToolbarDockMath.Move(state, new Size(1400, 900), new Point(12, 30), new Size(72, 280));

        TestAssert.Equal(ToolbarDockEdge.Left, next.Edge);
    }
}
