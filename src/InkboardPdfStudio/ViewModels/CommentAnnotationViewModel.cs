using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class CommentAnnotationViewModel : ObservableObject
{
    /// <summary>Default marker (bubble) size in screen units.</summary>
    public const double DefaultMarkerSize = 28;

    /// <summary>默认避让半径（文档单位）：该半径内不允许放置第二条注释。</summary>
    public const double DefaultBoundaryRadius = 22;

    private double _baseX;
    private double _baseY;
    private double _displayX;
    private double _displayY;
    private string _text;
    private bool _isSelected;
    private Color _borderColor = Color.FromRgb(229, 209, 139);
    private Color _fillColor = Color.FromRgb(255, 253, 244);
    private Color _markerColor = Color.FromRgb(37, 99, 235);
    private Color _textColor = Color.FromRgb(37, 49, 66);
    private double _borderThickness = 3;
    private double _displayCardWidth = 220;
    private double _displayCardMinHeight = 128;
    private double _displayCardPadding = 14;
    private double _displayCardCornerRadius = 14;
    private double _displayFontSize = 12;
    private double _cardWidth = 390;
    private double _cardMinHeight = 150;
    private double _cardPadding = 22;
    private double _cardCornerRadius = 16;
    private double _fontSize = 14;
    private bool _showHoverPreview = true;
    private double _markerSize = DefaultMarkerSize;
    private double _markerCornerRadius = 6;
    private double _markerPadding = 3;
    private double _boundaryRadius = DefaultBoundaryRadius;
    private double _displayMarkerSize = DefaultMarkerSize;
    private double _displayMarkerDotSize = 2.4;
    private CommentAnnotationKind _kind;
    private string? _layerId;
    private double _positionScale = 1.0;

    public CommentAnnotationViewModel(
        int pageNumber,
        double baseX,
        double baseY,
        string text,
        string? id = null,
        CommentAnnotationKind kind = CommentAnnotationKind.Text,
        string? layerId = null,
        Color? markerColor = null,
        Color? cardBorderColor = null,
        Color? cardFillColor = null,
        Color? textColor = null,
        double? cardWidth = null,
        double? cardMinHeight = null,
        double? cardPadding = null,
        double? cardCornerRadius = null,
        double? fontSize = null,
        bool? showHoverPreview = null,
        double? markerSize = null,
        double? markerCornerRadius = null,
        double? markerPadding = null,
        double? boundaryRadius = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        _text = text;
        _kind = kind;
        _layerId = layerId;
        _markerColor = markerColor ?? _markerColor;
        _borderColor = cardBorderColor ?? _borderColor;
        _fillColor = cardFillColor ?? _fillColor;
        _textColor = textColor ?? _textColor;
        _cardWidth = cardWidth is > 0 ? Math.Clamp(cardWidth.Value, 280, 680) : _cardWidth;
        _cardMinHeight = cardMinHeight is > 0 ? Math.Clamp(cardMinHeight.Value, 100, 420) : _cardMinHeight;
        _cardPadding = cardPadding is > 0 ? Math.Clamp(cardPadding.Value, 8, 40) : _cardPadding;
        _cardCornerRadius = cardCornerRadius is >= 0 ? Math.Clamp(cardCornerRadius.Value, 0, 32) : _cardCornerRadius;
        _fontSize = fontSize is > 0 ? Math.Clamp(fontSize.Value, 10, 24) : _fontSize;
        _showHoverPreview = showHoverPreview ?? true;
        // The bubble size is a document size (page/whiteboard units), so it is allowed to be
        // small in a strongly zoomed document or large in a wide one.
        _markerSize = markerSize is > 0 ? Math.Clamp(markerSize.Value, 4, 128) : _markerSize;
        _markerCornerRadius = markerCornerRadius is >= 0 ? Math.Clamp(markerCornerRadius.Value, 0, 12) : _markerCornerRadius;
        _markerPadding = markerPadding is >= 0 ? Math.Clamp(markerPadding.Value, 0, 8) : _markerPadding;
        _boundaryRadius = boundaryRadius is >= 0 ? Math.Clamp(boundaryRadius.Value, 0, 250) : _boundaryRadius;
        RefreshDisplayCardMetrics();
    }

    public string Id { get; }

    public int PageNumber { get; }

    /// <summary>
    /// Anchor of the bubble in document (page/whiteboard) units. The anchor is the
    /// center of the bubble, so a bubble keeps pointing at the same document point
    /// no matter which zoom level it is rendered with.
    /// Base* 被白板模板直接绑定为画布定位；必须带变更通知，否则拖动时只有选框更新。
    /// </summary>
    public double BaseX
    {
        get => _baseX;
        private set => SetProperty(ref _baseX, value);
    }

    public double BaseY
    {
        get => _baseY;
        private set => SetProperty(ref _baseY, value);
    }

    public double X
    {
        get => _displayX;
        private set => SetProperty(ref _displayX, value);
    }

    public double Y
    {
        get => _displayY;
        private set => SetProperty(ref _displayY, value);
    }

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public CommentAnnotationKind Kind
    {
        get => _kind;
        set
        {
            if (SetProperty(ref _kind, value))
            {
                RaisePropertyChanged(nameof(IsTextComment));
                RaisePropertyChanged(nameof(IsLayerComment));
            }
        }
    }

    public string? LayerId
    {
        get => _layerId;
        set => SetProperty(ref _layerId, value);
    }

    public bool IsTextComment => Kind == CommentAnnotationKind.Text;

    public bool IsLayerComment => Kind == CommentAnnotationKind.Layer;

    public Color BorderColor
    {
        get => _borderColor;
        set
        {
            if (SetProperty(ref _borderColor, value))
            {
                RaisePropertyChanged(nameof(BorderBrush));
            }
        }
    }

    public Color MarkerColor
    {
        get => _markerColor;
        set
        {
            if (SetProperty(ref _markerColor, value))
            {
                RaisePropertyChanged(nameof(MarkerBrush));
            }
        }
    }

    public Color TextColor
    {
        get => _textColor;
        set
        {
            if (SetProperty(ref _textColor, value))
            {
                RaisePropertyChanged(nameof(TextBrush));
            }
        }
    }

    public Color FillColor
    {
        get => _fillColor;
        set
        {
            if (SetProperty(ref _fillColor, value))
            {
                RaisePropertyChanged(nameof(FillBrush));
            }
        }
    }

    public double BorderThickness
    {
        get => _borderThickness;
        set => SetProperty(ref _borderThickness, ClampFinite(value, _borderThickness, 0.5, 20));
    }

    // 显示层暗色适配：*Color 属性永远是作者色（存储/取色用）；派生 Brush 在
    // 渲染前映射（暗色下浅填充→深、深文字→白、近黑图标→白），主题切换时
    // 由 RefreshThemeBrushes 统一触发重读。存储数据不受影响。
    public SolidColorBrush BorderBrush => new(ThemeDisplayColor.MapBorder(BorderColor));

    public SolidColorBrush FillBrush => new(ThemeDisplayColor.MapLightFill(FillColor));

    public SolidColorBrush MarkerBrush => new(ThemeDisplayColor.MapInk(MarkerColor, IsOnDarkDocumentSurface));

    public SolidColorBrush TextBrush => new(ThemeDisplayColor.MapText(TextColor));

    /// <summary>图标所在文档表面是否为深色（白板翻黑后为 true；PDF 页保持浅色）。</summary>
    public bool IsOnDarkDocumentSurface { get; set; }

    /// <summary>主题切换后重算派生画刷（绑定自动刷新）。</summary>
    public void RefreshThemeBrushes()
    {
        RaisePropertyChanged(nameof(BorderBrush));
        RaisePropertyChanged(nameof(FillBrush));
        RaisePropertyChanged(nameof(MarkerBrush));
        RaisePropertyChanged(nameof(TextBrush));
    }

    public double CardWidth
    {
        get => _cardWidth;
        set
        {
            if (SetProperty(ref _cardWidth, ClampFinite(value, _cardWidth, 280, 680)))
            {
                RefreshDisplayCardMetrics();
            }
        }
    }

    public double CardMinHeight
    {
        get => _cardMinHeight;
        set
        {
            if (SetProperty(ref _cardMinHeight, ClampFinite(value, _cardMinHeight, 100, 420)))
            {
                RefreshDisplayCardMetrics();
            }
        }
    }

    public double CardPadding
    {
        get => _cardPadding;
        set
        {
            if (SetProperty(ref _cardPadding, ClampFinite(value, _cardPadding, 8, 40)))
            {
                RaisePropertyChanged(nameof(CardPaddingThickness));
                RefreshDisplayCardMetrics();
            }
        }
    }

    public double CardCornerRadius
    {
        get => _cardCornerRadius;
        set
        {
            if (SetProperty(ref _cardCornerRadius, ClampFinite(value, _cardCornerRadius, 0, 32)))
            {
                RaisePropertyChanged(nameof(CardCornerRadiusValue));
                RefreshDisplayCardMetrics();
            }
        }
    }

    public double FontSize
    {
        get => _fontSize;
        set
        {
            if (SetProperty(ref _fontSize, ClampFinite(value, _fontSize, 10, 24)))
            {
                RefreshDisplayCardMetrics();
            }
        }
    }

    public bool ShowHoverPreview
    {
        get => _showHoverPreview;
        set => SetProperty(ref _showHoverPreview, value);
    }

    public double MarkerSize
    {
        get => _markerSize;
        set
        {
            if (SetProperty(ref _markerSize, ClampFinite(value, _markerSize, 4, 128)))
            {
                RefreshDisplayMarkerMetrics();
            }
        }
    }

    public double MarkerCornerRadius
    {
        get => _markerCornerRadius;
        set
        {
            if (SetProperty(ref _markerCornerRadius, ClampFinite(value, _markerCornerRadius, 0, 12)))
            {
                RaisePropertyChanged(nameof(MarkerCornerRadiusValue));
            }
        }
    }

    public double MarkerPadding
    {
        get => _markerPadding;
        set
        {
            if (SetProperty(ref _markerPadding, ClampFinite(value, _markerPadding, 0, 8)))
            {
                RaisePropertyChanged(nameof(MarkerPaddingThickness));
            }
        }
    }

    /// <summary>避让半径（文档单位）：该注释周围此半径内不允许放置第二条注释。</summary>
    public double BoundaryRadius
    {
        get => _boundaryRadius;
        set => SetProperty(ref _boundaryRadius, ClampFinite(value, _boundaryRadius, 0, 250));
    }

    public Thickness CardPaddingThickness => new(CardPadding);

    public Thickness MarkerPaddingThickness => new(MarkerPadding);

    public CornerRadius CardCornerRadiusValue => new(CardCornerRadius);

    public CornerRadius MarkerCornerRadiusValue => new(MarkerCornerRadius);

    public double DisplayCardWidth
    {
        get => _displayCardWidth;
        private set => SetProperty(ref _displayCardWidth, value);
    }

    public double DisplayCardMinHeight
    {
        get => _displayCardMinHeight;
        private set => SetProperty(ref _displayCardMinHeight, value);
    }

    public double DisplayCardPadding
    {
        get => _displayCardPadding;
        private set => SetProperty(ref _displayCardPadding, value);
    }

    public double DisplayCardCornerRadius
    {
        get => _displayCardCornerRadius;
        private set => SetProperty(ref _displayCardCornerRadius, value);
    }

    public double DisplayFontSize
    {
        get => _displayFontSize;
        private set => SetProperty(ref _displayFontSize, value);
    }

    public double DisplayMarkerSize
    {
        get => _displayMarkerSize;
        private set => SetProperty(ref _displayMarkerSize, value);
    }

    public double DisplayMarkerDotSize
    {
        get => _displayMarkerDotSize;
        private set => SetProperty(ref _displayMarkerDotSize, value);
    }

    public static CommentAnnotationViewModel Create(
        int pageNumber,
        Point anchorPosition,
        double pageScale,
        string text = "",
        CommentAnnotationKind kind = CommentAnnotationKind.Text,
        string? layerId = null)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var comment = new CommentAnnotationViewModel(
            pageNumber,
            anchorPosition.X / scale,
            anchorPosition.Y / scale,
            text,
            kind: kind,
            layerId: layerId);
        comment.UpdateDisplayPosition(scale);
        return comment;
    }

    public void UpdateDisplayPosition(double pageScale)
    {
        _positionScale = pageScale > 0 ? pageScale : 1.0;
        RefreshDisplayCardMetrics();
    }

    /// <summary>
    /// 拖拽选框手柄调整图标大小：方形图标按统一因子等比缩放，
    /// 锚点按“对侧锚点固定”随 pivot 位移，与图片缩放规则一致。
    /// </summary>
    public void ResizeMarker(double factor, Point displayPivot, double pageScale, Size basePageSize)
    {
        if (double.IsNaN(factor) || factor <= 0)
        {
            return;
        }

        var scale = pageScale > 0 ? pageScale : 1.0;
        var currentSize = Math.Max(4, MarkerSize);
        var nextSize = Math.Clamp(currentSize * factor, 4, 128);
        var appliedFactor = nextSize / currentSize;

        var halfExtent = Math.Max(0, nextSize / 2) + 22;
        var pivot = new Point(displayPivot.X / scale, displayPivot.Y / scale);
        var nextCenterX = pivot.X + ((BaseX - pivot.X) * appliedFactor);
        var nextCenterY = pivot.Y + ((BaseY - pivot.Y) * appliedFactor);

        MarkerSize = nextSize;
        BaseX = ClampAnchor(nextCenterX, halfExtent, basePageSize.Width);
        BaseY = ClampAnchor(nextCenterY, halfExtent, basePageSize.Height);
        UpdateDisplayPosition(scale);
    }

    public void ApplySettings(EditorToolSettingsViewModel settings)
    {
        MarkerColor = settings.Color;
        BorderColor = settings.CommentBorderColor;
        FillColor = settings.CommentFillColor;
        TextColor = settings.CommentTextColor;
        BorderThickness = settings.CommentBorderThickness;
        CardWidth = settings.CommentCardWidth;
        CardMinHeight = settings.CommentCardMinHeight;
        CardPadding = settings.CommentCardPadding;
        CardCornerRadius = settings.CommentCardCornerRadius;
        FontSize = settings.CommentFontSize;
        ShowHoverPreview = settings.CommentShowHoverPreview;
        MarkerSize = settings.CommentMarkerSize;
        MarkerCornerRadius = settings.CommentMarkerCornerRadius;
        MarkerPadding = settings.CommentMarkerPadding;
        BoundaryRadius = settings.CommentBoundaryRadius;
    }

    private void RefreshDisplayCardMetrics()
    {
        // Hover cards live in a ToolTip, which is hosted by a popup window and is
        // therefore never affected by the document/viewport transform. Their metrics
        // stay in screen units so the card keeps the same readable size at any zoom.
        DisplayCardWidth = CardWidth;
        DisplayCardMinHeight = CardMinHeight;
        DisplayCardPadding = CardPadding;
        DisplayCardCornerRadius = CardCornerRadius;
        DisplayFontSize = FontSize;
        RefreshDisplayMarkerMetrics();
    }

    private void RefreshDisplayMarkerMetrics()
    {
        // The bubble belongs to the document, so its size follows the page/whiteboard scale
        // and grows and shrinks together with the rest of the content.
        DisplayMarkerSize = MarkerSize * _positionScale;
        DisplayMarkerDotSize = Math.Clamp(FontSize * 0.18, 1.8, 5.2);
        // The marker is anchored by its center, so the top-left corner is half a marker away
        // from the anchor at the current document scale.
        var halfMarker = DisplayMarkerSize / 2;
        X = (BaseX * _positionScale) - halfMarker;
        Y = (BaseY * _positionScale) - halfMarker;
    }

    private static double ClampFinite(double value, double fallback, double minimum, double maximum)
        => double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;

    public void TranslateInWorld(Vector delta)
    {
        BaseX += delta.X;
        BaseY += delta.Y;
        UpdateDisplayPosition(_positionScale);
    }

    public void MoveByDisplayDelta(Vector displayDelta, double pageScale, Size basePageSize, Size displaySize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var halfWidth = Math.Max(0, displaySize.Width / scale) / 2;
        var halfHeight = Math.Max(0, displaySize.Height / scale) / 2;

        BaseX = ClampAnchor(BaseX + (displayDelta.X / scale), halfWidth, basePageSize.Width);
        BaseY = ClampAnchor(BaseY + (displayDelta.Y / scale), halfHeight, basePageSize.Height);
        UpdateDisplayPosition(scale);
    }

    public void ScaleAroundDisplayPoint(double scaleFactor, Point displayPivot, double pageScale, Size basePageSize)
        => ScaleAroundDisplayPoint(scaleFactor, scaleFactor, displayPivot, pageScale, basePageSize);

    public void ScaleAroundDisplayPoint(
        double scaleX,
        double scaleY,
        Point displayPivot,
        double pageScale,
        Size basePageSize)
        => ScaleAroundDisplayPoint(
            scaleX,
            scaleY,
            displayPivot,
            pageScale,
            basePageSize,
            new Size(220, 140));

    public void ScaleAroundDisplayPoint(
        double scaleX,
        double scaleY,
        Point displayPivot,
        double pageScale,
        Size basePageSize,
        Size displaySize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var halfWidth = Math.Max(0, displaySize.Width / scale) / 2;
        var halfHeight = Math.Max(0, displaySize.Height / scale) / 2;
        var pivot = new Point(displayPivot.X / scale, displayPivot.Y / scale);
        var nextCenterX = pivot.X + ((BaseX - pivot.X) * scaleX);
        var nextCenterY = pivot.Y + ((BaseY - pivot.Y) * scaleY);
        BaseX = ClampAnchor(nextCenterX, halfWidth, basePageSize.Width);
        BaseY = ClampAnchor(nextCenterY, halfHeight, basePageSize.Height);
        UpdateDisplayPosition(scale);
    }

    private static double ClampAnchor(double value, double halfSize, double pageSize)
    {
        if (pageSize <= 0)
        {
            return Math.Max(0, value);
        }

        return Math.Clamp(value, halfSize, Math.Max(halfSize, pageSize - halfSize));
    }
}
