using System.ComponentModel;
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
        TopRight,
        BottomLeft,
        BottomRight,
    }

    private EditorViewModel? _viewModel;
    private bool _isSelectingText;
    private bool _isDrawingShape;
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private Point _selectionStart;
    private Point _shapeStart;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private double _lassoScaleLastDistance;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();
    private TouchDevice? _activePageTouchDevice;
    private CancellationTokenSource? _textCursorProbeCancellationSource;
    private Point _lastTextCursorProbePoint = new(double.NaN, double.NaN);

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
                break;
            case nameof(EditorViewModel.SelectedTool):
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                UpdateOverlayHitTesting();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.SelectedTool == EditorToolKind.Select && _viewModel.CurrentPageHasNativeText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
                }
                break;
            case nameof(EditorViewModel.CurrentPageHasNativeText):
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.SelectedTool == EditorToolKind.Select && _viewModel.CurrentPageHasNativeText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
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

    public void Undo()
    {
        if (HandwritingSurface.CanUndo)
        {
            HandwritingSurface.Undo();
            UpdateLassoSelectionHandlesVisual();
        }
    }

    public void Redo()
    {
        if (HandwritingSurface.CanRedo)
        {
            HandwritingSurface.Redo();
            UpdateLassoSelectionHandlesVisual();
        }
    }

    public bool CanUndo => HandwritingSurface.CanUndo;
    public bool CanRedo => HandwritingSurface.CanRedo;
    public bool CanDeleteSelection => HandwritingSurface.HasSelection || (_viewModel?.HasSelectedAnnotations ?? false);
    public bool HasLassoSelection => HandwritingSurface.HasSelection || (_viewModel?.HasSelectedAnnotations ?? false);

    private void UpdateOverlayHitTesting()
    {
        var isLassoTool = _viewModel?.SelectedTool == EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isLassoTool;
    }

    public void DeleteSelection()
    {
        var deletedInkCount = HandwritingSurface.DeleteSelectedStrokes();
        var deletedAnnotationCount = _viewModel?.DeleteSelectedAnnotations() ?? 0;

        if (deletedInkCount > 0 || deletedAnnotationCount > 0)
        {
            HandwritingSurface.ClearInkSelection();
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

        var movedInkCount = HandwritingSurface.MoveSelectedStrokes(new Vector(deltaX, deltaY));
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

        var bounds = HandwritingSurface.GetSelectedStrokesDisplayBounds();
        if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            var pivot = new Point(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2));
            var scaledInkCount = HandwritingSurface.ScaleSelectedStrokes(scaleFactor, pivot);
            if (scaledInkCount > 0)
            {
                _viewModel?.MarkCurrentPageInkEdited();
                UpdateLassoSelectionHandlesVisual();
            }
        }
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
        _lassoScaleLastDistance = 0;
        _activeLassoResizeHandle = LassoResizeHandleKind.None;
        _lassoPoints.Clear();
        ReleasePagePointerCapture();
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

    private bool IsPagePointerCaptured(TouchDevice? touchDevice)
        => touchDevice is null
            ? PageStage.IsMouseCaptured
            : _activePageTouchDevice is not null && ReferenceEquals(_activePageTouchDevice, touchDevice);

    private async void PageStage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => await HandlePageStagePointerDownAsync(e.GetPosition(PageStage), null, e);

    private async void PageStage_PreviewTouchDown(object sender, TouchEventArgs e)
        => await HandlePageStagePointerDownAsync(e.GetTouchPoint(PageStage).Position, e.TouchDevice, e);

    private async Task HandlePageStagePointerDownAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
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

            _viewModel.AddCommentAnnotation(ClampPoint(position));
            e.Handled = true;
            return;
        }

        if (PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
        {
            return;
        }

        if (_viewModel.SelectedTool == EditorToolKind.Shape)
        {
            _isDrawingShape = true;
            _shapeStart = ClampPoint(position);
            UpdateShapeDraftVisual(_shapeStart, _shapeStart);
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (_viewModel.SelectedTool == EditorToolKind.Lasso)
        {
            var lassoPointer = ClampPoint(position);
            if (IsLassoResizeHandleHit(lassoPointer, out var resizeHandle, out var resizePivot))
            {
                _isScalingLassoSelection = true;
                _activeLassoResizeHandle = resizeHandle;
                _lassoScalePivot = resizePivot;
                _lassoScaleLastDistance = Math.Max(0.001, DistanceBetweenPoints(_lassoScalePivot, lassoPointer));
                BeginPagePointerCapture(touchDevice);
                e.Handled = true;
                return;
            }

            if (IsLassoSelectionHit(lassoPointer))
            {
                _isMovingLassoSelection = true;
                _lassoMoveStart = lassoPointer;
                BeginPagePointerCapture(touchDevice);
                e.Handled = true;
                return;
            }

            _isDrawingLasso = true;
            _lassoPoints.Clear();
            HandwritingSurface.ClearInkSelection();
            _viewModel.ClearAnnotationSelections();
            _lassoPoints.Add(lassoPointer);
            UpdateLassoDraftVisual();
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (_viewModel.SelectedTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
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

    private void PageStage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(PageStage);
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
        if (_viewModel is null || _viewModel.SelectedTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
        {
            ResetSelectableTextCursor();
            return;
        }

        _ = UpdateSelectableTextCursorAsync(e.GetPosition(PageStage));
    }

    private void PageStage_MouseLeave(object sender, MouseEventArgs e)
    {
        ResetSelectableTextCursor();
    }

    private void HandlePageStagePointerMove(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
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
            var currentDistance = Math.Max(0.001, DistanceBetweenPoints(_lassoScalePivot, scalePoint));
            var scaleFactor = currentDistance / Math.Max(0.001, _lassoScaleLastDistance);
            _lassoScaleLastDistance = currentDistance;
            ScaleLassoSelection(scaleFactor, _lassoScalePivot);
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
        if (_isScalingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            _isScalingLassoSelection = false;
            _lassoScalePivot = default;
            _lassoScaleLastDistance = 0;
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
            HandwritingSurface.SelectStrokesInsideLasso(completedLasso);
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
        if (_viewModel is null || _viewModel.SelectedTool != EditorToolKind.Select || !_viewModel.CurrentPageHasNativeText)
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
                _viewModel.SelectedTool != EditorToolKind.Select ||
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

        var bounds = HandwritingSurface.GetSelectedStrokesDisplayBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        const double halfHandleSize = 5;
        PositionLassoResizeHandle(LassoResizeHandleTopLeft, bounds.Left, bounds.Top, halfHandleSize);
        PositionLassoResizeHandle(LassoResizeHandleTopRight, bounds.Right, bounds.Top, halfHandleSize);
        PositionLassoResizeHandle(LassoResizeHandleBottomLeft, bounds.Left, bounds.Bottom, halfHandleSize);
        PositionLassoResizeHandle(LassoResizeHandleBottomRight, bounds.Right, bounds.Bottom, halfHandleSize);
    }

    private void ClearLassoSelectionHandlesVisual()
    {
        HideLassoResizeHandle(LassoResizeHandleTopLeft);
        HideLassoResizeHandle(LassoResizeHandleTopRight);
        HideLassoResizeHandle(LassoResizeHandleBottomLeft);
        HideLassoResizeHandle(LassoResizeHandleBottomRight);
    }

    private static void PositionLassoResizeHandle(Border handle, double centerX, double centerY, double halfHandleSize)
    {
        handle.Visibility = Visibility.Visible;
        Canvas.SetLeft(handle, centerX - halfHandleSize);
        Canvas.SetTop(handle, centerY - halfHandleSize);
    }

    private static void HideLassoResizeHandle(Border handle)
    {
        handle.Visibility = Visibility.Collapsed;
        Canvas.SetLeft(handle, 0);
        Canvas.SetTop(handle, 0);
    }

    private bool IsLassoSelectionHit(Point point)
        => HandwritingSurface.IsPointOverSelectedStrokes(point) ||
           (_viewModel?.IsSelectedAnnotationAt(point) ?? false);

    private bool IsLassoResizeHandleHit(Point point, out LassoResizeHandleKind handleKind, out Point pivotPoint)
    {
        handleKind = LassoResizeHandleKind.None;
        pivotPoint = default;

        var bounds = HandwritingSurface.GetSelectedStrokesDisplayBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            return false;
        }

        const double hitRadius = 12;
        var topLeft = new Rect(bounds.Left - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2);
        var topRight = new Rect(bounds.Right - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2);
        var bottomLeft = new Rect(bounds.Left - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2);
        var bottomRight = new Rect(bounds.Right - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2);

        if (topLeft.Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopLeft;
            pivotPoint = new Point(bounds.Right, bounds.Bottom);
            return true;
        }

        if (topRight.Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopRight;
            pivotPoint = new Point(bounds.Left, bounds.Bottom);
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

        return false;
    }

    private void MoveLassoSelection(Vector displayDelta)
    {
        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return;
        }

        var movedInkCount = HandwritingSurface.MoveSelectedStrokes(displayDelta);
        var movedAnnotationCount = _viewModel?.MoveSelectedAnnotations(displayDelta) ?? 0;

        if (movedInkCount > 0 || movedAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
        }

        UpdateLassoSelectionHandlesVisual();
    }

    private void ScaleLassoSelection(double scaleFactor, Point pivotPoint)
    {
        if (Math.Abs(scaleFactor - 1.0) < 0.001)
        {
            return;
        }

        var scaledInkCount = HandwritingSurface.ScaleSelectedStrokes(scaleFactor, pivotPoint);
        if (scaledInkCount > 0)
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
}
