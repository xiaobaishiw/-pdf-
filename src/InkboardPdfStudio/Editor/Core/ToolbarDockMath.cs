using System.Windows;

namespace InkboardPdfStudio.Editor.Core;

public static class ToolbarDockMath
{
    // Floating pager and zoom controls are 46 DIP high with a 24 DIP bottom inset.
    // Leave room for the whiteboard appearance button at the top left, even after a resize.
    public static Rect AvailableBounds(Size workspace, ToolbarDockEdge edge, bool isWhiteboard, double inset)
    {
        const double bottomReserve = 78;
        const double appearanceReserve = 74;
        var top = isWhiteboard && edge is ToolbarDockEdge.Left or ToolbarDockEdge.Top ? appearanceReserve : inset;
        var bottom = isWhiteboard && edge == ToolbarDockEdge.Left ? inset : bottomReserve;
        return new Rect(inset, top, Math.Max(0, workspace.Width - inset * 2),
            Math.Max(0, workspace.Height - top - bottom));
    }

    public static Point Place(ToolbarDockState state, Rect bounds, Size toolbar, double inset)
    {
        var right = Math.Max(bounds.Left, bounds.Right - toolbar.Width);
        var bottom = Math.Max(bounds.Top, bounds.Bottom - toolbar.Height);
        var x = Math.Clamp(inset + state.Offset, bounds.Left, right);
        var y = Math.Clamp(inset + state.Offset, bounds.Top, bottom);
        return state.Edge switch
        {
            ToolbarDockEdge.Left => new Point(bounds.Left, y),
            ToolbarDockEdge.Right => new Point(right, y),
            ToolbarDockEdge.Top => new Point(x, bounds.Top),
            _ => new Point(x, bottom),
        };
    }

    public static ToolbarDockState Move(ToolbarDockState current, Size workspaceSize, Point pointer, Size toolbarSize)
    {
        const double edgeThreshold = 24;

        var edge = current.Edge;
        if (pointer.X <= edgeThreshold)
        {
            edge = ToolbarDockEdge.Left;
        }
        else if (pointer.X >= workspaceSize.Width - edgeThreshold)
        {
            edge = ToolbarDockEdge.Right;
        }
        else if (pointer.Y <= edgeThreshold)
        {
            edge = ToolbarDockEdge.Top;
        }
        else if (pointer.Y >= workspaceSize.Height - edgeThreshold)
        {
            edge = ToolbarDockEdge.Bottom;
        }

        var verticalLimit = Math.Max(0, workspaceSize.Height - toolbarSize.Height);
        var horizontalLimit = Math.Max(0, workspaceSize.Width - toolbarSize.Width);

        var offset = edge is ToolbarDockEdge.Left or ToolbarDockEdge.Right
            ? Math.Clamp(pointer.Y - (toolbarSize.Height / 2), 0, verticalLimit)
            : Math.Clamp(pointer.X - (toolbarSize.Width / 2), 0, horizontalLimit);

        return current with { Edge = edge, Offset = offset };
    }
}
