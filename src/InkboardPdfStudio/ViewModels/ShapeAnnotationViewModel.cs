using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class ShapeAnnotationViewModel : ObservableObject
{
    private double _baseX;
    private double _baseY;
    private double _baseWidth;
    private double _baseHeight;
    private double _displayX;
    private double _displayY;
    private double _displayWidth;
    private double _displayHeight;
    private bool _isSelected;
    private Color _strokeColor = Color.FromRgb(201, 74, 74);
    private Color _fillColor = Color.FromArgb(0x11, 0xC9, 0x4A, 0x4A);
    private double _strokeThickness = 2;
    private double _displayScale = 1;

    public ShapeAnnotationViewModel(int pageNumber, double baseX, double baseY, double baseWidth, double baseHeight)
    {
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        BaseWidth = baseWidth;
        BaseHeight = baseHeight;
    }

    public int PageNumber { get; }

    // Base* 被白板模板直接绑定为画布定位/尺寸；必须带变更通知，
    // 否则拖动/缩放时只有选框更新、图形本体不动。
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

    public double BaseWidth
    {
        get => _baseWidth;
        private set => SetProperty(ref _baseWidth, value);
    }

    public double BaseHeight
    {
        get => _baseHeight;
        private set => SetProperty(ref _baseHeight, value);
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

    public double Width
    {
        get => _displayWidth;
        private set => SetProperty(ref _displayWidth, value);
    }

    public double Height
    {
        get => _displayHeight;
        private set => SetProperty(ref _displayHeight, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public Color StrokeColor
    {
        get => _strokeColor;
        set
        {
            if (SetProperty(ref _strokeColor, value))
            {
                RaisePropertyChanged(nameof(StrokeBrush));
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

    public double StrokeThickness
    {
        get => _strokeThickness;
        set
        {
            if (SetProperty(ref _strokeThickness, Math.Clamp(value, 0.5, 20)))
                RaisePropertyChanged(nameof(DisplayBorder));
        }
    }

    public Thickness DisplayBorder => new(StrokeThickness * _displayScale);

    public SolidColorBrush StrokeBrush => new(StrokeColor);

    public SolidColorBrush FillBrush => new(FillColor);

    public static ShapeAnnotationViewModel Create(int pageNumber, Rect displayBounds, double pageScale)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var shape = new ShapeAnnotationViewModel(
            pageNumber,
            displayBounds.Left / scale,
            displayBounds.Top / scale,
            displayBounds.Width / scale,
            displayBounds.Height / scale);
        shape.UpdateDisplayBounds(scale);
        return shape;
    }

    public void UpdateDisplayBounds(double pageScale)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        X = BaseX * scale;
        Y = BaseY * scale;
        Width = BaseWidth * scale;
        Height = BaseHeight * scale;
        SetProperty(ref _displayScale, scale, nameof(DisplayBorder));
    }

    public void TranslateInWorld(Vector delta)
    {
        BaseX += delta.X;
        BaseY += delta.Y;
        UpdateDisplayBounds(1);
    }

    public void MoveByDisplayDelta(Vector displayDelta, double pageScale, Size basePageSize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var maxBaseX = Math.Max(0, basePageSize.Width - BaseWidth);
        var maxBaseY = Math.Max(0, basePageSize.Height - BaseHeight);

        BaseX = Math.Clamp(BaseX + (displayDelta.X / scale), 0, maxBaseX);
        BaseY = Math.Clamp(BaseY + (displayDelta.Y / scale), 0, maxBaseY);
        UpdateDisplayBounds(scale);
    }

    public void ScaleFromDisplayBounds(Rect displayBounds, double pageScale, Size basePageSize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        const double minBaseSize = 5.0;

        var newBaseX = Math.Clamp(displayBounds.Left / scale, 0, Math.Max(0, basePageSize.Width - minBaseSize));
        var newBaseY = Math.Clamp(displayBounds.Top / scale, 0, Math.Max(0, basePageSize.Height - minBaseSize));
        var maxBaseWidth = Math.Max(minBaseSize, basePageSize.Width - newBaseX);
        var maxBaseHeight = Math.Max(minBaseSize, basePageSize.Height - newBaseY);

        BaseWidth = Math.Clamp(displayBounds.Width / scale, minBaseSize, maxBaseWidth);
        BaseHeight = Math.Clamp(displayBounds.Height / scale, minBaseSize, maxBaseHeight);
        BaseX = Math.Clamp(newBaseX, 0, Math.Max(0, basePageSize.Width - BaseWidth));
        BaseY = Math.Clamp(newBaseY, 0, Math.Max(0, basePageSize.Height - BaseHeight));
        UpdateDisplayBounds(scale);
    }

    public void ScaleAroundDisplayPoint(double scaleFactor, Point displayPivot, double pageScale, Size basePageSize)
    {
        var current = new Rect(X, Y, Width, Height);
        var left = displayPivot.X + ((current.Left - displayPivot.X) * scaleFactor);
        var top = displayPivot.Y + ((current.Top - displayPivot.Y) * scaleFactor);
        var right = displayPivot.X + ((current.Right - displayPivot.X) * scaleFactor);
        var bottom = displayPivot.Y + ((current.Bottom - displayPivot.Y) * scaleFactor);
        ScaleFromDisplayBounds(
            new Rect(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top)),
            pageScale,
            basePageSize);
    }
}
