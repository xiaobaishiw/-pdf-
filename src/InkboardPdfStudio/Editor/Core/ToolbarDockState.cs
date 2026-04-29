namespace InkboardPdfStudio.Editor.Core;

public sealed record ToolbarDockState(ToolbarDockEdge Edge, double Offset)
{
    public ToolbarOrientation Orientation => Edge is ToolbarDockEdge.Left or ToolbarDockEdge.Right
        ? ToolbarOrientation.Vertical
        : ToolbarOrientation.Horizontal;
}
