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
        Docking_ShouldLeaveEnoughRoomForWorkspaceControls();
    }

    private static void Docking_ShouldLeaveEnoughRoomForWorkspaceControls()
    {
        var workspace = new Size(976, 555);
        var vertical = new Size(52, 396);
        var horizontal = new Size(396, 70);
        foreach (var whiteboard in new[] { false, true })
        {
            foreach (var edge in Enum.GetValues<ToolbarDockEdge>())
            {
                var bounds = ToolbarDockMath.AvailableBounds(workspace, edge, whiteboard, 8);
                var size = edge is ToolbarDockEdge.Left or ToolbarDockEdge.Right ? vertical : horizontal;
                foreach (var offset in new[] { 0, 96, 5000 })
                {
                    var state = new ToolbarDockState(edge, offset);
                    var actual = new Rect(ToolbarDockMath.Place(state, bounds, size, 8), size);
                    TestAssert.True(bounds.Contains(actual), $"Toolbar overflow at {edge}/{offset}.");
                    var pager = new Rect(workspace.Width-322,workspace.Height-70,302,46);
                    TestAssert.True(!actual.IntersectsWith(pager));
                    var other = whiteboard
                        ? new Rect(18,18,550,46) : new Rect(20,workspace.Height-70,146,46);
                    TestAssert.True(!actual.IntersectsWith(other));
                }
            }
        }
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
