using InkboardPdfStudio.Infrastructure;
using System.Windows.Media;

namespace InkboardPdfStudio.Models;

public sealed class ThumbnailItem : ObservableObject
{
    private bool _isActive;
    private ImageSource? _previewImage;
    private ImageSource? _sidebarPlaceholder;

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

    // Cached sidebar rows may be out of order after a move or deletion.
    // Only an image from this document generation can stand in for a page.
    public ImageSource? RenderedPreview => _previewImage;

    internal void ShowSidebarPlaceholder(ImageSource? image)
    {
        if (_previewImage is not null || image is null) return;
        _sidebarPlaceholder = image;
        RaisePropertyChanged(nameof(PreviewImage));
    }

    public ImageSource? PreviewImage
    {
        get => _previewImage ?? _sidebarPlaceholder;
        set
        {
            var hadPlaceholder = _sidebarPlaceholder is not null;
            _sidebarPlaceholder = null;
            if (SetProperty(ref _previewImage, value))
            {
                RaisePropertyChanged(nameof(RenderedPreview));
            }
            else if (hadPlaceholder)
            {
                RaisePropertyChanged(nameof(PreviewImage));
            }
        }
    }
}
