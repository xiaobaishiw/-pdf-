using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Core;

public sealed record ToolSettingsState(Color Color, double Thickness, double Opacity, bool SmoothLines);
