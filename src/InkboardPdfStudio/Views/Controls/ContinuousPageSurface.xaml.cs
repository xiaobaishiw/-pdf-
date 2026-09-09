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
        Top,
        TopRight,
        Right,
        BottomLeft,
        Bottom,
        BottomRight,
        Left,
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
    private bool _isPlacingComment;
    private bool _commentPlacementMoved;
    private Point _commentPlacementStart;
    private bool _isStylusPlacingComment;
    private bool _stylusCommentPlacementMoved;
    private Point _stylusCommentPlacementStart;
    private StylusDevice? _activeCommentStylusDevice;

    // Shape drawing state
    private bool _isDrawingShape;
    private Point _shapeStart;

    // Lasso state
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private Point _lassoScaleLastPoint;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();

    // Image annotation state
    private bool _isMovingImage;
    private bool _isResizingImage;
    private bool _isRotatingImage;
    private bool _isMouseErasing;
    private bool _isStylusErasing;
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
        ContinuousHandwritingSurface.InkChanged += ContinuousHandwritingSurface_InkChanged;
    }

    private void ContinuousHandwritingSurface_InkChanged(object? sender, EventArgs e)
        => EditorViewModel?.MarkCurrentPageInkEdited();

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
    public bool HasLassoSelection => ContinuousHandwritingSurface.HasSelection || (EditorViewModel?.HasSelectedAnnotations ?? false);
    public bool CommitPendingPredictionStroke()
        => ContinuousHandwritingSurface.CommitPendingPredictionStroke();

    public void FocusWorkspaceForKeyboard()
    {
        Focusable = true;
        Focus();
        Keyboard.Focus(this);
    }

    public void BeginMouseEraser(Point point)
    {
        if (EditorViewModel is null)
        {
            return;
        }

        EditorViewModel.SelectPage((DataContext as ContinuousPageItemViewModel)?.PageNumber ?? EditorViewModel.CurrentPageNumber);
        _isMouseErasing = true;
        ContinuousHandwritingSurface.BeginEraserGesture();
        SurfaceRoot.CaptureMouse();
        ContinuousHandwritingSurface.EraseStrokesAtPoint(point);
    }

    public void ContinueMouseEraser(Point point)
    {
        if (_isMouseErasing && SurfaceRoot.IsMouseCaptured)
        {
            ContinuousHandwritingSurface.EraseStrokesAtPoint(point);
        }
    }

    public void EndMouseEraser()
    {
        if (!_isMouseErasing)
        {
            return;
        }

        _isMouseErasing = false;
        ContinuousHandwritingSurface.EndEraserGesture();
        if (SurfaceRoot.IsMouseCaptured)
        {
            SurfaceRoot.ReleaseMouseCapture();
        }
    }

    public void BeginStylusEraser(Point point)
    {
        if (EditorViewModel is null)
        {
            return;
        }

        EditorViewModel.SelectPage((DataContext as ContinuousPageItemViewModel)?.PageNumber ?? EditorViewModel.CurrentPageNumber);
        _isStylusErasing = true;
        ContinuousHandwritingSurface.BeginStylusEraserGesture(
            point,
            EditorViewModel.GetTemporaryEraserHitDiameter());
    }

    public void ContinueStylusEraser(Point point)
    {
        if (_isStylusErasing)
        {
            ContinuousHandwritingSurface.EraseStrokesAtPoint(point);
        }
    }

    public void EndStylusEraser()
    {
        if (!_isStylusErasing)
        {
            return;
        }

        _isStylusErasing = false;
        ContinuousHandwritingSurface.EndStylusEraserGesture();
    }

    public void SelectContentAt(Point point)
    {
        var toggle = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var annotationHit = EditorViewModel?.SelectAnnotationAt(point, toggle) == true;
        if (annotationHit)
        {
            if (!toggle) ContinuousHandwritingSurface.ClearInkSelection();
        }
        else if (ContinuousHandwritingSurface.SelectStrokeAtPoint(point, toggle))
        {
            if (!toggle) EditorViewModel?.ClearAnnotationSelections();
        }
        else if (!toggle)
        {
            ClearEditableSelection();
        }
        UpdateLassoSelectionHandlesVisual();
        FocusWorkspaceForKeyboard();
    }

    public void ClearEditableSelection()
    {
        ContinuousHandwritingSurface.ClearInkSelection();
        EditorViewModel?.ClearAnnotationSelections();
        ClearLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void ApplySelectionColor(Color color)
    {
        var ink = ContinuousHandwritingSurface.ApplySelectedStrokeColor(color);
        var annotations = EditorViewModel?.ApplySelectedAnnotationStrokeColor(color) ?? 0;
        if (ink > 0 || annotations > 0) UpdateLassoSelectionHandlesVisual();
    }

    public void ApplySelectionThickness(double thickness)
    {
        var ink = ContinuousHandwritingSurface.ApplySelectedStrokeThickness(thickness);
        var annotations = EditorViewModel?.ApplySelectedAnnotationThickness(thickness) ?? 0;
        if (ink > 0 || annotations > 0) UpdateLassoSelectionHandlesVisual();
    }

    public void ApplySelectionFill(Color color)
    {
        if ((EditorViewModel?.ApplySelectedAnnotationFill(color) ?? 0) > 0)
        {
            UpdateLassoSelectionHandlesVisual();
        }
    }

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

    private void SurfaceRoot_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (EditorViewModel?.InputTool != EditorToolKind.Comment || DataContext is not ContinuousPageItemViewModel page)
        {
            return;
        }

        EditorViewModel.SelectPage(page.PageNumber);
        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _isStylusPlacingComment = true;
        _stylusCommentPlacementMoved = false;
        _stylusCommentPlacementStart = ClampPoint(e.GetPosition(SurfaceRoot));
        _activeCommentStylusDevice = e.StylusDevice;
        Stylus.Capture(SurfaceRoot);
        e.Handled = true;
    }

    private void SurfaceRoot_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_isStylusPlacingComment)
        {
            _stylusCommentPlacementMoved |= DistanceSquared(
                _stylusCommentPlacementStart,
                ClampPoint(e.GetPosition(SurfaceRoot))) >= 16;
            e.Handled = true;
            return;
        }

        UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
    }

    private void SurfaceRoot_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (!_isStylusPlacingComment ||
            (_activeCommentStylusDevice is not null && !ReferenceEquals(_activeCommentStylusDevice, e.StylusDevice)))
        {
            return;
        }

        _isStylusPlacingComment = false;
        _activeCommentStylusDevice = null;
        SurfaceRoot.ReleaseStylusCapture();
        if (!_stylusCommentPlacementMoved)
        {
            EditorViewModel?.AddCommentAnnotation(ClampPoint(e.GetPosition(SurfaceRoot)));
        }

        e.Handled = true;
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

        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
        {
            return;
        }

        // Comment tool: place a comment annotation
        if (EditorViewModel.InputTool == EditorToolKind.Comment)
        {
            _isPlacingComment = true;
            _commentPlacementMoved = false;
            _commentPlacementStart = ClampPoint(position);
            CapturePointer(touchDevice);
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

        var isDirectSelectionTool = EditorViewModel.InputTool is EditorToolKind.Select or EditorToolKind.Lasso;
        if (isDirectSelectionTool)
        {
            FocusWorkspaceForKeyboard();
        }

        if (isDirectSelectionTool &&
            IsLassoResizeHandleHit(pointerPos, out var directResizeHandle, out var directResizePivot))
        {
            _isScalingLassoSelection = true;
            _activeLassoResizeHandle = directResizeHandle;
            _lassoScalePivot = directResizePivot;
            _lassoScaleLastPoint = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        if (isDirectSelectionTool &&
            !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
            IsLassoSelectionHit(pointerPos))
        {
            _isMovingLassoSelection = true;
            _lassoMoveStart = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        if (isDirectSelectionTool)
        {
            var toggleSelection = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var annotationHit = EditorViewModel.SelectAnnotationAt(pointerPos, toggleSelection);
            if (annotationHit)
            {
                if (!toggleSelection)
                {
                    ContinuousHandwritingSurface.ClearInkSelection();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (EditorViewModel.IsSelectedAnnotationAt(pointerPos))
                {
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = pointerPos;
                    CapturePointer(touchDevice);
                }
                e.Handled = true;
                return;
            }

            var inkHit = ContinuousHandwritingSurface.SelectStrokeAtPoint(pointerPos, toggleSelection);
            if (inkHit)
            {
                if (!toggleSelection)
                {
                    EditorViewModel.ClearAnnotationSelections();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (ContinuousHandwritingSurface.IsPointOverSelectedStrokes(pointerPos))
                {
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = pointerPos;
                    CapturePointer(touchDevice);
                }
                e.Handled = true;
                return;
            }

            if (!toggleSelection)
            {
                ContinuousHandwritingSurface.ClearInkSelection();
                EditorViewModel.ClearAnnotationSelections();
                ClearLassoSelectionHandlesVisual();
            }
        }

        // Shape tool: begin drawing a shape rectangle
        if (EditorViewModel.InputTool == EditorToolKind.Shape)
        {
            _isDrawingShape = true;
            _shapeStart = ClampPoint(position);
            UpdateShapeDraftVisual(_shapeStart, _shapeStart);
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        // Lasso tool: resize handle, selection move, or new lasso draw
        if (EditorViewModel.InputTool == EditorToolKind.Lasso)
        {
            var lassoPointer = ClampPoint(position);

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
        if (EditorViewModel.InputTool != EditorToolKind.Select || !page.HasNativeText)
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
        if (_isPlacingComment && IsPointerCaptured(touchDevice))
        {
            _commentPlacementMoved |= DistanceSquared(_commentPlacementStart, ClampPoint(position)) >= 16;
            e.Handled = true;
            return;
        }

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
            var (scaleX, scaleY) = CalculateLassoScaleFactors(scalePoint);
            _lassoScaleLastPoint = scalePoint;
            ScaleLassoSelection(scaleX, scaleY, _lassoScalePivot);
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
        if (_isPlacingComment && IsPointerCaptured(touchDevice))
        {
            _isPlacingComment = false;
            ReleasePointer(touchDevice);
            if (!_commentPlacementMoved)
            {
                EditorViewModel?.AddCommentAnnotation(ClampPoint(position));
            }

            e.Handled = true;
            return;
        }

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
            _lassoScaleLastPoint = default;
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
        UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
        if (EditorViewModel is null ||
            DataContext is not ContinuousPageItemViewModel page ||
            !page.HasNativeText ||
            EditorViewModel.InputTool != EditorToolKind.Select)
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
        CommentHoverPreview.Visibility = Visibility.Collapsed;
    }

    private async void SurfaceRoot_MouseMove(object sender, MouseEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
        if (_isSelecting || _isDrawingShape || _isDrawingLasso || _isMovingImage || _isResizingImage || _isRotatingImage)
        {
            return;
        }

        await UpdateSelectableTextCursorAsync(e.GetPosition(SurfaceRoot));
    }

    private void UpdateCommentHoverPreview(Point position)
    {
        if (EditorViewModel?.InputTool != EditorToolKind.Comment || SurfaceRoot.ActualWidth <= 0 || SurfaceRoot.ActualHeight <= 0)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
            return;
        }

        var point = ClampPoint(position);
        Canvas.SetLeft(CommentHoverPreview, point.X - 14);
        Canvas.SetTop(CommentHoverPreview, point.Y - 14);
        CommentHoverPreview.Visibility = Visibility.Visible;
    }

    private async Task UpdateSelectableTextCursorAsync(Point position)
    {
        if (EditorViewModel is null ||
            DataContext is not ContinuousPageItemViewModel page ||
            !page.HasNativeText ||
            EditorViewModel.InputTool != EditorToolKind.Select)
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
        _lassoScaleLastPoint = default;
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
        var annotationBounds = EditorViewModel?.GetSelectedAnnotationBounds() ?? Rect.Empty;
        if (!annotationBounds.IsEmpty)
        {
            bounds = bounds.IsEmpty ? annotationBounds : Rect.Union(bounds, annotationBounds);
        }

        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        EditorViewModel?.SetEditableSelectionState(HasLassoSelection);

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
        EditorViewModel?.SetEditableSelectionState(false);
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
        var annotationBounds = EditorViewModel?.GetSelectedAnnotationBounds() ?? Rect.Empty;
        if (!annotationBounds.IsEmpty)
        {
            bounds = bounds.IsEmpty ? annotationBounds : Rect.Union(bounds, annotationBounds);
        }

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

        var scaledInkCount = ContinuousHandwritingSurface.ScaleSelectedStrokes(scaleX, scaleY, pivotPoint);
        var scaledAnnotationCount = EditorViewModel?.ScaleSelectedAnnotations(scaleX, scaleY, pivotPoint) ?? 0;
        if (scaledInkCount > 0 || scaledAnnotationCount > 0)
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
