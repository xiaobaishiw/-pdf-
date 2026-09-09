using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingShapeState(
    int PageNumber,
    double X,
    double Y,
    double Width,
    double Height,
    Color? StrokeColor = null,
    Color? FillColor = null,
    double StrokeThickness = 0);
