namespace InkboardPdfStudio.Models;

public sealed class CanvasStateData
{
    public string? InkPayload { get; set; }

    public string? RedoPayload { get; set; }

    public double SurfaceWidth { get; set; }

    public double SurfaceHeight { get; set; }
}
