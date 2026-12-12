using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class LayerEditorOverlay : UserControl
{
    private bool _isLoadingLayer;

    public static readonly DependencyProperty EditorProperty =
        DependencyProperty.Register(nameof(Editor), typeof(EditorViewModel), typeof(LayerEditorOverlay), new PropertyMetadata(null));

    public static readonly DependencyProperty LayerProperty =
        DependencyProperty.Register(nameof(Layer), typeof(DocumentLayerViewModel), typeof(LayerEditorOverlay), new PropertyMetadata(null, OnLayerChanged));

    public LayerEditorOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadLayer();
    }

    public EditorViewModel? Editor
    {
        get => (EditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public DocumentLayerViewModel? Layer
    {
        get => (DocumentLayerViewModel?)GetValue(LayerProperty);
        set => SetValue(LayerProperty, value);
    }

    private static void OnLayerChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is LayerEditorOverlay overlay && overlay.IsLoaded)
        {
            overlay.LoadLayer();
        }
    }

    private void LoadLayer()
    {
        _isLoadingLayer = true;
        LayerInkCanvas.Strokes = new StrokeCollection();
        var page = Layer?.Content.Pages.FirstOrDefault();
        if (page is not null && HandwritingInkCodec.TryDecode(page.SerializedInk, out var strokes))
        {
            LayerInkCanvas.Strokes = strokes;
        }

        LayerInkCanvas.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = Color.FromRgb(17, 24, 39),
            Width = 2.5,
            Height = 2.5,
            FitToCurve = true,
            StylusTip = StylusTip.Ellipse,
        };
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Layer is not null)
            {
                LayerScrollViewer.ScrollToHorizontalOffset(Math.Max(0, Layer.ViewportOffsetX));
                LayerScrollViewer.ScrollToVerticalOffset(Math.Max(0, Layer.ViewportOffsetY));
            }

            _isLoadingLayer = false;
        }));
    }

    private void LayerScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_isLoadingLayer || Layer is null)
        {
            return;
        }

        Layer.ViewportOffsetX = e.HorizontalOffset;
        Layer.ViewportOffsetY = e.VerticalOffset;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || Layer is null)
        {
            return;
        }

        var strokes = HandwritingStrokeCollectionConverter.Convert(LayerInkCanvas.Strokes, 1);
        var page = new HandwritingPageState(
            1,
            strokes,
            Layer.CanvasWidth,
            Layer.CanvasHeight,
            HandwritingInkCodec.Encode(LayerInkCanvas.Strokes),
            LayerInkCanvas.Strokes.Count,
            LayerInkCanvas.Strokes.Sum(stroke => stroke.StylusPoints.Count));
        var content = Layer.Content with
        {
            Pages = new[] { page },
        };
        Layer.ViewportOffsetX = LayerScrollViewer.HorizontalOffset;
        Layer.ViewportOffsetY = LayerScrollViewer.VerticalOffset;
        Layer.PreviewImage = DocumentLayerViewModel.CreatePreviewImageForContent(content);
        Editor.CompleteLayerEditing(Layer.Id, content, Layer.PreviewImage);
    }
}
