namespace InkboardPdfStudio.Editor.Core;

public sealed record ViewportState(double Zoom, double OffsetX, double OffsetY)
{
    public static ViewportState Default { get; } = new(1.0, 0.0, 0.0);

    public ViewportState ZoomBy(double factor)
    {
        var zoom = ClampZoom(Zoom * factor);
        return this with { Zoom = zoom };
    }

    public ViewportState PanBy(double deltaX, double deltaY)
    {
        return this with
        {
            OffsetX = OffsetX + deltaX,
            OffsetY = OffsetY + deltaY,
        };
    }

    public ViewportState Reset()
    {
        return Default;
    }

    private static double ClampZoom(double zoom)
    {
        return Math.Clamp(zoom, 0.25, 15.0);
    }
}
