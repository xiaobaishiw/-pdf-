using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.ViewModels;
using System.Threading;

namespace InkboardPdfStudio.Views.Controls;

public partial class ContinuousPageSurface : UserControl
{
    private enum LassoResizeHandleKind
    {
        None,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    public static readonly DependencyProperty EditorViewModelProperty =
        DependencyProperty.Register(
            nameof(EditorViewModel),
            typeof(EditorViewModel),
            typeof(ContinuousPageSurface),
            new PropertyMetadata(null));

    public static readonly DependencyProperty SelectionHighlightsProperty =
        DependencyProperty.Register(
            nameof(SelectionHighlights),
            typeof(ObservableCollection<Rect>),
            typeof(ContinuousPageSurface),
            new PropertyMetadata(new ObservableCollection<Rect>()));

    // Text selection state
    private bool _isSelecting;
    private Point _selectionStart;

    // Shape drawing state
    private bool _isDrawingShape;
    private Point _shapeStart;

    // Lasso state
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private double _lassoScaleLastDistance;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();

    // Image annotation state
    private bool _isMovingImage;
    private bool _isResizingImage;
    private bool _isRotatingImage;
    private string _activeImageResizeHandle = string.Empty;
    private Point _imageInteractionStart;

    // Touch / pointer capture
    private TouchDevice? _activeTouchDevice;

    // Cursor probing
    private CancellationTokenSource? _cursorProbeCancellationSource;
    private Point _lastProbePoint = new(double.NaN, double.NaN);

    public ContinuousPageSurface()
    {
        InitializeComponent();
    }

    public EditorViewModel? EditorViewModel
    {
        get => (EditorViewModel?)GetValue(EditorViewModelProperty);
        set => SetValue(EditorViewModelProperty, value);
    }

    public ObservableCollection<Rect> SelectionHighlights
    {
        get => (ObservableCollection<Rect>)GetValue(SelectionHighlightsProperty);
        set => SetValue(SelectionHighlightsProperty, value);
    }

    public HandwritingLayer HandwritingLayerControl => ContinuousHandwritingSurface;

    // ================================================================
    // Mouse handlers (delegate to unified pointer methods)
    // ================================================================

    private void SurfaceRoot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        HandlePointerDownAsync(e.GetPosition(SurfaceRoot), null, e);
    }

    private void SurfaceRoot_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        HandlePointerMove(e.GetPosition(SurfaceRoot), null, e);
    }

    private void SurfaceRoot_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        HandlePointerUpAsync(e.GetPosition(SurfaceRoot), null, e);
    }

    // ================================================================
    // Touch handlers (delegate to unified pointer methods)
    // ================================================================

    private void SurfaceRoot_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        HandlePointerDownAsync(e.GetTouchPoint(SurfaceRoot).Position, e.TouchDevice, e);
    }

    private void SurfaceRoot_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        HandlePointerMove(e.GetTouchPoint(SurfaceRoot).Position, e.TouchDevice, e);
    }

    private void SurfaceRoot_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        HandlePointerUpAsync(e.GetTouchPoint(SurfaceRoot).Position, e.TouchDevice, e);
    }

    // ================================================================
    // Unified pointer handling
    // ================================================================

    private async void HandlePointerDownAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        if (EditorViewModel is null || DataContext is not ContinuousPageItemViewModel page)
        {
            return;
        }

        // Ensure this page is the current page for annotation operations
        EditorViewModel.SelectPage(page.PageNumber);

        // Comment tool: place a comment annotation
        if (EditorViewModel.SelectedTool == EditorToolKind.Comment)
        {
            if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
            {
                return;
            }

            EditorViewModel.AddCommentAnnotation(ClampPoint(position));
            e.Handled = true;
            return;
        }

        if (SurfaceRoot.ActualWidth <= 0 || SurfaceRoot.ActualHeight <= 0)
        {
            return;
        }

        // Image annotation interaction — works regardless of active tool
        var pointerPos = ClampPoint(position);
        var imageHandle = FindImageHandleHit(e.OriginalSource as DependencyObject);
        if (imageHandle == "RotateHandle")
        {
            EditorViewModel.ClearAnnotationSelections();
            EditorViewModel.PushImageUndoState("Transform");
            _isRotatingImage = true;
            _imageInteractionStart = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        if (imageHandle is "ResizeTL" or "ResizeTR" or "ResizeBL" or "ResizeBR")
        {
            EditorViewModel.PushImageUndoState("Transform");
            _isResizingImage = true;
            _activeImageResizeHandle = imageHandle;
            _imageInteractionStart = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        var hitImage = EditorViewModel.FindImageAtPoint(pointerPos);
        if (hitImage is not null)
        {
            EditorViewModel.SelectImageAnnotation(hitImage);
            EditorViewModel.PushImageUndoState("Transform");
            _isMovingImage = true;
            _imageInteractionStart = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Shape tool: begin drawing a shape rectangle
        if (EditorViewModel.SelectedTool == EditorToolKind.Shape)
        {
            _isDrawingShape = true;
            _shapeStart = ClampPoint(position);
            UpdateShapeDraftVisual(_shapeStart, _shapeStart);
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Lasso tool: resize handle, selection move, or new lasso draw
        if (EditorViewModel.SelectedTool == EditorToolKind.Lasso)
        {
            var lassoPointer = ClampPoint(position);

            if (IsLassoResizeHandleHit(lassoPointer, out var resizeHandle, out var resizePivot))
            {
                _isScalingLassoSelection = true;
                _activeLassoResizeHandle = resizeHandle;
                _lassoScalePivot = resizePivot;
                _lassoScaleLastDistance = Math.Max(0.001, DistanceBetweenPoints(_lassoScalePivot, lassoPointer));
                CapturePointer(touchDevice);
                e.Handled = true;
                return;
            }

            if (IsLassoSelectionHit(lassoPointer))
            {
                _isMovingLassoSelection = true;
                _lassoMoveStart = lassoPointer;
                CapturePointer(touchDevice);
                e.Handled = true;
                return;
            }

            _isDrawingLasso = true;
            _lassoPoints.Clear();
            ContinuousHandwritingSurface.ClearInkSelection();
            EditorViewModel.ClearAnnotationSelections();
            _lassoPoints.Add(lassoPointer);
            UpdateLassoDraftVisual();
            UpdateOverlayHitTesting();
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Select tool:
        // - mouse: keep current desktop-like behavior
        // - touch: only intercept when the touch point actually lands on native text;
        //   otherwise let the parent ScrollViewer handle panning
        if (EditorViewModel.SelectedTool != EditorToolKind.Select || !page.HasNativeText)
        {
            return;
        }

        if (touchDevice is not null)
        {
            try
            {
                var probeBounds = new Rect(pointerPos.X - 8, pointerPos.Y - 8, 16, 16);
                var hasTextAtTouchPoint = await EditorViewModel.HasTextAtOnPageAsync(
                    page.PageNumber,
                    probeBounds,
                    new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight));

                if (!hasTextAtTouchPoint)
                {
                    return;
                }
            }
            catch
            {
                return;
            }
        }

        _isSelecting = true;
        _selectionStart = pointerPos;
        CapturePointer(touchDevice);
        page.SelectionHighlights.Clear();
        e.Handled = true;
    }

    private void HandlePointerMove(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        // Moving image annotation
        if (_isMovingImage && IsPointerCaptured(touchDevice))
        {
            var movePoint = ClampPoint(position);
            var displayDelta = movePoint - _imageInteractionStart;
            EditorViewModel?.MoveSelectedAnnotations(displayDelta);
            _imageInteractionStart = movePoint;
            e.Handled = true;
            return;
        }

        // Resizing image annotation
        if (_isResizingImage && IsPointerCaptured(touchDevice))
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
            EditorViewModel?.ResizeSelectedImageAnnotations(dL, dT, dR, dB);
            _imageInteractionStart = resizePoint;
            e.Handled = true;
            return;
        }

        // Rotating image annotation
        if (_isRotatingImage && IsPointerCaptured(touchDevice))
        {
            var rotatePoint = ClampPoint(position);
            var deltaAngle = (rotatePoint.X - _imageInteractionStart.X) * 0.5;
            if (Math.Abs(deltaAngle) >= 1)
            {
                EditorViewModel?.RotateSelectedImageAnnotations(deltaAngle);
                _imageInteractionStart = rotatePoint;
            }
            e.Handled = true;
            return;
        }

        // Moving lasso selection
        if (_isMovingLassoSelection && IsPointerCaptured(touchDevice))
        {
            var lassoCurrentPoint = ClampPoint(position);
            var displayDelta = lassoCurrentPoint - _lassoMoveStart;
            MoveLassoSelection(displayDelta);
            _lassoMoveStart = lassoCurrentPoint;
            e.Handled = true;
            return;
        }

        // Scaling lasso selection
        if (_isScalingLassoSelection && IsPointerCaptured(touchDevice))
        {
            var scalePoint = ClampPoint(position);
            var currentDistance = Math.Max(0.001, DistanceBetweenPoints(_lassoScalePivot, scalePoint));
            var scaleFactor = currentDistance / Math.Max(0.001, _lassoScaleLastDistance);
            _lassoScaleLastDistance = currentDistance;
            ScaleLassoSelection(scaleFactor, _lassoScalePivot);
            e.Handled = true;
            return;
        }

        // Drawing shape
        if (_isDrawingShape && IsPointerCaptured(touchDevice))
        {
            var shapeCurrentPoint = ClampPoint(position);
            UpdateShapeDraftVisual(_shapeStart, shapeCurrentPoint);
            e.Handled = true;
            return;
        }

        // Drawing lasso
        if (_isDrawingLasso && IsPointerCaptured(touchDevice))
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

        // Text selection
        if (!_isSelecting || !IsPointerCaptured(touchDevice))
        {
            return;
        }

        var currentPoint = ClampPoint(position);
        var rect = NormalizeRect(new Rect(_selectionStart, currentPoint));

        if (DataContext is ContinuousPageItemViewModel page)
        {
            page.SelectionHighlights.Clear();
            if (rect.Width > 1 && rect.Height > 1)
            {
                page.SelectionHighlights.Add(rect);
            }
        }

        e.Handled = true;
    }

    private async void HandlePointerUpAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        // Moving image: done
        if (_isMovingImage && IsPointerCaptured(touchDevice))
        {
            _isMovingImage = false;
            _imageInteractionStart = default;
            ReleasePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Resizing image: done
        if (_isResizingImage && IsPointerCaptured(touchDevice))
        {
            _isResizingImage = false;
            _activeImageResizeHandle = string.Empty;
            _imageInteractionStart = default;
            ReleasePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Rotating image: done
        if (_isRotatingImage && IsPointerCaptured(touchDevice))
        {
            _isRotatingImage = false;
            _imageInteractionStart = default;
            ReleasePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Scaling lasso: done
        if (_isScalingLassoSelection && IsPointerCaptured(touchDevice))
        {
            _isScalingLassoSelection = false;
            _lassoScalePivot = default;
            _lassoScaleLastDistance = 0;
            _activeLassoResizeHandle = LassoResizeHandleKind.None;
            ReleasePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Moving lasso: done
        if (_isMovingLassoSelection && IsPointerCaptured(touchDevice))
        {
            _isMovingLassoSelection = false;
            _lassoMoveStart = default;
            ReleasePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Drawing shape: finalize
        if (_isDrawingShape && IsPointerCaptured(touchDevice))
        {
            _isDrawingShape = false;
            ReleasePointer(touchDevice);

            var shapeEndPoint = ClampPoint(position);
            var shapeBounds = CreateSelectionRect(_shapeStart, shapeEndPoint);

            if (shapeBounds.Width < 2 || shapeBounds.Height < 2)
            {
                ClearShapeDraftVisual();
                return;
            }

            e.Handled = true;
            EditorViewModel?.AddShapeAnnotation(shapeBounds);
            ClearShapeDraftVisual();
            return;
        }

        // Drawing lasso: finalize
        if (_isDrawingLasso && IsPointerCaptured(touchDevice))
        {
            _isDrawingLasso = false;
            ReleasePointer(touchDevice);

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
            ContinuousHandwritingSurface.SelectStrokesInsideLasso(completedLasso);
            EditorViewModel?.ApplyLassoSelection(completedLasso);
            ClearLassoDraftVisual();
            UpdateLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        // Text selection: finalize
        if (!_isSelecting || !IsPointerCaptured(touchDevice))
        {
            return;
        }

        _isSelecting = false;
        ReleasePointer(touchDevice);

        if (EditorViewModel is null || DataContext is not ContinuousPageItemViewModel page)
        {
            if (DataContext is ContinuousPageItemViewModel fallbackPage)
            {
                fallbackPage.SelectionHighlights.Clear();
            }
            return;
        }

        var current = ClampPoint(position);
        var rect = NormalizeRect(new Rect(_selectionStart, current));
        if (rect.Width <= 1 || rect.Height <= 1)
        {
            page.SelectionHighlights.Clear();
            return;
        }

        await EditorViewModel.SelectTextOnPageAsync(page.PageNumber, rect, new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight));
        e.Handled = true;
    }

    // ================================================================
    // Pointer capture helpers
    // ================================================================

    private void CapturePointer(TouchDevice? touchDevice)
    {
        if (touchDevice is not null)
        {
            _activeTouchDevice = touchDevice;
            SurfaceRoot.CaptureTouch(touchDevice);
        }
        else
        {
            SurfaceRoot.CaptureMouse();
        }
    }

    private void ReleasePointer(TouchDevice? touchDevice)
    {
        if (touchDevice is not null)
        {
            _activeTouchDevice = null;
            SurfaceRoot.ReleaseTouchCapture(touchDevice);
        }
        else
        {
            SurfaceRoot.ReleaseMouseCapture();
        }
    }

    private bool IsPointerCaptured(TouchDevice? touchDevice)
    {
        if (touchDevice is not null)
        {
            return touchDevice == _activeTouchDevice;
        }

        return SurfaceRoot.IsMouseCaptured;
    }

    // ================================================================
    // Cursor probing (mouse hover for IBeam cursor)
    // ================================================================

    private async void SurfaceRoot_MouseEnter(object sender, MouseEventArgs e)
    {
        if (EditorViewModel is null ||
            DataContext is not ContinuousPageItemViewModel page ||
            !page.HasNativeText ||
            EditorViewModel.SelectedTool != EditorToolKind.Select)
        {
            SurfaceRoot.Cursor = Cursors.Arrow;
            return;
        }

        await UpdateSelectableTextCursorAsync(e.GetPosition(SurfaceRoot));
    }

    private void SurfaceRoot_MouseLeave(object sender, MouseEventArgs e)
    {
        CancelCursorProbe();
        SurfaceRoot.Cursor = Cursors.Arrow;
    }

    private async void SurfaceRoot_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isSelecting || _isDrawingShape || _isDrawingLasso || _isMovingImage || _isResizingImage || _isRotatingImage)
        {
            return;
        }

        await UpdateSelectableTextCursorAsync(e.GetPosition(SurfaceRoot));
    }

    private async Task UpdateSelectableTextCursorAsync(Point position)
    {
        if (EditorViewModel is null ||
            DataContext is not ContinuousPageItemViewModel page ||
            !page.HasNativeText ||
            EditorViewModel.SelectedTool != EditorToolKind.Select)
        {
            SurfaceRoot.Cursor = Cursors.Arrow;
            return;
        }

        if (!double.IsNaN(_lastProbePoint.X) &&
            DistanceSquared(_lastProbePoint, position) < 9)
        {
            return;
        }

        _lastProbePoint = position;
        CancelCursorProbe();

        var cancellationSource = new CancellationTokenSource();
        _cursorProbeCancellationSource = cancellationSource;

        try
        {
            var probeBounds = new Rect(position.X - 2, position.Y - 2, 4, 4);
            var hasText = await EditorViewModel.HasTextAtOnPageAsync(page.PageNumber, probeBounds, new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight));
            if (cancellationSource.IsCancellationRequested)
            {
                return;
            }

            SurfaceRoot.Cursor = hasText ? Cursors.IBeam : Cursors.Arrow;
        }
        catch
        {
            if (!cancellationSource.IsCancellationRequested)
            {
                SurfaceRoot.Cursor = Cursors.Arrow;
            }
        }
    }

    private void CancelCursorProbe()
    {
        try
        {
            _cursorProbeCancellationSource?.Cancel();
        }
        catch
        {
        }
        finally
        {
            _cursorProbeCancellationSource?.Dispose();
            _cursorProbeCancellationSource = null;
        }
    }

    // ================================================================
    // Shape draft visual
    // ================================================================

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

    private void ClearShapeDraftVisual()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearShapeDraftVisual);
            return;
        }

        _isDrawingShape = false;
        _shapeStart = default;
        ShapeDraft.Visibility = Visibility.Collapsed;
        ShapeDraft.Width = 0;
        ShapeDraft.Height = 0;
        Canvas.SetLeft(ShapeDraft, 0);
        Canvas.SetTop(ShapeDraft, 0);
    }

    // ================================================================
    // Lasso draft visual
    // ================================================================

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
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    // ================================================================
    // Lasso selection handles
    // ================================================================

    private void UpdateLassoSelectionHandlesVisual()
    {
        var bounds = ContinuousHandwritingSurface.GetSelectedStrokesDisplayBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        const double halfHandleSize = 12;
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

    // ================================================================
    // Lasso hit testing
    // ================================================================

    private bool IsLassoSelectionHit(Point point)
        => ContinuousHandwritingSurface.IsPointOverSelectedStrokes(point) ||
           (EditorViewModel?.IsSelectedAnnotationAt(point) ?? false);

    private bool IsLassoResizeHandleHit(Point point, out LassoResizeHandleKind handleKind, out Point pivotPoint)
    {
        handleKind = LassoResizeHandleKind.None;
        pivotPoint = default;

        var bounds = ContinuousHandwritingSurface.GetSelectedStrokesDisplayBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            return false;
        }

        const double hitRadius = 20;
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

    // ================================================================
    // Lasso move / scale
    // ================================================================

    private void MoveLassoSelection(Vector displayDelta)
    {
        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return;
        }

        var movedInkCount = ContinuousHandwritingSurface.MoveSelectedStrokes(displayDelta);
        var movedAnnotationCount = EditorViewModel?.MoveSelectedAnnotations(displayDelta) ?? 0;

        if (movedInkCount > 0 || movedAnnotationCount > 0)
        {
            EditorViewModel?.MarkCurrentPageInkEdited();
        }

        UpdateLassoSelectionHandlesVisual();
    }

    private void ScaleLassoSelection(double scaleFactor, Point pivotPoint)
    {
        if (Math.Abs(scaleFactor - 1.0) < 0.001)
        {
            return;
        }

        var scaledInkCount = ContinuousHandwritingSurface.ScaleSelectedStrokes(scaleFactor, pivotPoint);
        if (scaledInkCount > 0)
        {
            EditorViewModel?.MarkCurrentPageInkEdited();
            UpdateLassoSelectionHandlesVisual();
        }
    }

    // ================================================================
    // Overlay hit testing
    // ================================================================

    private void UpdateOverlayHitTesting()
    {
        var isLassoTool = EditorViewModel?.SelectedTool == EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isLassoTool;
    }

    // ================================================================
    // Image annotation hit testing
    // ================================================================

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

    // ================================================================
    // Comment annotation hit testing
    // ================================================================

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

    // ================================================================
    // Geometry helpers
    // ================================================================

    private Point ClampPoint(Point point)
    {
        var maxX = Math.Max(0, SurfaceRoot.ActualWidth);
        var maxY = Math.Max(0, SurfaceRoot.ActualHeight);

        return new Point(
            Math.Clamp(point.X, 0, maxX),
            Math.Clamp(point.Y, 0, maxY));
    }

    private static Rect CreateSelectionRect(Point startPoint, Point endPoint)
    {
        var left = Math.Min(startPoint.X, endPoint.X);
        var top = Math.Min(startPoint.Y, endPoint.Y);
        var right = Math.Max(startPoint.X, endPoint.X);
        var bottom = Math.Max(startPoint.Y, endPoint.Y);

        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static double DistanceBetweenPoints(Point left, Point right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private static double DistanceSquared(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return (dx * dx) + (dy * dy);
    }

    private static Rect NormalizeRect(Rect rect)
    {
        var x = rect.Width < 0 ? rect.X + rect.Width : rect.X;
        var y = rect.Height < 0 ? rect.Y + rect.Height : rect.Y;
        var width = Math.Abs(rect.Width);
        var height = Math.Abs(rect.Height);
        return new Rect(x, y, width, height);
    }
}
