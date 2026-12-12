using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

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
    private double _canvasWidth;
    private double _canvasHeight;
    private WhiteboardAppearance _appearance;
    private WhiteboardExpansionRestrictions _expansionRestrictions;
    private IReadOnlyList<WhiteboardResource> _resources;
    private EditorRibbonTab _selectedRibbonTab;
    private EditorToolKind _selectedTool;
    private double _backgroundOriginX;
    private double _backgroundOriginY;
    private bool _isActive;
    private bool _isRenaming;

    public DocumentLayerViewModel(HandwritingLayerState state)
    {
        Id = state.Id;
        _name = state.Name;
        _content = state.Content;
        _viewportZoom = state.ViewportZoom;
        _viewportOffsetX = state.ViewportOffsetX;
        _viewportOffsetY = state.ViewportOffsetY;
        _currentPageNumber = state.CurrentPageNumber;
        _canvasWidth = Math.Max(WhiteboardDocument.MinimumCanvasWidth, state.CanvasWidth);
        _canvasHeight = Math.Max(WhiteboardDocument.MinimumCanvasHeight, state.CanvasHeight);
        _appearance = state.Appearance ?? WhiteboardAppearance.Default;
        _expansionRestrictions = state.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None;
        _resources = state.Resources ?? Array.Empty<WhiteboardResource>();
        _selectedRibbonTab = state.SelectedRibbonTab;
        _selectedTool = state.SelectedTool;
        _backgroundOriginX = state.BackgroundOriginX;
        _backgroundOriginY = state.BackgroundOriginY;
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

    public double CanvasWidth
    {
        get => _canvasWidth;
        set => SetProperty(ref _canvasWidth, Math.Max(WhiteboardDocument.MinimumCanvasWidth, value));
    }

    public double CanvasHeight
    {
        get => _canvasHeight;
        set => SetProperty(ref _canvasHeight, Math.Max(WhiteboardDocument.MinimumCanvasHeight, value));
    }

    public WhiteboardAppearance Appearance
    {
        get => _appearance;
        set => SetProperty(ref _appearance, value ?? WhiteboardAppearance.Default);
    }

    public WhiteboardExpansionRestrictions ExpansionRestrictions
    {
        get => _expansionRestrictions;
        set => SetProperty(ref _expansionRestrictions, value ?? WhiteboardExpansionRestrictions.None);
    }

    public IReadOnlyList<WhiteboardResource> Resources
    {
        get => _resources;
        set => SetProperty(ref _resources, value ?? Array.Empty<WhiteboardResource>());
    }

    public EditorRibbonTab SelectedRibbonTab
    {
        get => _selectedRibbonTab;
        set => SetProperty(ref _selectedRibbonTab, value);
    }

    public EditorToolKind SelectedTool
    {
        get => _selectedTool;
        set => SetProperty(ref _selectedTool, value);
    }

    public double BackgroundOriginX
    {
        get => _backgroundOriginX;
        set => SetProperty(ref _backgroundOriginX, value);
    }

    public double BackgroundOriginY
    {
        get => _backgroundOriginY;
        set => SetProperty(ref _backgroundOriginY, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public bool IsRenaming
    {
        get => _isRenaming;
        set => SetProperty(ref _isRenaming, value);
    }

    public HandwritingLayerState ToState()
        => new(
            Id,
            Name,
            Content,
            ViewportZoom,
            ViewportOffsetX,
            ViewportOffsetY,
            CurrentPageNumber,
            CanvasWidth,
            CanvasHeight,
            Appearance,
            ExpansionRestrictions,
            Resources,
            SelectedRibbonTab,
            SelectedTool,
            BackgroundOriginX,
            BackgroundOriginY);

    public void RefreshPreviewImage()
        => PreviewImage = CreatePreviewImage(Content);

    public static ImageSource CreatePreviewImageForContent(HandwritingDocumentState content)
        => CreatePreviewImage(content);

    /// <summary>
    /// 直接从当前活动的笔迹集合生成缩略图，避免为了一个 168x82 的预览
    /// 把整层笔迹再次转成 HandwritingStroke、ISF 压缩再解码（大图层下
    /// 这一套会耗时数百毫秒，正是子图层收笔卡顿的主因）。
    /// </summary>
    public static ImageSource CreatePreviewImageForStrokes(System.Windows.Ink.StrokeCollection? strokes)
    {
        const int previewWidth = 168;
        const int previewHeight = 82;
        const double padding = 8;

        var bitmap = new RenderTargetBitmap(previewWidth, previewHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var drawingContext = visual.RenderOpen())
        {
            drawingContext.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, previewWidth, previewHeight));
            if (strokes is null || strokes.Count == 0)
            {
                DrawEmptyPreview(drawingContext, previewWidth, previewHeight, padding);
            }
            else
            {
                var bounds = System.Windows.Rect.Empty;
                foreach (var stroke in strokes)
                {
                    var strokeBounds = stroke.GetBounds();
                    if (strokeBounds.IsEmpty)
                    {
                        continue;
                    }

                    bounds = bounds.IsEmpty ? strokeBounds : System.Windows.Rect.Union(bounds, strokeBounds);
                }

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

    private static ImageSource CreatePreviewImage(HandwritingDocumentState content)
    {
        var page = content.Pages.FirstOrDefault();
        if (page is null || !HandwritingInkCodec.TryDecode(page.SerializedInk, out var strokes) || strokes.Count == 0)
        {
            return CreatePreviewImageForStrokes(null);
        }

        return CreatePreviewImageForStrokes(strokes);
    }

    private static void DrawEmptyPreview(DrawingContext drawingContext, int width, int height, double padding)
        => drawingContext.DrawRectangle(
            new SolidColorBrush(Color.FromRgb(230, 235, 242)),
            null,
            new System.Windows.Rect(padding, padding, width - (padding * 2), height - (padding * 2)));
}
