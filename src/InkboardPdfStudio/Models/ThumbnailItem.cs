using InkboardPdfStudio.Infrastructure;
using System.Windows.Media;

namespace InkboardPdfStudio.Models;

public sealed class ThumbnailItem : ObservableObject
{
    private bool _isActive;
    private ImageSource? _previewImage;

    public ThumbnailItem(int pageNumber, bool isActive)
    {
        PageNumber = pageNumber;
        _isActive = isActive;
    }

    public int PageNumber { get; }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public ImageSource? PreviewImage
    {
        get => _previewImage;
        set => SetProperty(ref _previewImage, value);
    }
}
