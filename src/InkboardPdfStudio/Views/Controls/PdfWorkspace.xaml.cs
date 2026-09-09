using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace : UserControl
{
    private enum LassoResizeHandleKind
    {
        None,
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomLeft,
        Bottom,
        BottomRight,
        Left,
    }

    private EditorViewModel? _viewModel;
    private readonly Func<bool> _pendingInkCommitProvider;
    private bool _isSelectingText;
    private bool _isPlacingComment;
    private bool _commentPlacementMoved;
    private Point _commentPlacementStart;
    private bool _isStylusPlacingComment;
    private bool _stylusCommentPlacementMoved;
    private Point _stylusCommentPlacementStart;
    private StylusDevice? _activeCommentStylusDevice;
    private bool _isDrawingShape;
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private bool _isMovingImage;
    private bool _isResizingImage;
    private bool _isRotatingImage;
    private bool _isMouseErasing;
    private bool _isStylusErasing;
    private ContinuousPageSurface? _activeContinuousStylusEraserSurface;
    private ContinuousPageSurface? _activeContinuousEraserSurface;
    private string _activeImageResizeHandle = string.Empty;
    private Point _imageInteractionStart;
    private Point _selectionStart;
    private Point _shapeStart;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private Point _lassoScaleLastPoint;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();
    private TouchDevice? _activePageTouchDevice;
    private CancellationTokenSource? _textCursorProbeCancellationSource;
    private Point _lastTextCursorProbePoint = new(double.NaN, double.NaN);
    private bool _isSyncingContinuousCurrentPage;
    private bool _isScrollingContinuousIntoView;
    private bool _isContinuousScrollSyncChangingPage;

    public PdfWorkspace()
    {
        _pendingInkCommitProvider = CommitPendingInkStroke;
        InitializeComponent();
        HandwritingSurface.InkChanged += HandwritingSurface_InkChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateViewportFitScale();
    }

    private void HandwritingSurface_InkChanged(object? sender, EventArgs e)
        => _viewModel?.MarkCurrentPageInkEdited();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateViewportFitScale();
        UpdateTouchPanningMode();
        UpdateOverlayHitTesting();
        await EnsureInitialDocumentLoadAsync().ConfigureAwait(false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
        ClearSelectionVisual();
        ClearShapeDraftVisual();
        ClearLassoDraftVisual();
        ClearLassoSelectionHandlesVisual();
        ResetSelectableTextCursor();
        _viewModel = null;
        UpdateTouchPanningMode();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachViewModel();
        _viewModel = e.NewValue as EditorViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdatePendingInkCommitProvider();
        }

        ClearSelectionVisual();
        ClearShapeDraftVisual();
        ClearLassoDraftVisual();
        ClearLassoSelectionHandlesVisual();
        ResetSelectableTextCursor();
        UpdateViewportFitScale();
        UpdateTouchPanningMode();
        UpdateOverlayHitTesting();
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
                UpdateLassoSelectionHandlesVisual();
                UpdateViewportFitScale();
                break;
            case nameof(EditorViewModel.PageScale):
            case nameof(EditorViewModel.CurrentPageDisplayWidth):
            case nameof(EditorViewModel.CurrentPageDisplayHeight):
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateLassoSelectionHandlesVisual();
                break;
            case nameof(EditorViewModel.CurrentPageNumber):
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                ClearLassoSelectionHandlesVisual();
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                if (_viewModel?.PageDisplayMode == PageDisplayMode.Continuous && !_isContinuousScrollSyncChangingPage)
                {
                    ScrollContinuousPageIntoView(_viewModel.CurrentPageNumber);
                }
                break;
            case nameof(EditorViewModel.SelectedTool):
            case nameof(EditorViewModel.IsTemporarySelectionActive):
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                UpdateOverlayHitTesting();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.InputTool == EditorToolKind.Select && _viewModel.CurrentPageHasNativeText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
                }
                break;
            case nameof(EditorViewModel.CurrentPageHasNativeText):
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.InputTool == EditorToolKind.Select && _viewModel.CurrentPageHasNativeText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
                }
                break;
            case nameof(EditorViewModel.IsWhiteboardDocument):
                UpdatePendingInkCommitProvider();
                break;
        }
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (ReferenceEquals(_viewModel.PendingInkCommitProvider, _pendingInkCommitProvider))
            {
                _viewModel.PendingInkCommitProvider = null;
            }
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

    public void Undo()
    {
        var activeHandwritingLayer = GetActiveHandwritingLayer();
        if (activeHandwritingLayer is not null && activeHandwritingLayer.CanUndo)
        {
            activeHandwritingLayer.Undo();
            UpdateLassoSelectionHandlesVisual();
            _viewModel?.MarkCurrentPageInkEdited();
        }
    }

    public void Redo()
    {
        var activeHandwritingLayer = GetActiveHandwritingLayer();
        if (activeHandwritingLayer is not null && activeHandwritingLayer.CanRedo)
        {
            activeHandwritingLayer.Redo();
            UpdateLassoSelectionHandlesVisual();
            _viewModel?.MarkCurrentPageInkEdited();
        }
    }

    public bool CanUndo => GetActiveHandwritingLayer()?.CanUndo == true;
    public bool CanRedo => GetActiveHandwritingLayer()?.CanRedo == true;
    public bool CanDeleteSelection => GetActiveHandwritingLayer()?.HasSelection == true || (_viewModel?.HasSelectedAnnotations ?? false);
    public bool HasLassoSelection => GetActiveHandwritingLayer()?.HasSelection == true || (_viewModel?.HasSelectedAnnotations ?? false);

    public void FocusWorkspaceForKeyboard()
    {
        Focusable = true;
        Focus();
        Keyboard.Focus(this);
    }

    public void BeginMouseEraser(Point point)
    {
        var layer = GetActiveHandwritingLayer();
        var viewModel = _viewModel;
        if (layer is null || viewModel is null || viewModel.IsWhiteboardDocument)
        {
            return;
        }

        if (viewModel.PageDisplayMode == PageDisplayMode.Continuous)
        {
            var surface = FindContinuousPageSurface(viewModel.CurrentPageNumber);
            _activeContinuousEraserSurface = surface;
            surface?.BeginMouseEraser(TranslatePoint(point, surface));
            return;
        }

        _isMouseErasing = true;
        layer.BeginEraserGesture();
        PageStage.CaptureMouse();
        var pagePoint = TranslatePoint(point, PageStage);
        layer.EraseStrokesAtPoint(pagePoint);
    }

    public void ContinueMouseEraser(Point point)
    {
        if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.ContinueMouseEraser(TranslatePoint(point, _activeContinuousEraserSurface));
            return;
        }

        if (_isMouseErasing && PageStage.IsMouseCaptured)
        {
            GetActiveHandwritingLayer()?.EraseStrokesAtPoint(TranslatePoint(point, PageStage));
        }
    }

    public void EndMouseEraser()
    {
        if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.EndMouseEraser();
            _activeContinuousEraserSurface = null;
            return;
        }

        if (!_isMouseErasing)
        {
            return;
        }

        _isMouseErasing = false;
        GetActiveHandwritingLayer()?.EndEraserGesture();
        if (PageStage.IsMouseCaptured)
        {
            PageStage.ReleaseMouseCapture();
        }
    }

    public void BeginStylusEraser(Point point)
    {
        var layer = GetActiveHandwritingLayer();
        var viewModel = _viewModel;
        if (layer is null || viewModel is null || viewModel.IsWhiteboardDocument)
        {
            return;
        }

        if (viewModel.PageDisplayMode == PageDisplayMode.Continuous)
        {
            var surface = FindContinuousPageSurface(viewModel.CurrentPageNumber);
            _activeContinuousStylusEraserSurface = surface;
            surface?.BeginStylusEraser(TranslatePoint(point, surface));
            return;
        }

        _isStylusErasing = true;
        layer.BeginStylusEraserGesture(
            TranslatePoint(point, PageStage),
            viewModel.GetTemporaryEraserHitDiameter());
    }

    public void ContinueStylusEraser(Point point)
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.ContinueStylusEraser(
                TranslatePoint(point, _activeContinuousStylusEraserSurface));
            return;
        }

        if (_isStylusErasing)
        {
            GetActiveHandwritingLayer()?.EraseStrokesAtPoint(TranslatePoint(point, PageStage));
        }
    }

    public void EndStylusEraser()
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.EndStylusEraser();
            _activeContinuousStylusEraserSurface = null;
            return;
        }

        if (!_isStylusErasing)
        {
            return;
        }

        _isStylusErasing = false;
        GetActiveHandwritingLayer()?.EndStylusEraserGesture();
    }

    public void SelectContentAt(Point point)
    {
        point = TranslatePoint(point, PageStage);
        var toggle = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var annotationHit = _viewModel?.SelectAnnotationAt(point, toggle) == true;
        if (annotationHit)
        {
            if (!toggle) GetActiveHandwritingLayer()?.ClearInkSelection();
        }
        else if (GetActiveHandwritingLayer()?.SelectStrokeAtPoint(point, toggle) == true)
        {
            if (!toggle) _viewModel?.ClearAnnotationSelections();
        }
        else if (!toggle)
        {
            ClearEditableSelection();
        }
        UpdateLassoSelectionHandlesVisual();
        FocusWorkspaceForKeyboard();
    }

    private void UpdateOverlayHitTesting()
    {
        var isLassoTool = _viewModel?.SelectedTool == EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isLassoTool;
    }

    public void DeleteSelection()
    {
        if (_viewModel?.CurrentPageCommentAnnotations.Any(comment => comment.IsSelected) == true)
        {
            _viewModel.DeleteSelectedAnnotations();
            return;
        }

        var deletedInkCount = GetActiveHandwritingLayer()?.DeleteSelectedStrokes() ?? 0;
        var deletedAnnotationCount = _viewModel?.DeleteSelectedAnnotations() ?? 0;

        if (deletedInkCount > 0 || deletedAnnotationCount > 0)
        {
            GetActiveHandwritingLayer()?.ClearInkSelection();
            _viewModel?.ClearAnnotationSelections();
            ClearLassoDraftVisual();
            ClearLassoSelectionHandlesVisual();
            _viewModel?.MarkCurrentPageInkEdited();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void NudgeSelection(double deltaX, double deltaY)
    {
        if (!HasLassoSelection)
        {
            return;
        }

        var movedInkCount = GetActiveHandwritingLayer()?.MoveSelectedStrokes(new Vector(deltaX, deltaY)) ?? 0;
        var movedAnnotationCount = _viewModel?.MoveSelectedAnnotations(new Vector(deltaX, deltaY)) ?? 0;
        if (movedInkCount > 0 || movedAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
            UpdateLassoSelectionHandlesVisual();
        }
    }

    public void ScaleSelection(double scaleFactor)
    {
        if (!HasLassoSelection || scaleFactor <= 0)
        {
            return;
        }

        var activeHandwritingLayer = GetActiveHandwritingLayer();
        var bounds = GetSelectedContentBounds();
        if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            var pivot = new Point(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2));
            var scaledInkCount = activeHandwritingLayer?.ScaleSelectedStrokes(scaleFactor, pivot) ?? 0;
            var scaledAnnotationCount = _viewModel?.ScaleSelectedAnnotations(scaleFactor, pivot) ?? 0;
            if (scaledInkCount > 0 || scaledAnnotationCount > 0)
            {
                _viewModel?.MarkCurrentPageInkEdited();
                UpdateLassoSelectionHandlesVisual();
            }
        }
    }

    public void SelectAllEditableContent()
    {
        GetActiveHandwritingLayer()?.SelectAllStrokes();
        _viewModel?.SelectAllAnnotations();
        UpdateLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void ClearEditableSelection()
    {
        GetActiveHandwritingLayer()?.ClearInkSelection();
        _viewModel?.ClearAnnotationSelections();
        ClearLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void ApplySelectionColor(Color color)
    {
        var ink = GetActiveHandwritingLayer()?.ApplySelectedStrokeColor(color) ?? 0;
        var annotations = _viewModel?.ApplySelectedAnnotationStrokeColor(color) ?? 0;
        if (ink > 0 || annotations > 0) UpdateLassoSelectionHandlesVisual();
    }

    public void ApplySelectionThickness(double thickness)
    {
        var ink = GetActiveHandwritingLayer()?.ApplySelectedStrokeThickness(thickness) ?? 0;
        var annotations = _viewModel?.ApplySelectedAnnotationThickness(thickness) ?? 0;
        if (ink > 0 || annotations > 0) UpdateLassoSelectionHandlesVisual();
    }

    public void ApplySelectionFill(Color color)
    {
        if ((_viewModel?.ApplySelectedAnnotationFill(color) ?? 0) > 0)
        {
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private HandwritingLayer? GetActiveHandwritingLayer()
    {
        if (_viewModel?.PageDisplayMode == PageDisplayMode.Continuous)
        {
            var surface = FindContinuousPageSurface(_viewModel.CurrentPageNumber);
            return surface?.HandwritingLayerControl;
        }

        return HandwritingSurface;
    }

    private bool CommitPendingInkStroke()
        => GetActiveHandwritingLayer()?.CommitPendingPredictionStroke() == true;

    private void UpdatePendingInkCommitProvider()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.IsWhiteboardDocument)
        {
            if (ReferenceEquals(_viewModel.PendingInkCommitProvider, _pendingInkCommitProvider))
            {
                _viewModel.PendingInkCommitProvider = null;
            }

            return;
        }

        _viewModel.PendingInkCommitProvider = _pendingInkCommitProvider;
    }

    private void ClearSelectionVisual()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearSelectionVisual);
            return;
        }

        _isSelectingText = false;
        _selectionStart = default;
        ReleasePagePointerCapture();
    }

    private void ClearShapeDraftVisual()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearShapeDraftVisual);
            return;
        }

        _isDrawingShape = false;
        _shapeStart = default;
        ReleasePagePointerCapture();
        ShapeDraft.Visibility = Visibility.Collapsed;
        ShapeDraft.Width = 0;
        ShapeDraft.Height = 0;
        Canvas.SetLeft(ShapeDraft, 0);
        Canvas.SetTop(ShapeDraft, 0);
    }

    private void ClearLassoDraftVisual()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearLassoDraftVisual);
            return;
        }

        _isDrawingLasso = false;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _lassoMoveStart = default;
        _lassoScalePivot = default;
        _lassoScaleLastPoint = default;
        _activeLassoResizeHandle = LassoResizeHandleKind.None;
        _lassoPoints.Clear();
        ReleasePagePointerCapture();
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    private void PageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        // When Ctrl is held: zoom only, prevent any scroll
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;

            var mousePositionInScrollViewer = e.GetPosition(PageScrollViewer);
            var contentPositionX = PageScrollViewer.HorizontalOffset + mousePositionInScrollViewer.X;
            var contentPositionY = PageScrollViewer.VerticalOffset + mousePositionInScrollViewer.Y;
            var previousScale = Math.Max(0.0001, _viewModel.PageScale);

            // Suppress ScrollChanged during zoom so content resize doesn't shift scroll position
            _isContinuousScrollSyncChangingPage = true;

            if (e.Delta > 0)
            {
                _viewModel.ZoomIn();
            }
            else if (e.Delta < 0)
            {
                _viewModel.ZoomOut();
            }

            // After layout completes with new content size, adjust scroll to keep mouse position stable
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_viewModel is null)
                {
                    _isContinuousScrollSyncChangingPage = false;
                    return;
                }

                var nextScale = Math.Max(0.0001, _viewModel.PageScale);
                var scaleFactor = nextScale / previousScale;
                var targetHorizontalOffset = (contentPositionX * scaleFactor) - mousePositionInScrollViewer.X;
                var targetVerticalOffset = (contentPositionY * scaleFactor) - mousePositionInScrollViewer.Y;

                PageScrollViewer.ScrollToHorizontalOffset(Math.Max(0, targetHorizontalOffset));
                PageScrollViewer.ScrollToVerticalOffset(Math.Max(0, targetVerticalOffset));
                _isContinuousScrollSyncChangingPage = false;
            }), System.Windows.Threading.DispatcherPriority.Render);
            return;
        }

        // Without Ctrl: let ScrollViewer scroll normally (e.Handled stays false)
    }

    private void UpdateTouchPanningMode()
    {
        if (_viewModel is null)
        {
            PageScrollViewer.PanningMode = PanningMode.None;
            return;
        }

        PageScrollViewer.PanningMode = _viewModel.CanPanPageWithTouch ? PanningMode.Both : PanningMode.None;
    }

    private void BeginPagePointerCapture(TouchDevice? touchDevice)
    {
        if (touchDevice is null)
        {
            PageStage.CaptureMouse();
            return;
        }

        _activePageTouchDevice = touchDevice;
        PageStage.CaptureTouch(touchDevice);
    }

    private void ReleasePagePointerCapture()
    {
        PageStage.ReleaseMouseCapture();

        if (_activePageTouchDevice is null)
        {
            return;
        }

        try
        {
            PageStage.ReleaseTouchCapture(_activePageTouchDevice);
        }
        catch
        {
            // Best effort only.
        }
        finally
        {
            _activePageTouchDevice = null;
        }
    }

    private void PageScrollViewer_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_viewModel is null || _viewModel.PageDisplayMode != PageDisplayMode.Continuous || _isSyncingContinuousCurrentPage || _isScrollingContinuousIntoView)
        {
            return;
        }

        try
        {
            _isSyncingContinuousCurrentPage = true;
            SyncContinuousCurrentPageFromViewport();
        }
        finally
        {
            _isSyncingContinuousCurrentPage = false;
        }
    }

    private void SyncContinuousCurrentPageFromViewport()
    {
        if (_viewModel is null)
        {
            return;
        }

        var viewportCenter = PageScrollViewer.VerticalOffset + (PageScrollViewer.ViewportHeight * 0.5);
        var bestPageNumber = 0;
        var bestDistance = double.MaxValue;

        foreach (var item in _viewModel.ContinuousPages)
        {
            var container = FindContinuousPageSurface(item.PageNumber);
            if (container is null)
            {
                continue;
            }

            var topLeft = container.TransformToAncestor(PageScrollViewer).Transform(new Point(0, 0));
            var pageCenter = PageScrollViewer.VerticalOffset + topLeft.Y + (container.ActualHeight * 0.5);
            var distance = Math.Abs(pageCenter - viewportCenter);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestPageNumber = item.PageNumber;
            }
        }

        if (bestPageNumber > 0 && bestPageNumber != _viewModel.CurrentPageNumber)
        {
            try
            {
                _isContinuousScrollSyncChangingPage = true;
                _viewModel.SelectPage(bestPageNumber);
                _viewModel.RefreshContinuousPagesAroundCurrent();
            }
            finally
            {
                _isContinuousScrollSyncChangingPage = false;
            }
        }
    }

    private ContinuousPageSurface? FindContinuousPageSurface(int pageNumber)
    {
        return FindVisualChildren<ContinuousPageSurface>(PageScrollViewer)
            .FirstOrDefault(surface => surface.DataContext is ContinuousPageItemViewModel item && item.PageNumber == pageNumber);
    }

    private void ScrollContinuousPageIntoView(int pageNumber)
    {
        if (_viewModel is null || _isScrollingContinuousIntoView || pageNumber < 1)
        {
            return;
        }

        var target = FindContinuousPageSurface(pageNumber);
        if (target is null)
        {
            return;
        }

        try
        {
            _isScrollingContinuousIntoView = true;
            var topLeft = target.TransformToAncestor(PageScrollViewer).Transform(new Point(0, 0));
            var targetOffset = PageScrollViewer.VerticalOffset + topLeft.Y - 12;
            PageScrollViewer.ScrollToVerticalOffset(Math.Max(0, targetOffset));
        }
        finally
        {
            _isScrollingContinuousIntoView = false;
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is null)
        {
            yield break;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < childCount; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private bool IsPagePointerCaptured(TouchDevice? touchDevice)
        => touchDevice is null
            ? PageStage.IsMouseCaptured
            : _activePageTouchDevice is not null && ReferenceEquals(_activePageTouchDevice, touchDevice);

    private async void PageStage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => await HandlePageStagePointerDownAsync(e.GetPosition(PageStage), null, e);

    private async void PageStage_PreviewTouchDown(object sender, TouchEventArgs e)
        => await HandlePageStagePointerDownAsync(e.GetTouchPoint(PageStage).Position, e.TouchDevice, e);

    private void PageStage_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (_viewModel?.InputTool != EditorToolKind.Comment)
        {
            return;
        }

        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _isStylusPlacingComment = true;
        _stylusCommentPlacementMoved = false;
        _stylusCommentPlacementStart = ClampPoint(e.GetPosition(PageStage));
        _activeCommentStylusDevice = e.StylusDevice;
        Stylus.Capture(PageStage);
        e.Handled = true;
    }

    private void PageStage_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (!_isStylusPlacingComment ||
            (_activeCommentStylusDevice is not null && !ReferenceEquals(_activeCommentStylusDevice, e.StylusDevice)))
        {
            return;
        }

        _isStylusPlacingComment = false;
        _activeCommentStylusDevice = null;
        PageStage.ReleaseStylusCapture();
        if (!_stylusCommentPlacementMoved)
        {
            _viewModel?.AddCommentAnnotation(ClampPoint(e.GetPosition(PageStage)));
        }

        e.Handled = true;
    }

    private async Task HandlePageStagePointerDownAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (_viewModel.InputTool == EditorToolKind.Comment)
        {
            _isPlacingComment = true;
            _commentPlacementMoved = false;
            _commentPlacementStart = ClampPoint(position);
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
        {
            return;
        }

        // Image annotation interaction — works regardless of selected tool
        var clampPos = ClampPoint(position);
        var imageHandle = FindImageHandleHit(e.OriginalSource as DependencyObject);
        if (imageHandle == "RotateHandle")
        {
            _viewModel.ClearAnnotationSelections();
            _viewModel.PushImageUndoState("Transform");
            _isRotatingImage = true;
            _imageInteractionStart = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (imageHandle is "ResizeTL" or "ResizeTR" or "ResizeBL" or "ResizeBR")
        {
            _viewModel.PushImageUndoState("Transform");
            _isResizingImage = true;
            _activeImageResizeHandle = imageHandle;
            _imageInteractionStart = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        var isDirectSelectionTool = _viewModel.InputTool is EditorToolKind.Select or EditorToolKind.Lasso;
        if (isDirectSelectionTool)
        {
            FocusWorkspaceForKeyboard();
        }

        if (isDirectSelectionTool &&
            IsLassoResizeHandleHit(clampPos, out var directResizeHandle, out var directResizePivot))
        {
            _isScalingLassoSelection = true;
            _activeLassoResizeHandle = directResizeHandle;
            _lassoScalePivot = directResizePivot;
            _lassoScaleLastPoint = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (isDirectSelectionTool &&
            !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            IsLassoSelectionHit(clampPos))
        {
            _isMovingLassoSelection = true;
            _lassoMoveStart = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (isDirectSelectionTool)
        {
            var toggleSelection = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var annotationHit = _viewModel.SelectAnnotationAt(clampPos, toggleSelection);
            if (annotationHit)
            {
                if (!toggleSelection)
                {
                    GetActiveHandwritingLayer()?.ClearInkSelection();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (_viewModel.IsSelectedAnnotationAt(clampPos))
                {
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = clampPos;
                    BeginPagePointerCapture(touchDevice);
                }
                e.Handled = true;
                return;
            }

            var inkHit = GetActiveHandwritingLayer()?.SelectStrokeAtPoint(clampPos, toggleSelection) == true;
            if (inkHit)
            {
                if (!toggleSelection)
                {
                    _viewModel.ClearAnnotationSelections();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (GetActiveHandwritingLayer()?.IsPointOverSelectedStrokes(clampPos) == true)
                {
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = clampPos;
                    BeginPagePointerCapture(touchDevice);
                }
                e.Handled = true;
                return;
            }

            if (!toggleSelection)
            {
                GetActiveHandwritingLayer()?.ClearInkSelection();
                _viewModel.ClearAnnotationSelections();
                ClearLassoSelectionHandlesVisual();
            }
        }

        if (_viewModel.InputTool == EditorToolKind.Shape)
        {
            _isDrawingShape = true;
            _shapeStart = clampPos;
            UpdateShapeDraftVisual(_shapeStart, _shapeStart);
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (_viewModel.InputTool == EditorToolKind.Lasso)
        {
            _isDrawingLasso = true;
            _lassoPoints.Clear();
            GetActiveHandwritingLayer()?.ClearInkSelection();
            _viewModel.ClearAnnotationSelections();
            _lassoPoints.Add(clampPos);
            UpdateLassoDraftVisual();
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (_viewModel.InputTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
        {
            return;
        }

        _isSelectingText = true;
        _selectionStart = ClampPoint(position);
        UpdateSelectionVisual(_selectionStart, _selectionStart);
        BeginPagePointerCapture(touchDevice);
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

    private static string FindImageHandleHit(DependencyObject? source)
    {
        var current = source;
        while (current is FrameworkElement element)
        {
            if (element.Name is "ResizeTL" or "ResizeTR" or "ResizeBL" or "ResizeBR" or "RotateHandle")
            {
                return element.Name;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return string.Empty;
    }

    private void PageStage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(PageStage);
        UpdateCommentHoverPreview(position);
        HandlePageStagePointerMove(position, null, e);

        if (!e.Handled)
        {
            _ = UpdateSelectableTextCursorAsync(position);
        }
    }

    private void PageStage_PreviewTouchMove(object sender, TouchEventArgs e)
        => HandlePageStagePointerMove(e.GetTouchPoint(PageStage).Position, e.TouchDevice, e);

    private void PageStage_MouseEnter(object sender, MouseEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(PageStage));
        if (_viewModel is null || _viewModel.InputTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
        {
            ResetSelectableTextCursor();
            return;
        }

        _ = UpdateSelectableTextCursorAsync(e.GetPosition(PageStage));
    }

    private void PageStage_MouseLeave(object sender, MouseEventArgs e)
    {
        ResetSelectableTextCursor();
        CommentHoverPreview.Visibility = Visibility.Collapsed;
    }

    private void PageStage_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_isStylusPlacingComment)
        {
            _stylusCommentPlacementMoved |= DistanceSquared(
                _stylusCommentPlacementStart,
                ClampPoint(e.GetPosition(PageStage))) >= 16;
            e.Handled = true;
            return;
        }

        UpdateCommentHoverPreview(e.GetPosition(PageStage));
    }

    private void PageStage_StylusLeave(object sender, StylusEventArgs e)
        => CommentHoverPreview.Visibility = Visibility.Collapsed;

    private void UpdateCommentHoverPreview(Point position)
    {
        if (_viewModel?.InputTool != EditorToolKind.Comment || PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
            return;
        }

        var point = ClampPoint(position);
        Canvas.SetLeft(CommentHoverPreview, point.X - 14);
        Canvas.SetTop(CommentHoverPreview, point.Y - 14);
        CommentHoverPreview.Visibility = Visibility.Visible;
    }

    private void HandlePageStagePointerMove(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        if (_isPlacingComment && IsPagePointerCaptured(touchDevice))
        {
            _commentPlacementMoved |= DistanceSquared(_commentPlacementStart, ClampPoint(position)) >= 16;
            e.Handled = true;
            return;
        }

        if (_isMovingImage && IsPagePointerCaptured(touchDevice))
        {
            var movePoint = ClampPoint(position);
            var displayDelta = movePoint - _imageInteractionStart;
            _viewModel?.MoveSelectedAnnotations(displayDelta);
            _imageInteractionStart = movePoint;
            e.Handled = true;
            return;
        }

        if (_isResizingImage && IsPagePointerCaptured(touchDevice))
        {
            var resizePoint = ClampPoint(position);
            var delta = resizePoint - _imageInteractionStart;
            double dL = 0, dT = 0, dR = 0, dB = 0;
            switch (_activeImageResizeHandle)
            {
                case "ResizeTL": dL = delta.X; dT = delta.Y; break;
                case "ResizeTR": dR = delta.X; dT = delta.Y; break;
                case "ResizeBL": dL = delta.X; dB = delta.Y; break;
                case "ResizeBR": dR = delta.X; dB = delta.Y; break;
            }
            _viewModel?.ResizeSelectedImageAnnotations(dL, dT, dR, dB);
            _imageInteractionStart = resizePoint;
            e.Handled = true;
            return;
        }

        if (_isRotatingImage && IsPagePointerCaptured(touchDevice))
        {
            var rotatePoint = ClampPoint(position);
            var deltaAngle = (rotatePoint.X - _imageInteractionStart.X) * 0.5;
            if (Math.Abs(deltaAngle) >= 1)
            {
                _viewModel?.RotateSelectedImageAnnotations(deltaAngle);
                _imageInteractionStart = rotatePoint;
            }
            e.Handled = true;
            return;
        }

        if (_isMovingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            var lassoCurrentPoint = ClampPoint(position);
            var displayDelta = lassoCurrentPoint - _lassoMoveStart;
            MoveLassoSelection(displayDelta);
            _lassoMoveStart = lassoCurrentPoint;
            e.Handled = true;
            return;
        }

        if (_isScalingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            var scalePoint = ClampPoint(position);
            var (scaleX, scaleY) = CalculateLassoScaleFactors(scalePoint);
            _lassoScaleLastPoint = scalePoint;
            ScaleLassoSelection(scaleX, scaleY, _lassoScalePivot);
            e.Handled = true;
            return;
        }

        if (_isDrawingShape && IsPagePointerCaptured(touchDevice))
        {
            var shapeCurrentPoint = ClampPoint(position);
            UpdateShapeDraftVisual(_shapeStart, shapeCurrentPoint);
            e.Handled = true;
            return;
        }

        if (_isDrawingLasso && IsPagePointerCaptured(touchDevice))
        {
            var lassoPoint = ClampPoint(position);
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoPoint) >= 9)
            {
                _lassoPoints.Add(lassoPoint);
                UpdateLassoDraftVisual();
            }

            e.Handled = true;
            return;
        }

        if (!_isSelectingText || !IsPagePointerCaptured(touchDevice))
        {
            return;
        }

        var currentPoint = ClampPoint(position);
        UpdateSelectionVisual(_selectionStart, currentPoint);
        e.Handled = true;
    }

    private async void PageStage_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => await HandlePageStagePointerUpAsync(e.GetPosition(PageStage), null, e);

    private async void PageStage_PreviewTouchUp(object sender, TouchEventArgs e)
        => await HandlePageStagePointerUpAsync(e.GetTouchPoint(PageStage).Position, e.TouchDevice, e);

    private async Task HandlePageStagePointerUpAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        if (_isPlacingComment && IsPagePointerCaptured(touchDevice))
        {
            _isPlacingComment = false;
            ReleasePagePointerCapture();
            var commentPoint = ClampPoint(position);
            if (!_commentPlacementMoved)
            {
                _viewModel?.AddCommentAnnotation(commentPoint);
            }

            e.Handled = true;
            return;
        }

        if (_isMovingImage && IsPagePointerCaptured(touchDevice))
        {
            _isMovingImage = false;
            _imageInteractionStart = default;
            ReleasePagePointerCapture();
            e.Handled = true;
            return;
        }

        if (_isResizingImage && IsPagePointerCaptured(touchDevice))
        {
            _isResizingImage = false;
            _activeImageResizeHandle = string.Empty;
            _imageInteractionStart = default;
            ReleasePagePointerCapture();
            e.Handled = true;
            return;
        }

        if (_isRotatingImage && IsPagePointerCaptured(touchDevice))
        {
            _isRotatingImage = false;
            _imageInteractionStart = default;
            ReleasePagePointerCapture();
            e.Handled = true;
            return;
        }

        if (_isScalingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            _isScalingLassoSelection = false;
            _lassoScalePivot = default;
            _lassoScaleLastPoint = default;
            _activeLassoResizeHandle = LassoResizeHandleKind.None;
            ReleasePagePointerCapture();
            e.Handled = true;
            return;
        }

        if (_isMovingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            _isMovingLassoSelection = false;
            _lassoMoveStart = default;
            ReleasePagePointerCapture();
            e.Handled = true;
            return;
        }

        if (_isDrawingShape && IsPagePointerCaptured(touchDevice))
        {
            _isDrawingShape = false;
            ReleasePagePointerCapture();

            var shapeEndPoint = ClampPoint(position);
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

        if (_isDrawingLasso && IsPagePointerCaptured(touchDevice))
        {
            _isDrawingLasso = false;
            ReleasePagePointerCapture();

            var lassoEndPoint = ClampPoint(position);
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

            var completedLasso = _lassoPoints.ToArray();
            GetActiveHandwritingLayer()?.SelectStrokesInsideLasso(completedLasso);
            _viewModel?.ApplyLassoSelection(completedLasso);
            ClearLassoDraftVisual();
            UpdateLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        if (!_isSelectingText || !IsPagePointerCaptured(touchDevice))
        {
            return;
        }

        _isSelectingText = false;
        ReleasePagePointerCapture();

        var endPoint = ClampPoint(position);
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
            await _viewModel.SelectTextAsync(selection, new Size(PageStage.ActualWidth, PageStage.ActualHeight));

            if (string.IsNullOrWhiteSpace(_viewModel.SelectedText))
            {
                ClearSelectionVisual();
                return;
            }

        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Text selection failed", exception);
            ClearSelectionVisual();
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
        // The boxed drag preview was removed; native-text selection now relies on the
        // cursor hint and final highlight layer only.
    }

    private void HideSelectionDraftVisual()
    {
        // Intentionally empty.
    }

    private async Task UpdateSelectableTextCursorAsync(Point position)
    {
        if (_viewModel is null || _viewModel.InputTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
        {
            ResetSelectableTextCursor();
            return;
        }

        if (!double.IsNaN(_lastTextCursorProbePoint.X) &&
            DistanceSquared(_lastTextCursorProbePoint, position) < 9)
        {
            return;
        }

        _lastTextCursorProbePoint = position;
        CancelSelectableTextCursorProbe();

        var cancellationSource = new CancellationTokenSource();
        _textCursorProbeCancellationSource = cancellationSource;

        try
        {
            var probeSize = 16d;
            var probeBounds = new Rect(
                position.X - (probeSize / 2),
                position.Y - (probeSize / 2),
                probeSize,
                probeSize);

            var hasSelectableText = await _viewModel.HasTextAtAsync(
                    probeBounds,
                    new Size(PageStage.ActualWidth, PageStage.ActualHeight),
                    cancellationSource.Token)
                .ConfigureAwait(true);

            if (cancellationSource.IsCancellationRequested ||
                _viewModel is null ||
                _viewModel.InputTool != EditorToolKind.Select ||
                !_viewModel.CurrentPageHasNativeText)
            {
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                PageStage.Cursor = hasSelectableText ? Cursors.IBeam : Cursors.Arrow;
            }
            else
            {
                Dispatcher.Invoke(() => PageStage.Cursor = hasSelectableText ? Cursors.IBeam : Cursors.Arrow);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Selectable text cursor probe failed", exception);
            if (Dispatcher.CheckAccess())
            {
                PageStage.Cursor = Cursors.Arrow;
            }
            else
            {
                Dispatcher.Invoke(() => PageStage.Cursor = Cursors.Arrow);
            }
        }
        finally
        {
            if (ReferenceEquals(_textCursorProbeCancellationSource, cancellationSource))
            {
                _textCursorProbeCancellationSource = null;
            }

            cancellationSource.Dispose();
        }
    }

    private void ResetSelectableTextCursor()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ResetSelectableTextCursor);
            return;
        }

        CancelSelectableTextCursorProbe();
        _lastTextCursorProbePoint = new Point(double.NaN, double.NaN);
        PageStage.Cursor = Cursors.Arrow;
    }

    private void CancelSelectableTextCursorProbe()
    {
        try
        {
            _textCursorProbeCancellationSource?.Cancel();
        }
        catch
        {
            // Best effort only.
        }
        finally
        {
            _textCursorProbeCancellationSource?.Dispose();
            _textCursorProbeCancellationSource = null;
        }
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

    private void UpdateLassoSelectionHandlesVisual()
    {
        if (_viewModel is null)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        var bounds = GetSelectedContentBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        _viewModel.SetEditableSelectionState(HasLassoSelection);

        var centerX = bounds.Left + (bounds.Width / 2);
        var centerY = bounds.Top + (bounds.Height / 2);
        PositionLassoResizeHandle(LassoResizeHandleTopLeft, bounds.Left, bounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleTop, centerX, bounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleTopRight, bounds.Right, bounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleRight, bounds.Right, centerY);
        PositionLassoResizeHandle(LassoResizeHandleBottomRight, bounds.Right, bounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleBottom, centerX, bounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleBottomLeft, bounds.Left, bounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleLeft, bounds.Left, centerY);
    }

    private Rect GetSelectedContentBounds()
    {
        var inkBounds = GetActiveHandwritingLayer()?.GetSelectedStrokesDisplayBounds() ?? Rect.Empty;
        var annotationBounds = _viewModel?.GetSelectedAnnotationBounds() ?? Rect.Empty;
        if (inkBounds.IsEmpty) return annotationBounds;
        if (annotationBounds.IsEmpty) return inkBounds;
        return Rect.Union(inkBounds, annotationBounds);
    }

    private void ClearLassoSelectionHandlesVisual()
    {
        HideLassoResizeHandle(LassoResizeHandleTopLeft);
        HideLassoResizeHandle(LassoResizeHandleTop);
        HideLassoResizeHandle(LassoResizeHandleTopRight);
        HideLassoResizeHandle(LassoResizeHandleRight);
        HideLassoResizeHandle(LassoResizeHandleBottomLeft);
        HideLassoResizeHandle(LassoResizeHandleBottom);
        HideLassoResizeHandle(LassoResizeHandleBottomRight);
        HideLassoResizeHandle(LassoResizeHandleLeft);
        _viewModel?.SetEditableSelectionState(false);
    }

    private static void PositionLassoResizeHandle(Border handle, double centerX, double centerY)
    {
        handle.Visibility = Visibility.Visible;
        Canvas.SetLeft(handle, centerX - (handle.Width / 2));
        Canvas.SetTop(handle, centerY - (handle.Height / 2));
    }

    private static void HideLassoResizeHandle(Border handle)
    {
        handle.Visibility = Visibility.Collapsed;
        Canvas.SetLeft(handle, 0);
        Canvas.SetTop(handle, 0);
    }

    private bool IsLassoSelectionHit(Point point)
        => (GetActiveHandwritingLayer()?.IsPointOverSelectedStrokes(point) ?? false) ||
           (_viewModel?.IsSelectedAnnotationAt(point) ?? false);

    private bool IsLassoResizeHandleHit(Point point, out LassoResizeHandleKind handleKind, out Point pivotPoint)
    {
        handleKind = LassoResizeHandleKind.None;
        pivotPoint = default;

        var bounds = GetSelectedContentBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            return false;
        }

        const double hitRadius = 20;
        var topLeft = new Rect(bounds.Left - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2);
        var top = new Rect(bounds.Left + (bounds.Width / 2) - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2);
        var topRight = new Rect(bounds.Right - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2);
        var right = new Rect(bounds.Right - hitRadius, bounds.Top + (bounds.Height / 2) - hitRadius, hitRadius * 2, hitRadius * 2);
        var bottomLeft = new Rect(bounds.Left - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2);
        var bottom = new Rect(bounds.Left + (bounds.Width / 2) - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2);
        var bottomRight = new Rect(bounds.Right - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2);
        var left = new Rect(bounds.Left - hitRadius, bounds.Top + (bounds.Height / 2) - hitRadius, hitRadius * 2, hitRadius * 2);

        if (topLeft.Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopLeft;
            pivotPoint = new Point(bounds.Right, bounds.Bottom);
            return true;
        }

        if (top.Contains(point))
        {
            handleKind = LassoResizeHandleKind.Top;
            pivotPoint = new Point(bounds.Left + (bounds.Width / 2), bounds.Bottom);
            return true;
        }

        if (topRight.Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopRight;
            pivotPoint = new Point(bounds.Left, bounds.Bottom);
            return true;
        }

        if (right.Contains(point))
        {
            handleKind = LassoResizeHandleKind.Right;
            pivotPoint = new Point(bounds.Left, bounds.Top + (bounds.Height / 2));
            return true;
        }

        if (bottomLeft.Contains(point))
        {
            handleKind = LassoResizeHandleKind.BottomLeft;
            pivotPoint = new Point(bounds.Right, bounds.Top);
            return true;
        }

        if (bottomRight.Contains(point))
        {
            handleKind = LassoResizeHandleKind.BottomRight;
            pivotPoint = new Point(bounds.Left, bounds.Top);
            return true;
        }

        if (bottom.Contains(point))
        {
            handleKind = LassoResizeHandleKind.Bottom;
            pivotPoint = new Point(bounds.Left + (bounds.Width / 2), bounds.Top);
            return true;
        }

        if (left.Contains(point))
        {
            handleKind = LassoResizeHandleKind.Left;
            pivotPoint = new Point(bounds.Right, bounds.Top + (bounds.Height / 2));
            return true;
        }

        return false;
    }

    private void MoveLassoSelection(Vector displayDelta)
    {
        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return;
        }

        var movedInkCount = GetActiveHandwritingLayer()?.MoveSelectedStrokes(displayDelta) ?? 0;
        var movedAnnotationCount = _viewModel?.MoveSelectedAnnotations(displayDelta) ?? 0;

        if (movedInkCount > 0 || movedAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
        }

        UpdateLassoSelectionHandlesVisual();
    }

    private (double ScaleX, double ScaleY) CalculateLassoScaleFactors(Point currentPoint)
    {
        var scaleX = 1.0;
        var scaleY = 1.0;

        if (_activeLassoResizeHandle is LassoResizeHandleKind.TopLeft or
            LassoResizeHandleKind.BottomLeft or
            LassoResizeHandleKind.Left)
        {
            scaleX = CalculateScaleRatio(
                _lassoScalePivot.X - currentPoint.X,
                _lassoScalePivot.X - _lassoScaleLastPoint.X);
        }
        else if (_activeLassoResizeHandle is LassoResizeHandleKind.TopRight or
                 LassoResizeHandleKind.BottomRight or
                 LassoResizeHandleKind.Right)
        {
            scaleX = CalculateScaleRatio(
                currentPoint.X - _lassoScalePivot.X,
                _lassoScaleLastPoint.X - _lassoScalePivot.X);
        }

        if (_activeLassoResizeHandle is LassoResizeHandleKind.TopLeft or
            LassoResizeHandleKind.TopRight or
            LassoResizeHandleKind.Top)
        {
            scaleY = CalculateScaleRatio(
                _lassoScalePivot.Y - currentPoint.Y,
                _lassoScalePivot.Y - _lassoScaleLastPoint.Y);
        }
        else if (_activeLassoResizeHandle is LassoResizeHandleKind.BottomLeft or
                 LassoResizeHandleKind.BottomRight or
                 LassoResizeHandleKind.Bottom)
        {
            scaleY = CalculateScaleRatio(
                currentPoint.Y - _lassoScalePivot.Y,
                _lassoScaleLastPoint.Y - _lassoScalePivot.Y);
        }

        return (scaleX, scaleY);
    }

    private static double CalculateScaleRatio(double currentDistance, double previousDistance)
    {
        if (currentDistance <= 0.001 || previousDistance <= 0.001)
        {
            return 1.0;
        }

        return Math.Clamp(currentDistance / previousDistance, 0.2, 5.0);
    }

    private void ScaleLassoSelection(double scaleX, double scaleY, Point pivotPoint)
    {
        if (Math.Abs(scaleX - 1.0) < 0.001 && Math.Abs(scaleY - 1.0) < 0.001)
        {
            return;
        }

        var scaledInkCount = GetActiveHandwritingLayer()?.ScaleSelectedStrokes(scaleX, scaleY, pivotPoint) ?? 0;
        var scaledAnnotationCount = _viewModel?.ScaleSelectedAnnotations(scaleX, scaleY, pivotPoint) ?? 0;
        if (scaledInkCount > 0 || scaledAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private static double DistanceBetweenPoints(Point left, Point right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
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

    private void PageNumberEditor_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox textBox || _viewModel is null || _viewModel.TotalPages == 0)
        {
            return;
        }

        if (textBox.IsReadOnly)
        {
            textBox.IsReadOnly = false;
            textBox.Text = _viewModel.CurrentPageNumber.ToString();
            textBox.SelectAll();
            textBox.Focus();
            e.Handled = true;
        }
    }

    private void PageNumberEditor_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (_viewModel is not null && int.TryParse(textBox.Text, out var page))
            {
                page = Math.Clamp(page, 1, _viewModel.TotalPages);
                _viewModel.SelectPage(page);
            }

            ExitPageEditMode(textBox);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ExitPageEditMode(textBox);
            e.Handled = true;
        }
    }

    private void PageNumberEditor_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox textBox)
        {
            ExitPageEditMode(textBox);
        }
    }

    private void ExitPageEditMode(TextBox textBox)
    {
        textBox.IsReadOnly = true;
        if (_viewModel is not null)
        {
            textBox.Text = _viewModel.CurrentPageDisplay;
        }
    }
}
