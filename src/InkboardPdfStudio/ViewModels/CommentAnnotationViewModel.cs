using System.Windows;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class CommentAnnotationViewModel : ObservableObject
{
    private double _displayX;
    private double _displayY;
    private string _text;
    private bool _isSelected;

    public CommentAnnotationViewModel(int pageNumber, double baseX, double baseY, string text)
    {
        PageNumber = pageNumber;
        BaseX = baseX;
        BaseY = baseY;
        _text = text;
    }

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

    public static CommentAnnotationViewModel Create(int pageNumber, Point displayPosition, double pageScale, string text = "")
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        var comment = new CommentAnnotationViewModel(pageNumber, displayPosition.X / scale, displayPosition.Y / scale, text);
        comment.UpdateDisplayPosition(scale);
        return comment;
    }

    public void UpdateDisplayPosition(double pageScale)
    {
        var scale = pageScale > 0 ? pageScale : 1.0;
        X = BaseX * scale;
        Y = BaseY * scale;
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
}
