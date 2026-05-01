using System.Windows;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class ShapeAnnotationViewModel : ObservableObject
{
    private double _displayX;
    private double _displayY;
    private double _displayWidth;
    private double _displayHeight;
    private bool _isSelected;

    public ShapeAnnotationViewModel(int pageNumber, double baseX, double baseY, double baseWidth, double baseHeight)
    {
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        BaseWidth = baseWidth;
        BaseHeight = baseHeight;
    }

    public int PageNumber { get; }

    public double BaseX { get; private set; }

    public double BaseY { get; private set; }

    public double BaseWidth { get; }

    public double BaseHeight { get; }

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
}
