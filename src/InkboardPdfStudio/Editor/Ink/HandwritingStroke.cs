using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingStroke(
    int PageNumber,
    EditorToolKind Tool,
    Color Color,
    double Thickness,
    double Opacity,
    bool SmoothLines,
    IReadOnlyList<HandwritingPoint> Points);
