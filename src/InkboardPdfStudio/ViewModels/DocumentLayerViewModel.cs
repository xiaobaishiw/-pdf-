using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class DocumentLayerViewModel : ObservableObject
{
    private string _name;
    private ImageSource? _previewImage;
    private HandwritingDocumentState _content;
    private double _viewportZoom;
    private double _viewportOffsetX;
    private double _viewportOffsetY;
    private int _currentPageNumber;
    private bool _isActive;

    public DocumentLayerViewModel(HandwritingLayerState state)
    {
        Id = state.Id;
        _name = state.Name;
        _content = state.Content;
        _viewportZoom = state.ViewportZoom;
        _viewportOffsetX = state.ViewportOffsetX;
        _viewportOffsetY = state.ViewportOffsetY;
        _currentPageNumber = state.CurrentPageNumber;
        PreviewImage = CreatePreviewImage(_content);
    }

    public string Id { get; }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public ImageSource? PreviewImage
    {
        get => _previewImage;
        set => SetProperty(ref _previewImage, value);
    }

    public HandwritingDocumentState Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }

    public double ViewportZoom
    {
        get => _viewportZoom;
        set => SetProperty(ref _viewportZoom, value);
    }

    public double ViewportOffsetX
    {
        get => _viewportOffsetX;
        set => SetProperty(ref _viewportOffsetX, value);
    }

    public double ViewportOffsetY
    {
        get => _viewportOffsetY;
        set => SetProperty(ref _viewportOffsetY, value);
    }

    public int CurrentPageNumber
    {
        get => _currentPageNumber;
        set => SetProperty(ref _currentPageNumber, Math.Max(1, value));
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public HandwritingLayerState ToState()
        => new(Id, Name, Content, ViewportZoom, ViewportOffsetX, ViewportOffsetY, CurrentPageNumber);

    public void RefreshPreviewImage()
        => PreviewImage = CreatePreviewImage(Content);

    public static ImageSource CreatePreviewImageForContent(HandwritingDocumentState content)
        => CreatePreviewImage(content);

    private static ImageSource CreatePreviewImage(HandwritingDocumentState content)
    {
        const int previewWidth = 216;
        const int previewHeight = 100;
        const double padding = 8;

        var bitmap = new RenderTargetBitmap(previewWidth, previewHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var drawingContext = visual.RenderOpen())
        {
            drawingContext.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, previewWidth, previewHeight));
            var page = content.Pages.FirstOrDefault();
            if (page is null || !HandwritingInkCodec.TryDecode(page.SerializedInk, out var strokes) || strokes.Count == 0)
            {
                DrawEmptyPreview(drawingContext, previewWidth, previewHeight, padding);
            }
            else
            {
                var bounds = strokes
                    .Select(stroke => stroke.GetBounds())
                    .Where(bounds => !bounds.IsEmpty)
                    .Aggregate(System.Windows.Rect.Empty, (current, bounds) =>
                        current.IsEmpty ? bounds : System.Windows.Rect.Union(current, bounds));

                if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                {
                    DrawEmptyPreview(drawingContext, previewWidth, previewHeight, padding);
                }
                else
                {
                    var scale = Math.Clamp(Math.Min(
                        (previewWidth - (padding * 2)) / bounds.Width,
                        (previewHeight - (padding * 2)) / bounds.Height), 0.05, 2.0);
                    var offsetX = (previewWidth - (bounds.Width * scale)) / 2;
                    var offsetY = (previewHeight - (bounds.Height * scale)) / 2;
                    drawingContext.PushTransform(new TranslateTransform(offsetX, offsetY));
                    drawingContext.PushTransform(new ScaleTransform(scale, scale));
                    drawingContext.PushTransform(new TranslateTransform(-bounds.Left, -bounds.Top));
                    foreach (var stroke in strokes)
                    {
                        stroke.Draw(drawingContext);
                    }
                    drawingContext.Pop();
                    drawingContext.Pop();
                    drawingContext.Pop();
                }
            }
        }

        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawEmptyPreview(DrawingContext drawingContext, int width, int height, double padding)
        => drawingContext.DrawRectangle(
            new SolidColorBrush(Color.FromRgb(230, 235, 242)),
            null,
            new System.Windows.Rect(padding, padding, width - (padding * 2), height - (padding * 2)));
}
