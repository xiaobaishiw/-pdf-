using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace : UserControl
{
    private EditorViewModel? _viewModel;
    private bool _isSelectingText;
    private bool _isDrawingShape;
    private bool _isDrawingLasso;
    private Point _selectionStart;
    private Point _shapeStart;
    private readonly List<Point> _lassoPoints = new();

    public PdfWorkspace()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateViewportFitScale();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateViewportFitScale();
        await EnsureInitialDocumentLoadAsync().ConfigureAwait(false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
        ClearSelectionVisual();
        _viewModel = null;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachViewModel();
        _viewModel = e.NewValue as EditorViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        ClearSelectionVisual();
        UpdateViewportFitScale();
        _ = EnsureInitialDocumentLoadAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnViewModelPropertyChanged(sender, e)));
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(EditorViewModel.CurrentPageImage):
            case nameof(EditorViewModel.CurrentPageLayoutWidth):
            case nameof(EditorViewModel.CurrentPageLayoutHeight):
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateViewportFitScale();
                break;
            case nameof(EditorViewModel.PageScale):
            case nameof(EditorViewModel.CurrentPageDisplayWidth):
            case nameof(EditorViewModel.CurrentPageDisplayHeight):
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                break;
            case nameof(EditorViewModel.CurrentPageNumber):
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                break;
            case nameof(EditorViewModel.SelectedTool):
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                break;
            case nameof(EditorViewModel.IsRecognitionModeEnabled):
                if (_viewModel is not null && !_viewModel.IsRecognitionModeEnabled)
                {
                    ClearSelectionVisual();
                }
                break;
        }
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }
    }

    private async Task EnsureInitialDocumentLoadAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.EnsureInitialDocumentLoadedAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Initial PDF load failed", exception);
        }
    }

    private void UpdateViewportFitScale()
    {
        if (_viewModel is null || !IsLoaded)
        {
            return;
        }

        var layoutWidth = _viewModel.CurrentPageLayoutWidth;
        var layoutHeight = _viewModel.CurrentPageLayoutHeight;
        if (layoutWidth <= 0 || layoutHeight <= 0)
        {
            return;
        }

        var viewportWidth = PageScrollViewer.ViewportWidth > 0 ? PageScrollViewer.ViewportWidth : PageScrollViewer.ActualWidth;
        var viewportHeight = PageScrollViewer.ViewportHeight > 0 ? PageScrollViewer.ViewportHeight : PageScrollViewer.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        const double fitPadding = 16;
        var widthScale = Math.Max(0.25, (viewportWidth - fitPadding) / layoutWidth);
        var heightScale = Math.Max(0.25, (viewportHeight - fitPadding) / layoutHeight);
        var fitScale = Math.Min(widthScale, heightScale);

        if (double.IsNaN(fitScale) || double.IsInfinity(fitScale) || fitScale <= 0)
        {
            return;
        }

        if (Math.Abs(_viewModel.PageFitScale - fitScale) > 0.01)
        {
            _viewModel.SetViewportFitScale(fitScale);
        }
    }

    private void ClearSelectionVisual()
    {
        _isSelectingText = false;
        _selectionStart = default;
        PageStage.ReleaseMouseCapture();
        SelectionHighlight.Visibility = Visibility.Collapsed;
        SelectionHighlight.Width = 0;
        SelectionHighlight.Height = 0;
        Canvas.SetLeft(SelectionHighlight, 0);
        Canvas.SetTop(SelectionHighlight, 0);
    }

    private void ClearShapeDraftVisual()
    {
        _isDrawingShape = false;
        _shapeStart = default;
        PageStage.ReleaseMouseCapture();
        ShapeDraft.Visibility = Visibility.Collapsed;
        ShapeDraft.Width = 0;
        ShapeDraft.Height = 0;
        Canvas.SetLeft(ShapeDraft, 0);
        Canvas.SetTop(ShapeDraft, 0);
    }

    private void ClearLassoDraftVisual()
    {
        _isDrawingLasso = false;
        _lassoPoints.Clear();
        PageStage.ReleaseMouseCapture();
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    private void PageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null || (Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
        {
            return;
        }

        if (e.Delta > 0)
        {
            _viewModel.ZoomIn();
        }
        else if (e.Delta < 0)
        {
            _viewModel.ZoomOut();
        }

        e.Handled = true;
    }

    private void SelectedTextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not TextBox textBox || textBox.LineCount <= 0)
        {
            return;
        }

        var firstVisibleLine = textBox.GetFirstVisibleLineIndex();
        var lastVisibleLine = textBox.GetLastVisibleLineIndex();
        if (firstVisibleLine < 0 || lastVisibleLine < 0)
        {
            return;
        }

        var targetLine = firstVisibleLine;
        if (e.Delta < 0)
        {
            targetLine = Math.Min(textBox.LineCount - 1, firstVisibleLine + 3);
        }
        else if (e.Delta > 0)
        {
            targetLine = Math.Max(0, firstVisibleLine - 3);
        }

        textBox.ScrollToLine(targetLine);
        e.Handled = true;
    }

    private void PageStage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.SelectedTool == EditorToolKind.Comment)
        {
            if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
            {
                return;
            }

            _viewModel.AddCommentAnnotation(ClampPoint(e.GetPosition(PageStage)));
            e.Handled = true;
            return;
        }

        if (_viewModel.SelectedTool == EditorToolKind.Shape)
        {
            if (PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
            {
                return;
            }

            _isDrawingShape = true;
            _shapeStart = ClampPoint(e.GetPosition(PageStage));
            UpdateShapeDraftVisual(_shapeStart, _shapeStart);
            PageStage.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (_viewModel.SelectedTool == EditorToolKind.Lasso)
        {
            if (PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
            {
                return;
            }

            _isDrawingLasso = true;
            _lassoPoints.Clear();
            var lassoStart = ClampPoint(e.GetPosition(PageStage));
            _lassoPoints.Add(lassoStart);
            UpdateLassoDraftVisual();
            PageStage.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (_viewModel.SelectedTool != EditorToolKind.Select || !_viewModel.IsRecognitionModeEnabled)
        {
            return;
        }

        if (PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
        {
            return;
        }

        _isSelectingText = true;
        _selectionStart = ClampPoint(e.GetPosition(PageStage));
        UpdateSelectionVisual(_selectionStart, _selectionStart);
        PageStage.CaptureMouse();
        e.Handled = true;
    }

    private static bool IsCommentAnnotationHit(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is FrameworkElement element && Equals(element.Tag, "CommentAnnotationRoot"))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void PageStage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDrawingShape && PageStage.IsMouseCaptured)
        {
            var shapeCurrentPoint = ClampPoint(e.GetPosition(PageStage));
            UpdateShapeDraftVisual(_shapeStart, shapeCurrentPoint);
            e.Handled = true;
            return;
        }

        if (_isDrawingLasso && PageStage.IsMouseCaptured)
        {
            var lassoPoint = ClampPoint(e.GetPosition(PageStage));
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoPoint) >= 9)
            {
                _lassoPoints.Add(lassoPoint);
                UpdateLassoDraftVisual();
            }

            e.Handled = true;
            return;
        }

        if (!_isSelectingText || !PageStage.IsMouseCaptured)
        {
            return;
        }

        var currentPoint = ClampPoint(e.GetPosition(PageStage));
        UpdateSelectionVisual(_selectionStart, currentPoint);
        e.Handled = true;
    }

    private async void PageStage_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDrawingShape)
        {
            _isDrawingShape = false;
            PageStage.ReleaseMouseCapture();

            var shapeEndPoint = ClampPoint(e.GetPosition(PageStage));
            var shapeBounds = CreateSelectionRect(_shapeStart, shapeEndPoint);

            if (shapeBounds.Width < 2 || shapeBounds.Height < 2)
            {
                ClearShapeDraftVisual();
                return;
            }

            UpdateShapeDraftVisual(_shapeStart, shapeEndPoint);
            e.Handled = true;

            _viewModel?.AddShapeAnnotation(shapeBounds);
            ClearShapeDraftVisual();
            return;
        }

        if (_isDrawingLasso)
        {
            _isDrawingLasso = false;
            PageStage.ReleaseMouseCapture();

            var lassoEndPoint = ClampPoint(e.GetPosition(PageStage));
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoEndPoint) >= 4)
            {
                _lassoPoints.Add(lassoEndPoint);
            }

            if (_lassoPoints.Count > 0 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
            {
                _lassoPoints.Add(_lassoPoints[0]);
            }

            UpdateLassoDraftVisual();
            e.Handled = true;

            _viewModel?.ApplyLassoSelection(_lassoPoints);
            return;
        }

        if (!_isSelectingText)
        {
            return;
        }

        _isSelectingText = false;
        PageStage.ReleaseMouseCapture();

        var endPoint = ClampPoint(e.GetPosition(PageStage));
        var selection = CreateSelectionRect(_selectionStart, endPoint);

        if (selection.Width < 2 || selection.Height < 2)
        {
            ClearSelectionVisual();
            return;
        }

        UpdateSelectionVisual(_selectionStart, endPoint);
        e.Handled = true;

        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.SelectTextAsync(selection, new Size(PageStage.ActualWidth, PageStage.ActualHeight)).ConfigureAwait(false);
            ClearSelectionVisual();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Text selection failed", exception);
        }
    }

    private Point ClampPoint(Point point)
    {
        var maxX = Math.Max(0, PageStage.ActualWidth);
        var maxY = Math.Max(0, PageStage.ActualHeight);

        return new Point(
            Math.Clamp(point.X, 0, maxX),
            Math.Clamp(point.Y, 0, maxY));
    }

    private void UpdateSelectionVisual(Point startPoint, Point currentPoint)
    {
        var selection = CreateSelectionRect(startPoint, currentPoint);
        if (selection.Width < 1 || selection.Height < 1)
        {
            SelectionHighlight.Visibility = Visibility.Collapsed;
            return;
        }

        SelectionHighlight.Visibility = Visibility.Visible;
        SelectionHighlight.Width = selection.Width;
        SelectionHighlight.Height = selection.Height;
        Canvas.SetLeft(SelectionHighlight, selection.Left);
        Canvas.SetTop(SelectionHighlight, selection.Top);
    }

    private void UpdateShapeDraftVisual(Point startPoint, Point currentPoint)
    {
        var shape = CreateSelectionRect(startPoint, currentPoint);
        if (shape.Width < 1 || shape.Height < 1)
        {
            ShapeDraft.Visibility = Visibility.Collapsed;
            return;
        }

        ShapeDraft.Visibility = Visibility.Visible;
        ShapeDraft.Width = shape.Width;
        ShapeDraft.Height = shape.Height;
        Canvas.SetLeft(ShapeDraft, shape.Left);
        Canvas.SetTop(ShapeDraft, shape.Top);
    }

    private void UpdateLassoDraftVisual()
    {
        if (_lassoPoints.Count < 2)
        {
            LassoDraft.Visibility = Visibility.Collapsed;
            return;
        }

        LassoDraft.Visibility = Visibility.Visible;
        LassoDraft.Points = new PointCollection(_lassoPoints);
    }

    private static double DistanceSquared(Point left, Point right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        return (deltaX * deltaX) + (deltaY * deltaY);
    }

    private static Rect CreateSelectionRect(Point startPoint, Point endPoint)
    {
        var left = Math.Min(startPoint.X, endPoint.X);
        var top = Math.Min(startPoint.Y, endPoint.Y);
        var right = Math.Max(startPoint.X, endPoint.X);
        var bottom = Math.Max(startPoint.Y, endPoint.Y);

        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}
