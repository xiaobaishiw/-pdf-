using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class CommentAnnotationViewModel : ObservableObject
{
    private double _displayX;
    private double _displayY;
    private string _text;
    private bool _isSelected;
    private Color _borderColor = Color.FromRgb(229, 209, 139);
    private Color _fillColor = Color.FromRgb(255, 253, 244);
    private double _borderThickness = 3;
    private double _viewportCompensationScale = 1.0;
    private double _displayCardWidth = 220;
    private double _displayCardMinHeight = 128;
    private double _displayCardPadding = 14;
    private double _displayCardCornerRadius = 14;
    private double _displayFontSize = 12;
    private CommentAnnotationKind _kind;
    private string? _layerId;

    public CommentAnnotationViewModel(
        int pageNumber,
        double baseX,
        double baseY,
        string text,
        string? id = null,
        CommentAnnotationKind kind = CommentAnnotationKind.Text,
        string? layerId = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        _text = text;
        _kind = kind;
        _layerId = layerId;
    }

    public string Id { get; }

    public int PageNumber { get; }

    public double BaseX { get; private set; }

    public double BaseY { get; private set; }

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
        set => SetProperty(ref _borderThickness, Math.Clamp(value, 0.5, 20));
    }

    public SolidColorBrush BorderBrush => new(BorderColor);

    public SolidColorBrush FillBrush => new(FillColor);

    public double ViewportCompensationScale
    {
        get => _viewportCompensationScale;
        private set => SetProperty(ref _viewportCompensationScale, value);
    }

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

    public static CommentAnnotationViewModel Create(
        int pageNumber,
        Point displayPosition,
        double pageScale,
        string text = "",
        CommentAnnotationKind kind = CommentAnnotationKind.Text,
        string? layerId = null)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var comment = new CommentAnnotationViewModel(
            pageNumber,
            displayPosition.X / scale,
            displayPosition.Y / scale,
            text,
            kind: kind,
            layerId: layerId);
        comment.UpdateDisplayPosition(scale);
        return comment;
    }

    public void UpdateDisplayPosition(double pageScale)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        X = BaseX * scale;
        Y = BaseY * scale;
    }

    public void UpdateViewportCompensationScale(double viewportZoom)
    {
        ViewportCompensationScale = 1.0 / Math.Max(0.1, viewportZoom);
        DisplayCardWidth = 220 * ViewportCompensationScale;
        DisplayCardMinHeight = 128 * ViewportCompensationScale;
        DisplayCardPadding = 14 * ViewportCompensationScale;
        DisplayCardCornerRadius = 14 * ViewportCompensationScale;
        DisplayFontSize = 12 * ViewportCompensationScale;
    }

    public void TranslateInWorld(Vector delta)
    {
        BaseX += delta.X;
        BaseY += delta.Y;
        UpdateDisplayPosition(1);
    }

    public void MoveByDisplayDelta(Vector displayDelta, double pageScale, Size basePageSize, Size displaySize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var commentBaseWidth = Math.Max(0, displaySize.Width / scale);
        var commentBaseHeight = Math.Max(0, displaySize.Height / scale);
        var maxBaseX = Math.Max(0, basePageSize.Width - commentBaseWidth);
        var maxBaseY = Math.Max(0, basePageSize.Height - commentBaseHeight);

        BaseX = Math.Clamp(BaseX + (displayDelta.X / scale), 0, maxBaseX);
        BaseY = Math.Clamp(BaseY + (displayDelta.Y / scale), 0, maxBaseY);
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
        var baseWidth = Math.Max(0, displaySize.Width / scale);
        var baseHeight = Math.Max(0, displaySize.Height / scale);
        var center = new Point(BaseX + (baseWidth / 2), BaseY + (baseHeight / 2));
        var pivot = new Point(displayPivot.X / scale, displayPivot.Y / scale);
        var nextCenter = new Point(
            pivot.X + ((center.X - pivot.X) * scaleX),
            pivot.Y + ((center.Y - pivot.Y) * scaleY));
        BaseX = Math.Clamp(nextCenter.X - (baseWidth / 2), 0, Math.Max(0, basePageSize.Width - baseWidth));
        BaseY = Math.Clamp(nextCenter.Y - (baseHeight / 2), 0, Math.Max(0, basePageSize.Height - baseHeight));
        UpdateDisplayPosition(scale);
    }

}
