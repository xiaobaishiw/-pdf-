namespace InkboardPdfStudio.Services.PdfEngine;

public sealed record PdfEnginePageLayout(double Width, double Height, double Rotation, bool HasNativeText = false)
{
    public Text.PageCoordinates Coordinates { get; init; } = new(0,0,Width,Height,0);
}
