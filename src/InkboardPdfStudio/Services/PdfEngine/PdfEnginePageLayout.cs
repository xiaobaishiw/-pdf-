namespace InkboardPdfStudio.Services.PdfEngine;

public sealed record PdfEnginePageLayout(double Width, double Height, double Rotation, bool HasNativeText = false)
{
    internal PageLink[] Links { get; init; } = [];
    internal AnnotationDisplay Annotations { get; init; }
    public Text.PageCoordinates Coordinates { get; init; } = new(0,0,Width,Height,0);
}
