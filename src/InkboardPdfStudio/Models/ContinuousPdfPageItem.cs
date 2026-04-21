using System.Windows.Ink;
using System.Windows.Media;

namespace InkboardPdfStudio.Models;

public sealed class ContinuousPdfPageItem
{
    public int PageNumber { get; init; }

    public ImageSource? Preview { get; init; }

    public double Width { get; init; }

    public double Height { get; init; }

    public StrokeCollection Ink { get; init; } = [];
}
