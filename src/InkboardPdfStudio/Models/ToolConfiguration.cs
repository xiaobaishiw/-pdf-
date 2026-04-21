using Color = System.Windows.Media.Color;

namespace InkboardPdfStudio.Models;

public sealed class ToolConfiguration
{
    public Color Color { get; set; }

    public double Thickness { get; set; }

    public double Opacity { get; set; } = 1.0;
}
