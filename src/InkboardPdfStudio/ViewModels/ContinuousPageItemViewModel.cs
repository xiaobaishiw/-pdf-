using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Ink;

namespace InkboardPdfStudio.ViewModels;

public sealed class ContinuousPageItemViewModel : ObservableObject
{
    private ImageSource? _pageImage;
    private double _layoutWidth;
    private double _layoutHeight;
    private bool _hasNativeText;
    private double _displayScale = 1.0;
    private bool _isInteractiveScaling;

    public ContinuousPageItemViewModel(int pageNumber, StrokeCollection? inkStrokes = null,
        ObservableCollection<ShapeAnnotationViewModel>? shapeAnnotations = null,
        ObservableCollection<CommentAnnotationViewModel>? commentAnnotations = null,
        ObservableCollection<ImageAnnotationViewModel>? imageAnnotations = null)
    {
        PageNumber = pageNumber;
        SelectionHighlights = new ObservableCollection<Rect>();
        InkStrokes = inkStrokes ?? new StrokeCollection();
        ShapeAnnotations = shapeAnnotations ?? new ObservableCollection<ShapeAnnotationViewModel>();
        CommentAnnotations = commentAnnotations ?? new ObservableCollection<CommentAnnotationViewModel>();
        ImageAnnotations = imageAnnotations ?? new ObservableCollection<ImageAnnotationViewModel>();
    }

    public int PageNumber { get; }

    public ImageSource? PageImage
    {
        get => _pageImage;
        set => SetProperty(ref _pageImage, value);
    }

    public double LayoutWidth
    {
        get => _layoutWidth;
        set
        {
            if (SetProperty(ref _layoutWidth, value))
            {
                RaisePropertyChanged(nameof(DisplayWidth));
            }
        }
    }

    public double LayoutHeight
    {
        get => _layoutHeight;
        set
        {
            if (SetProperty(ref _layoutHeight, value))
            {
                RaisePropertyChanged(nameof(DisplayHeight));
            }
        }
    }

    public double DisplayScale
    {
        get => _displayScale;
        set
        {
            if (SetProperty(ref _displayScale, value))
            {
                RaisePropertyChanged(nameof(DisplayWidth));
                RaisePropertyChanged(nameof(DisplayHeight));
            }
        }
    }

    public bool IsInteractiveScaling
    {
        get => _isInteractiveScaling;
        set => SetProperty(ref _isInteractiveScaling, value);
    }

    /// <summary>当前 PageImage 生成时所用的渲染分辨率；null 表示尚无位图。</summary>
    public double? RenderedScale { get; set; }

    public double DisplayWidth => LayoutWidth * DisplayScale;
    public double DisplayHeight => LayoutHeight * DisplayScale;

    public bool HasNativeText
    {
        get => _hasNativeText;
        set => SetProperty(ref _hasNativeText, value);
    }

    public ObservableCollection<Rect> SelectionHighlights { get; }
    public StrokeCollection InkStrokes { get; }
    public ObservableCollection<ShapeAnnotationViewModel> ShapeAnnotations { get; }
    public ObservableCollection<CommentAnnotationViewModel> CommentAnnotations { get; }
    public ObservableCollection<ImageAnnotationViewModel> ImageAnnotations { get; }
}
