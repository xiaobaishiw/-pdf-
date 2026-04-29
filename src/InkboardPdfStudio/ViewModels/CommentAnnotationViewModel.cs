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

    public double BaseX { get; }

    public double BaseY { get; }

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
}
