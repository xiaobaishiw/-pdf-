namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingPageState(
    int PageNumber,
    IReadOnlyList<HandwritingStroke> Strokes,
    double LayoutWidth = 0,
    double LayoutHeight = 0,
    string? SerializedInk = null,
    int SerializedInkStrokeCount = 0,
    int SerializedInkPointCount = 0);
