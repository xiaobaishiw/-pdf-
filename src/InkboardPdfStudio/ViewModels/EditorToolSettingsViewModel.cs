using System.Globalization;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class ThicknessPresetViewModel : ObservableObject
{
    private double _value;
    private bool _isSelected;
    private readonly int _number;

    internal ThicknessPresetViewModel(int index, Action choose)
    {
        _number = index + 1;
        ChooseCommand = new RelayCommand(choose);
    }

    public RelayCommand ChooseCommand { get; }
    public double Value
    {
        get => _value;
        internal set
        {
            if (!SetProperty(ref _value, value)) return;
            RaisePropertyChanged(nameof(DotSize));
            RaisePropertyChanged(nameof(Description));
        }
    }
    public bool IsSelected
    {
        get => _isSelected;
        internal set
        {
            if (SetProperty(ref _isSelected, value)) RaisePropertyChanged(nameof(Description));
        }
    }
    public double DotSize => Math.Min(17, 1.5 + 3.2 * Math.Sqrt(Value));
    public string Description => $"第 {_number} 档 · {Value:0.#}" +
        (IsSelected ? " · 已选中，拖动下方滑条调整" : " · 点选后可调节并记忆");
}

public sealed class EditorToolSettingsViewModel : ObservableObject
{
    private double _thickness;
    private double _opacity;
    private bool _smoothLines;
    private bool _penTipHighlightEnabled;
    private TipHighlightMode _tipHighlightMode = TipHighlightMode.Ring;
    private double _penTipMinimumSize = 10.0;
    private Color _commentBorderColor = Color.FromRgb(184, 199, 219);
    private Color _commentFillColor = Color.FromRgb(247, 250, 252);
    private Color _commentTextColor = Color.FromRgb(37, 49, 66);
    private double _commentBorderThickness = 1.5;
    private double _commentCardWidth = 390;
    private double _commentCardMinHeight = 150;
    private double _commentCardPadding = 22;
    private double _commentCardCornerRadius = 16;
    private double _commentFontSize = 14;
    private bool _commentShowHoverPreview = true;
    private double _commentMarkerSize = 28;
    private double _commentMarkerCornerRadius = 6;
    private double _commentMarkerPadding = 3;
    private double _commentBoundaryRadius = 22;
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
        bool penTipHighlightEnabled = false)
    {
        Tool = tool;
        _red = color.R;
        _green = color.G;
        _blue = color.B;
        _thickness = Math.Clamp(thickness, 0.5, 24);
        if (HasThickness)
        {
            ThicknessPresets = Enumerable.Range(0, 4)
                .Select(index => new ThicknessPresetViewModel(index, () => SelectThicknessPreset(index)))
                .ToArray();
            RestoreThickness(_thickness, null, null);
        }
        _opacity = opacity;
        _smoothLines = smoothLines;
        _penTipHighlightEnabled = penTipHighlightEnabled;
    }

    public EditorToolKind Tool { get; }

    public string QuickTitle => Tool switch
    {
        EditorToolKind.Select => "选取",
        EditorToolKind.Pen => "铅笔",
        EditorToolKind.Highlighter => "荧光笔",
        EditorToolKind.Eraser => "整笔橡皮",
        EditorToolKind.Shape => "形状",
        EditorToolKind.Lasso => "套索",
        EditorToolKind.Comment => "批注",
        _ => "工具"
    };

    public bool IsSelectionTool => Tool is EditorToolKind.Select or EditorToolKind.Lasso;
    public string QuickSizeLabel => Tool == EditorToolKind.Eraser ? "擦除范围" : "粗细";
    public string QuickEraserLabel => Tool == EditorToolKind.Eraser ? "返回上个工具" : "切换橡皮";

    public bool HasColor => Tool is EditorToolKind.Pen or EditorToolKind.Highlighter
        or EditorToolKind.Shape or EditorToolKind.Comment;

    public bool HasThickness => Tool is not EditorToolKind.Select and not EditorToolKind.Lasso and not EditorToolKind.Comment;

    public bool HasOpacity => HasColor && Tool != EditorToolKind.Comment;

    public bool HasLineSmoothing => Tool is EditorToolKind.Pen or EditorToolKind.Highlighter or EditorToolKind.Shape;

    public bool HasCommentSettings => Tool == EditorToolKind.Comment;

    public bool HasHoldToShape => Tool == EditorToolKind.Pen;

    public IReadOnlyList<ThicknessPresetViewModel> ThicknessPresets { get; } = [];
    public int ActiveThicknessPreset { get; private set; }

    internal void RestoreThickness(double thickness, double[]? saved, int? active)
    {
        if (!double.IsFinite(thickness)) thickness = _thickness;
        thickness = Math.Clamp(thickness, 0.5, 24);
        if (!HasThickness)
        {
            Thickness = thickness;
            return;
        }

        // An older profile has only a single width. Put it in the nearest
        // slot without snapping the user's current stroke to a new value.
        double[] defaults = Tool switch
        {
            EditorToolKind.Highlighter => [5, 10, 16, 22],
            EditorToolKind.Eraser => [4, 8, 14, 22],
            EditorToolKind.Shape => [1, 2.5, 5, 10],
            _ => [1, 2, 3, 6]
        };
        bool valid = saved is { Length: 4 } && saved.All(v => v is >= 0.5 and <= 24);
        var values = valid ? saved! : defaults;
        ActiveThicknessPreset = valid && active is >= 0 and < 4 ? active.Value :
            Enumerable.Range(0, values.Length).MinBy(i => Math.Abs(values[i] - thickness));
        for (int i = 0; i < ThicknessPresets.Count; i++)
        {
            var slot = ThicknessPresets[i];
            slot.IsSelected = i == ActiveThicknessPreset;
            slot.Value = slot.IsSelected ? thickness : values[i];
        }
        Thickness = thickness;
    }

    private void SelectThicknessPreset(int index)
    {
        if (index == ActiveThicknessPreset) return;
        ThicknessPresets[ActiveThicknessPreset].IsSelected = false;
        ActiveThicknessPreset = index;
        var slot = ThicknessPresets[index];
        slot.IsSelected = true;
        // Two slots may intentionally have the same value. Persist the choice too.
        _thickness = slot.Value;
        RaisePropertyChanged(nameof(Thickness));
    }

    public double Thickness
    {
        get => _thickness;
        set
        {
            if (!double.IsFinite(value)) return;
            var width = Math.Clamp(value, 0.5, 24);
            if (HasThickness) ThicknessPresets[ActiveThicknessPreset].Value = width;
            SetProperty(ref _thickness, width);
        }
    }

    public double Opacity
    {
        get => _opacity;
        set
        {
            if (SetProperty(ref _opacity, Math.Clamp(value, 0.05, 1.0)))
            {
                RaisePropertyChanged(nameof(Color));
                RaisePropertyChanged(nameof(CommentMarkerBrush));
            }
        }
    }

    public bool SmoothLines
    {
        get => _smoothLines;
        set => SetProperty(ref _smoothLines, value);
    }

    public bool PenTipHighlightEnabled
    {
        get => _penTipHighlightEnabled;
        set => SetProperty(ref _penTipHighlightEnabled, value);
    }

    public TipHighlightMode TipHighlightMode
    {
        get => _tipHighlightMode;
        set
        {
            if (SetProperty(ref _tipHighlightMode, value))
            {
                RaisePropertyChanged(nameof(IsTipHighlightRingMode));
                RaisePropertyChanged(nameof(IsTipHighlightTipMode));
            }
        }
    }

    public bool IsTipHighlightRingMode
    {
        get => _tipHighlightMode == TipHighlightMode.Ring;
        set
        {
            if (value)
            {
                TipHighlightMode = TipHighlightMode.Ring;
            }
        }
    }

    public bool IsTipHighlightTipMode
    {
        get => _tipHighlightMode == TipHighlightMode.Tip;
        set
        {
            if (value)
            {
                TipHighlightMode = TipHighlightMode.Tip;
            }
        }
    }

    /// <summary>
    /// 笔尖模式下的最小显示尺寸（屏幕像素）：笔迹再细，指示点也不会小于该值，
    /// 保证极细的笔也能看清笔尖位置。
    /// </summary>
    public double PenTipMinimumSize
    {
        get => _penTipMinimumSize;
        set => SetProperty(ref _penTipMinimumSize, Math.Clamp(value, 4, 48));
    }

    public Color CommentBorderColor
    {
        get => _commentBorderColor;
        set
        {
            if (SetProperty(ref _commentBorderColor, value))
            {
                RaisePropertyChanged(nameof(CommentBorderBrush));
            }
        }
    }

    public Color CommentFillColor
    {
        get => _commentFillColor;
        set
        {
            if (SetProperty(ref _commentFillColor, value))
            {
                RaisePropertyChanged(nameof(CommentFillBrush));
            }
        }
    }

    public Color CommentTextColor
    {
        get => _commentTextColor;
        set
        {
            if (SetProperty(ref _commentTextColor, value))
            {
                RaisePropertyChanged(nameof(CommentTextBrush));
            }
        }
    }

    public double CommentBorderThickness
    {
        get => _commentBorderThickness;
        set => SetProperty(ref _commentBorderThickness, Math.Clamp(value, 0.5, 8));
    }

    public double CommentCardWidth
    {
        get => _commentCardWidth;
        set => SetProperty(ref _commentCardWidth, Math.Clamp(value, 280, 680));
    }

    public double CommentCardMinHeight
    {
        get => _commentCardMinHeight;
        set => SetProperty(ref _commentCardMinHeight, Math.Clamp(value, 100, 420));
    }

    public double CommentCardPadding
    {
        get => _commentCardPadding;
        set => SetProperty(ref _commentCardPadding, Math.Clamp(value, 8, 40));
    }

    public double CommentCardCornerRadius
    {
        get => _commentCardCornerRadius;
        set => SetProperty(ref _commentCardCornerRadius, Math.Clamp(value, 0, 32));
    }

    public double CommentFontSize
    {
        get => _commentFontSize;
        set => SetProperty(ref _commentFontSize, Math.Clamp(value, 10, 24));
    }

    public bool CommentShowHoverPreview
    {
        get => _commentShowHoverPreview;
        set => SetProperty(ref _commentShowHoverPreview, value);
    }

    public double CommentMarkerSize
    {
        get => _commentMarkerSize;
        set => SetProperty(ref _commentMarkerSize, Math.Clamp(value, 4, 128));
    }

    public double CommentMarkerCornerRadius
    {
        get => _commentMarkerCornerRadius;
        set => SetProperty(ref _commentMarkerCornerRadius, Math.Clamp(value, 0, 12));
    }

    public double CommentMarkerPadding
    {
        get => _commentMarkerPadding;
        set => SetProperty(ref _commentMarkerPadding, Math.Clamp(value, 0, 8));
    }

    /// <summary>新注释默认避让半径（文档单位）。</summary>
    public double CommentBoundaryRadius
    {
        get => _commentBoundaryRadius;
        set => SetProperty(ref _commentBoundaryRadius, Math.Clamp(value, 0, 250));
    }

    public SolidColorBrush CommentBorderBrush => new(CommentBorderColor);

    public SolidColorBrush CommentFillBrush => new(CommentFillColor);

    public SolidColorBrush CommentMarkerBrush => new(Color);

    public SolidColorBrush CommentTextBrush => new(CommentTextColor);

    public void ResetCommentSettings()
    {
        Red = 37;
        Green = 99;
        Blue = 235;
        Opacity = 1;
        CommentBorderColor = Color.FromRgb(184, 199, 219);
        CommentFillColor = Color.FromRgb(247, 250, 252);
        CommentTextColor = Color.FromRgb(37, 49, 66);
        CommentBorderThickness = 1.5;
        CommentCardWidth = 390;
        CommentCardMinHeight = 150;
        CommentCardPadding = 22;
        CommentCardCornerRadius = 16;
        CommentFontSize = 14;
        CommentShowHoverPreview = true;
        CommentMarkerSize = 28;
        CommentMarkerCornerRadius = 6;
        CommentMarkerPadding = 3;
        CommentBoundaryRadius = 22;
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
                RaisePropertyChanged(nameof(CommentMarkerBrush));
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
                RaisePropertyChanged(nameof(CommentMarkerBrush));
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
                RaisePropertyChanged(nameof(CommentMarkerBrush));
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
