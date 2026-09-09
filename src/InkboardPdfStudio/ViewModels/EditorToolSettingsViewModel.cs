using System.Globalization;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class EditorToolSettingsViewModel : ObservableObject
{
    private double _thickness;
    private double _opacity;
    private bool _smoothLines;
    private bool _linePredictionEnabled;
    private bool _penTipHighlightEnabled;
    private bool _temporaryEraserSyncsTipSize;
    private bool _isCustomColorPickerOpen;
    private byte _red;
    private byte _green;
    private byte _blue;

    public EditorToolSettingsViewModel(
        EditorToolKind tool,
        Color color,
        double thickness,
        double opacity,
        bool smoothLines,
        bool linePredictionEnabled = false,
        bool penTipHighlightEnabled = false,
        bool temporaryEraserSyncsTipSize = false)
    {
        Tool = tool;
        _red = color.R;
        _green = color.G;
        _blue = color.B;
        _thickness = thickness;
        _opacity = opacity;
        _smoothLines = smoothLines;
        _linePredictionEnabled = linePredictionEnabled;
        _penTipHighlightEnabled = penTipHighlightEnabled;
        _temporaryEraserSyncsTipSize = temporaryEraserSyncsTipSize;
    }

    public EditorToolKind Tool { get; }

    public bool HasColor => Tool is EditorToolKind.Pen or EditorToolKind.Highlighter
        or EditorToolKind.Shape or EditorToolKind.Comment;

    public bool HasThickness => Tool is not EditorToolKind.Select and not EditorToolKind.Lasso;

    public bool HasOpacity => HasColor;

    public bool HasLinePrediction => Tool is EditorToolKind.Pen
        or EditorToolKind.Highlighter;

    public double Thickness
    {
        get => _thickness;
        set => SetProperty(ref _thickness, Math.Clamp(value, 0.5, 24));
    }

    public double Opacity
    {
        get => _opacity;
        set => SetProperty(ref _opacity, Math.Clamp(value, 0.05, 1.0));
    }

    public bool SmoothLines
    {
        get => _smoothLines;
        set => SetProperty(ref _smoothLines, value);
    }

    public bool LinePredictionEnabled
    {
        get => _linePredictionEnabled;
        set => SetProperty(ref _linePredictionEnabled, value);
    }

    public bool PenTipHighlightEnabled
    {
        get => _penTipHighlightEnabled;
        set => SetProperty(ref _penTipHighlightEnabled, value);
    }

    public bool TemporaryEraserSyncsTipSize
    {
        get => _temporaryEraserSyncsTipSize;
        set => SetProperty(ref _temporaryEraserSyncsTipSize, value);
    }

    public bool IsCustomColorPickerOpen
    {
        get => _isCustomColorPickerOpen;
        set => SetProperty(ref _isCustomColorPickerOpen, value);
    }

    public byte Red
    {
        get => _red;
        set
        {
            if (SetProperty(ref _red, value))
            {
                RaisePropertyChanged(nameof(Color));
                RaisePropertyChanged(nameof(RgbText));
            }
        }
    }

    public byte Green
    {
        get => _green;
        set
        {
            if (SetProperty(ref _green, value))
            {
                RaisePropertyChanged(nameof(Color));
                RaisePropertyChanged(nameof(RgbText));
            }
        }
    }

    public byte Blue
    {
        get => _blue;
        set
        {
            if (SetProperty(ref _blue, value))
            {
                RaisePropertyChanged(nameof(Color));
                RaisePropertyChanged(nameof(RgbText));
            }
        }
    }

    public Color Color => Color.FromArgb(
        (byte)Math.Clamp((int)Math.Round(Opacity * 255.0), 0, 255),
        Red,
        Green,
        Blue);

    public string RgbText => FormattableString.Invariant($"{Red}, {Green}, {Blue}");

    public void ApplyPresetColor(Color color)
    {
        Red = color.R;
        Green = color.G;
        Blue = color.B;
    }

    public void ApplyRgbText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
        {
            return;
        }

        if (byte.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var red) &&
            byte.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var green) &&
            byte.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var blue))
        {
            Red = red;
            Green = green;
            Blue = blue;
        }
    }
}
