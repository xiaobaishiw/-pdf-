using System.Windows.Ink;

namespace InkboardPdfStudio.Models;

public sealed class CanvasWorkspaceState
{
    public StrokeCollection Ink { get; set; } = [];

    public StrokeCollection Redo { get; set; } = [];

    public double SurfaceWidth { get; set; }

    public double SurfaceHeight { get; set; }
}
