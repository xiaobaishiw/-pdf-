namespace InkboardPdfStudio.Services.PdfEngine;

public sealed record PdfEnginePageLayout(double Width, double Height, double Rotation, bool HasNativeText = false);
