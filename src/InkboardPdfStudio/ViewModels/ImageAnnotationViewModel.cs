using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class ImageAnnotationViewModel : ObservableObject
{
    private double _baseX;
    private double _baseY;
    private double _baseWidth;
    private double _baseHeight;
    private double _displayX;
    private double _displayY;
    private double _displayWidth;
    private double _displayHeight;
    private ImageSource? _image;
    private bool _isSelected;
    private double _rotation;
    private Color _borderColor = Color.FromRgb(74, 144, 217);
    private double _borderThickness = 2;

    public ImageAnnotationViewModel(int pageNumber, double baseX, double baseY, double baseWidth, double baseHeight, string imageId)
    {
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        BaseWidth = baseWidth;
        BaseHeight = baseHeight;
        ImageId = imageId;
    }

    public int PageNumber { get; }

    // Base* 被白板模板直接绑定为画布定位/尺寸；必须带变更通知，
    // 否则拖动/缩放时只有选框更新、图片本体不动。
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

    public string ImageId { get; }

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

    public ImageSource? Image
    {
        get => _image;
        set => SetProperty(ref _image, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public double Rotation
    {
        get => _rotation;
        set => SetProperty(ref _rotation, value);
    }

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

    public double BorderThickness
    {
        get => _borderThickness;
        set => SetProperty(ref _borderThickness, Math.Clamp(value, 0, 20));
    }

    public SolidColorBrush BorderBrush => new(BorderColor);

    public static ImageAnnotationViewModel Create(int pageNumber, Rect displayBounds, double pageScale, string imageId)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var annotation = new ImageAnnotationViewModel(
            pageNumber,
            displayBounds.Left / scale,
            displayBounds.Top / scale,
            displayBounds.Width / scale,
            displayBounds.Height / scale,
            imageId);
        annotation.UpdateDisplayBounds(scale);
        return annotation;
    }

    public void UpdateDisplayBounds(double pageScale)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        X = BaseX * scale;
        Y = BaseY * scale;
        Width = BaseWidth * scale;
        Height = BaseHeight * scale;
    }

    public void TranslateInWorld(Vector delta)
    {
        BaseX += delta.X;
        BaseY += delta.Y;
        UpdateDisplayBounds(1);
    }

    public void SetImageForDisplaySize(BitmapSource source, double displayWidth, double displayHeight)
    {
        Width = displayWidth;
        Height = displayHeight;
        Image = source;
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

    public void ResizeByDisplayDelta(
        double deltaLeft, double deltaTop, double deltaRight, double deltaBottom,
        double pageScale, Size basePageSize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;

        var newBaseX = BaseX + (deltaLeft / scale);
        var newBaseY = BaseY + (deltaTop / scale);
        var newBaseWidth = BaseWidth + ((deltaRight - deltaLeft) / scale);
        var newBaseHeight = BaseHeight + ((deltaBottom - deltaTop) / scale);

        const double minBaseSize = 5.0;
        if (newBaseWidth < minBaseSize)
        {
            if (deltaLeft != 0) newBaseX = BaseX + BaseWidth - minBaseSize;
            newBaseWidth = minBaseSize;
        }
        if (newBaseHeight < minBaseSize)
        {
            if (deltaTop != 0) newBaseY = BaseY + BaseHeight - minBaseSize;
            newBaseHeight = minBaseSize;
        }

        BaseX = Math.Clamp(newBaseX, 0, basePageSize.Width - minBaseSize);
        BaseY = Math.Clamp(newBaseY, 0, basePageSize.Height - minBaseSize);
        BaseWidth = Math.Clamp(newBaseWidth, minBaseSize, basePageSize.Width - BaseX);
        BaseHeight = Math.Clamp(newBaseHeight, minBaseSize, basePageSize.Height - BaseY);

        UpdateDisplayBounds(scale);
    }

    public void RotateBy(double degrees)
    {
        Rotation = (Rotation + degrees) % 360;
        if (Rotation < 0) Rotation += 360;
    }

    public void UpdateFromBaseValues(double baseX, double baseY, double baseWidth, double baseHeight, double rotation, double pageScale)
    {
        BaseX = baseX;
        BaseY = baseY;
        BaseWidth = baseWidth;
        BaseHeight = baseHeight;
        Rotation = rotation;
        UpdateDisplayBounds(pageScale);
    }

    public void ScaleBy(double scaleFactor, double pageScale, Size basePageSize)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var centerX = BaseX + BaseWidth / 2;
        var centerY = BaseY + BaseHeight / 2;

        var newWidth = Math.Max(10, BaseWidth * scaleFactor);
        var newHeight = Math.Max(10, BaseHeight * scaleFactor);

        // Keep centered
        BaseX = Math.Max(0, Math.Min(centerX - newWidth / 2, basePageSize.Width - newWidth));
        BaseY = Math.Max(0, Math.Min(centerY - newHeight / 2, basePageSize.Height - newHeight));
        BaseWidth = Math.Min(newWidth, basePageSize.Width - BaseX);
        BaseHeight = Math.Min(newHeight, basePageSize.Height - BaseY);

        UpdateDisplayBounds(scale);
    }

    public void ScaleAroundDisplayPoint(double scaleFactor, Point displayPivot, double pageScale, Size basePageSize)
        => ScaleAroundDisplayPoint(scaleFactor, scaleFactor, displayPivot, pageScale, basePageSize);

    public void ScaleAroundDisplayPoint(
        double scaleX,
        double scaleY,
        Point displayPivot,
        double pageScale,
        Size basePageSize)
    {
        var current = new Rect(X, Y, Width, Height);
        var left = displayPivot.X + ((current.Left - displayPivot.X) * scaleX);
        var top = displayPivot.Y + ((current.Top - displayPivot.Y) * scaleY);
        var right = displayPivot.X + ((current.Right - displayPivot.X) * scaleX);
        var bottom = displayPivot.Y + ((current.Bottom - displayPivot.Y) * scaleY);
        ResizeByDisplayDelta(
            left - current.Left,
            top - current.Top,
            right - current.Right,
            bottom - current.Bottom,
            pageScale,
            basePageSize);
    }
}
