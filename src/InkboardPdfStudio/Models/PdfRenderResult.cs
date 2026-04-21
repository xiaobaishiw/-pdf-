namespace InkboardPdfStudio.Models;

public sealed class PdfRenderResult
{
    public bool Success { get; init; }

    public string? OutputImagePath { get; init; }

    public int PixelWidth { get; init; }

    public int PixelHeight { get; init; }

    public string Message { get; init; } = string.Empty;
}
