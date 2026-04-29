using System.Windows;

namespace InkboardPdfStudio.Editor.Core;

public static class ToolbarDockMath
{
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
