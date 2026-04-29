using System.Windows;

namespace InkboardPdfStudio.Services.Documents;

public sealed record PdfTextSelectionResult(string Text, IReadOnlyList<Rect> HighlightBounds)
{
    public static PdfTextSelectionResult Empty { get; } = new(string.Empty, Array.Empty<Rect>());
}
