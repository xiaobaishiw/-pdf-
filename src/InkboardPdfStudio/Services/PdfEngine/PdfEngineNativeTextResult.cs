using System.Windows;

namespace InkboardPdfStudio.Services.PdfEngine;

public sealed record PdfEngineNativeTextResult(bool IsAvailable, string Text, IReadOnlyList<Rect> HighlightBounds);
