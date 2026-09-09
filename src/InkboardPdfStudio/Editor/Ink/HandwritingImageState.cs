using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingImageState(
    int PageNumber,
    double X,
    double Y,
    double Width,
    double Height,
    string ImageId,
    double Rotation = 0,
    Color? BorderColor = null,
    double BorderThickness = 0);
