using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class WhiteboardWorkspace : UserControl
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
    private bool _isRestoringViewport;
    private bool _viewportRestorePending;
    private int _viewportRestoreVersion;
    private bool _firstStylusViewportStabilizationPending = true;
    private bool _isStylusStrokeActive;
    private bool _isStylusPlacingComment;
    private bool _stylusCommentPlacementMoved;
    private Point _stylusCommentPlacementStart;
    private StylusDevice? _activeCommentStylusDevice;
    private bool _isPlacingComment;
    private bool _commentPlacementMoved;
    private Point _commentPlacementStart;
    private bool _isPanning;
    private bool _isMouseErasing;
    private bool _isStylusErasing;
    private Point _panStart;
    private double _panStartX;
    private double _panStartY;
    private MouseButton _panButton;
    private bool _isDrawingShape;
    private Point _shapeStart;
    private TouchDevice? _shapeTouchDevice;
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private Point _lassoScaleLastPoint;
    private LassoResizeHandleKind _activeLassoResizeHandle;
    private readonly List<Point> _lassoPoints = new();
    private readonly Stack<HandwritingDocumentState> _lassoUndoStack = new();
    private readonly Stack<HandwritingDocumentState> _lassoRedoStack = new();
    private bool _isApplyingLassoMutation;
    private bool _lassoMutationUndoActive;
    private bool _isPointerZooming;
    private readonly Func<WhiteboardViewportSnapshot?> _viewportSnapshotProvider;
    private readonly Func<bool> _pendingInkCommitProvider;

    public WhiteboardWorkspace()
    {
        _viewportSnapshotProvider = CaptureCurrentViewportSnapshot;
        _pendingInkCommitProvider = CommitPendingInkStroke;
        InitializeComponent();
        InkLayer.InkChanged += InkLayer_InkChanged;
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => InitializeCanvasAndRestoreViewport();
        SizeChanged += (_, _) => InitializeCanvasAndRestoreViewport();
    }

    private void InkLayer_InkChanged(object? sender, EventArgs e)
    {
        if (!_isApplyingLassoMutation)
        {
            _lassoUndoStack.Clear();
            _lassoRedoStack.Clear();
        }

        _viewModel?.MarkCurrentPageInkEdited();
        GrowCanvasAndKeepViewportStable();
        if (_viewModel?.SelectedTool == EditorToolKind.Lasso)
        {
            UpdateLassoSelectionHandlesVisual();
        }
    }

    public bool CanUndo => InkLayer.CanUndo || _lassoUndoStack.Count > 0;
    public bool CanRedo => InkLayer.CanRedo || _lassoRedoStack.Count > 0;
    public void Undo()
    {
        if (_viewModel is not null && _lassoUndoStack.Count > 0)
        {
            _lassoRedoStack.Push(_viewModel.CaptureCurrentHandwritingDocumentState());
            _viewModel.RestoreHandwritingDocumentState(_lassoUndoStack.Pop());
            InkLayer.ClearInkSelection();
            _viewModel.ClearAnnotationSelections();
            ClearLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        InkLayer.Undo();
        _viewModel?.MarkCurrentPageInkEdited();
    }

    public void Redo()
    {
        if (_viewModel is not null && _lassoRedoStack.Count > 0)
        {
            _lassoUndoStack.Push(_viewModel.CaptureCurrentHandwritingDocumentState());
            _viewModel.RestoreHandwritingDocumentState(_lassoRedoStack.Pop());
            InkLayer.ClearInkSelection();
            _viewModel.ClearAnnotationSelections();
            ClearLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        InkLayer.Redo();
        _viewModel?.MarkCurrentPageInkEdited();
    }

    public bool CanDeleteSelection => HasLassoSelection;
    public bool HasLassoSelection => InkLayer.HasSelection || (_viewModel?.HasSelectedAnnotations ?? false);

    public void FocusWorkspaceForKeyboard()
    {
        Focusable = true;
        Focus();
        Keyboard.Focus(this);
    }

    public void BeginMouseEraser(Point point)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument != true)
        {
            return;
        }

        point = TranslatePoint(point, World);
        _isMouseErasing = true;
        InkLayer.BeginEraserGesture();
        World.CaptureMouse();
        InkLayer.EraseStrokesAtPoint(point);
    }

    public void ContinueMouseEraser(Point point)
    {
        if (_isMouseErasing && World.IsMouseCaptured)
        {
            InkLayer.EraseStrokesAtPoint(TranslatePoint(point, World));
        }
    }

    public void EndMouseEraser()
    {
        if (!_isMouseErasing)
        {
            return;
        }

        _isMouseErasing = false;
        InkLayer.EndEraserGesture();
        if (World.IsMouseCaptured)
        {
            World.ReleaseMouseCapture();
        }
    }

    public void BeginStylusEraser(Point point)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument != true)
        {
            return;
        }

        _isStylusErasing = true;
        InkLayer.BeginStylusEraserGesture(
            TranslatePoint(point, World),
            _viewModel.GetTemporaryEraserHitDiameter());
    }

    public void ContinueStylusEraser(Point point)
    {
        if (_isStylusErasing)
        {
            InkLayer.EraseStrokesAtPoint(TranslatePoint(point, World));
        }
    }

    public void EndStylusEraser()
    {
        if (!_isStylusErasing)
        {
            return;
        }

        _isStylusErasing = false;
        InkLayer.EndStylusEraserGesture();
    }

    public void SelectContentAt(Point point)
    {
        point = TranslatePoint(point, World);
        var toggle = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var annotationHit = _viewModel?.SelectAnnotationAt(point, toggle) == true;
        if (annotationHit)
        {
            if (!toggle) InkLayer.ClearInkSelection();
        }
        else if (InkLayer.SelectStrokeAtPoint(point, toggle))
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

    public void DeleteSelection()
    {
        if (!HasLassoSelection || _viewModel is null)
        {
            return;
        }

        if (_viewModel.CurrentPageCommentAnnotations.Any(comment => comment.IsSelected))
        {
            _viewModel.DeleteSelectedAnnotations();
            return;
        }

        BeginLassoMutationUndo();
        _isApplyingLassoMutation = true;
        try
        {
            var deletedInkCount = InkLayer.DeleteSelectedStrokes(recordHistory: false);
            var deletedAnnotationCount = _viewModel.DeleteSelectedAnnotations();
            if (deletedInkCount == 0 && deletedAnnotationCount == 0)
            {
                RemoveLastLassoMutationUndo();
                return;
            }

            InkLayer.ClearInkSelection();
            _viewModel.ClearAnnotationSelections();
            _viewModel.MarkCurrentPageInkEdited();
            ClearLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            FinishLassoMutationUndo();
        }
        finally
        {
            _isApplyingLassoMutation = false;
        }
    }

    public void NudgeSelection(double deltaX, double deltaY)
    {
        if (!HasLassoSelection || _viewModel is null)
        {
            return;
        }

        BeginLassoMutationUndo();
        MoveLassoSelection(new Vector(deltaX, deltaY));
        FinishLassoMutationUndo();
    }

    public void ScaleSelection(double scaleFactor)
    {
        if (!HasLassoSelection || scaleFactor <= 0 || _viewModel is null)
        {
            return;
        }

        var bounds = GetSelectedContentBounds();
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        BeginLassoMutationUndo();
        ScaleLassoSelection(scaleFactor, new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
        FinishLassoMutationUndo();
    }

    public void SelectAllEditableContent()
    {
        InkLayer.SelectAllStrokes();
        _viewModel?.SelectAllAnnotations();
        UpdateLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void ClearEditableSelection()
    {
        InkLayer.ClearInkSelection();
        _viewModel?.ClearAnnotationSelections();
        ClearLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void ApplySelectionColor(Color color)
    {
        var ink = InkLayer.ApplySelectedStrokeColor(color);
        var annotations = _viewModel?.ApplySelectedAnnotationStrokeColor(color) ?? 0;
        if (ink > 0 || annotations > 0) UpdateLassoSelectionHandlesVisual();
    }

    public void ApplySelectionThickness(double thickness)
    {
        var ink = InkLayer.ApplySelectedStrokeThickness(thickness);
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

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModelOnPropertyChanged;
            if (ReferenceEquals(_viewModel.WhiteboardViewportSnapshotProvider, _viewportSnapshotProvider))
            {
                _viewModel.WhiteboardViewportSnapshotProvider = null;
            }
            if (ReferenceEquals(_viewModel.PendingInkCommitProvider, _pendingInkCommitProvider))
            {
                _viewModel.PendingInkCommitProvider = null;
            }
        }
        _viewModel = e.NewValue as EditorViewModel;
        _firstStylusViewportStabilizationPending = true;
        _isStylusStrokeActive = false;
        _lassoUndoStack.Clear();
        _lassoRedoStack.Clear();
        ClearLassoDraftVisual();
        ClearLassoSelectionHandlesVisual();
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += ViewModelOnPropertyChanged;
            _viewModel.WhiteboardViewportSnapshotProvider = _viewportSnapshotProvider;
            UpdatePendingInkCommitProvider();
        }
        _viewportRestoreVersion++;
        _viewportRestorePending = false;
        _isRestoringViewport = false;
        InitializeCanvasAndRestoreViewport();
        Dispatcher.BeginInvoke(InitializeCanvasAndRestoreViewport);
    }

    private WhiteboardViewportSnapshot? CaptureCurrentViewportSnapshot()
    {
        if (_viewModel?.IsWhiteboardDocument != true ||
            Viewport.ViewportWidth <= 0 || Viewport.ViewportHeight <= 0)
        {
            return null;
        }

        var zoom = Math.Max(0.1, _viewModel.WhiteboardZoom);
        var center = GetViewportWorldCenter();
        return new WhiteboardViewportSnapshot(
            zoom,
            center.X,
            center.Y,
            WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion);
    }

    private bool CommitPendingInkStroke()
        => InkLayer.CommitPendingPredictionStroke();

    private void UpdatePendingInkCommitProvider()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (!_viewModel.IsWhiteboardDocument)
        {
            if (ReferenceEquals(_viewModel.PendingInkCommitProvider, _pendingInkCommitProvider))
            {
                _viewModel.PendingInkCommitProvider = null;
            }

            return;
        }

        _viewModel.PendingInkCommitProvider = _pendingInkCommitProvider;
    }

    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorViewModel.SelectedTool)
            or nameof(EditorViewModel.IsTemporarySelectionActive))
        {
            UpdateLassoLayerHitTesting();
        }

        if (e.PropertyName is nameof(EditorViewModel.CurrentPageInkStrokes)
            or nameof(EditorViewModel.CurrentPageCommentAnnotations)
            or nameof(EditorViewModel.CurrentPageShapeAnnotations)
            or nameof(EditorViewModel.CurrentPageImageAnnotations))
        {
            Dispatcher.BeginInvoke(UpdateLassoSelectionHandlesVisual);
        }

        if (e.PropertyName == nameof(EditorViewModel.IsWhiteboardDocument))
        {
            UpdatePendingInkCommitProvider();
        }

        if (e.PropertyName is nameof(EditorViewModel.DocumentPath)
            or nameof(EditorViewModel.IsWhiteboardDocument)
            or nameof(EditorViewModel.IsInitialWhiteboardViewportPending)
            or nameof(EditorViewModel.WhiteboardCanvasWidth)
            or nameof(EditorViewModel.WhiteboardCanvasHeight))
        {
            _firstStylusViewportStabilizationPending = true;
            if (_isRestoringViewport)
            {
                return;
            }

            InitializeCanvasAndRestoreViewport();
            Dispatcher.BeginInvoke(InitializeCanvasAndRestoreViewport);
            return;
        }

        if (e.PropertyName == nameof(EditorViewModel.WhiteboardZoom) && _isPointerZooming)
        {
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.WhiteboardZoom)
            or nameof(EditorViewModel.WhiteboardCenterX)
            or nameof(EditorViewModel.WhiteboardCenterY))
        {
            Dispatcher.BeginInvoke(RestoreViewport);
        }
    }

    private void RestoreViewport()
    {
        if (_isRestoringViewport || _viewportRestorePending || _viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        var viewportSize = GetViewportDisplaySize();
        if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
        {
            return;
        }

        var viewModel = _viewModel;
        var restoreVersion = ++_viewportRestoreVersion;
        _viewportRestorePending = true;
        _isRestoringViewport = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (restoreVersion != _viewportRestoreVersion ||
                !ReferenceEquals(viewModel, _viewModel) || viewModel.IsWhiteboardDocument != true)
            {
                if (restoreVersion == _viewportRestoreVersion)
                {
                    _viewportRestorePending = false;
                    _isRestoringViewport = false;
                }
                return;
            }

            try
            {
                Viewport.UpdateLayout();
                var center = new Point(viewModel.WhiteboardCenterX, viewModel.WhiteboardCenterY);
                viewportSize = GetViewportDisplaySize();
                if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
                {
                    return;
                }

                ScrollWorldPointToViewportPoint(
                    center,
                    new Point(viewportSize.Width / 2, viewportSize.Height / 2));
            }
            finally
            {
                _viewportRestorePending = false;
                _isRestoringViewport = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void Viewport_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_isRestoringViewport || _viewportRestorePending || _isStylusStrokeActive || _viewModel?.IsWhiteboardDocument != true) return;
        var zoom = Math.Max(0.1, _viewModel.WhiteboardZoom);
        var center = GetViewportWorldCenter();
        var viewportWorldSize = GetViewportWorldSize();
        var constrainedCenter = _viewModel.ConstrainWhiteboardViewportCenter(center, viewportWorldSize);
        if (Math.Abs(constrainedCenter.X - center.X) > 0.01 || Math.Abs(constrainedCenter.Y - center.Y) > 0.01)
        {
            var viewModel = _viewModel;
            _isRestoringViewport = true;
            var restoreVersion = ++_viewportRestoreVersion;
            _viewportRestorePending = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (restoreVersion != _viewportRestoreVersion || !ReferenceEquals(viewModel, _viewModel))
                {
                    if (restoreVersion == _viewportRestoreVersion)
                    {
                        _viewportRestorePending = false;
                        _isRestoringViewport = false;
                    }
                    return;
                }

                try
                {
                    Viewport.UpdateLayout();
                    ScrollWorldPointToViewportPoint(
                        constrainedCenter,
                        new Point(Viewport.ViewportWidth / 2, Viewport.ViewportHeight / 2));
                }
                finally
                {
                    _viewportRestorePending = false;
                    _isRestoringViewport = false;
                }
            }, System.Windows.Threading.DispatcherPriority.Render);
        }
        center = constrainedCenter;
        _viewModel.SetWhiteboardViewport(zoom, center.X, center.Y, notifyViewportPosition: false);
    }

    private void InitializeCanvasAndRestoreViewport()
    {
        if (_isRestoringViewport)
        {
            return;
        }

        UpdateLassoLayerHitTesting();
        if (_viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        if ((_firstStylusViewportStabilizationPending || _viewModel.IsInitialWhiteboardViewportPending) &&
            TryRestoreInitialViewportImmediately())
        {
            return;
        }

        RestoreViewport();
    }

    private void World_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (_viewModel?.InputTool == EditorToolKind.Comment)
        {
            if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
            {
                return;
            }

            _isStylusPlacingComment = true;
            _stylusCommentPlacementMoved = false;
            _stylusCommentPlacementStart = e.GetPosition(World);
            _activeCommentStylusDevice = e.StylusDevice;
            Stylus.Capture(World);
            e.Handled = true;
            return;
        }

        if (_firstStylusViewportStabilizationPending)
        {
            // Initialization and document restore are completed before input.
            // Never move the ScrollViewer from inside this packet: InkCanvas
            // resolves the same packet coordinates against the current layout.
            _firstStylusViewportStabilizationPending = false;
        }

        if (_viewModel?.IsWhiteboardDocument == true)
        {
            _isStylusStrokeActive = true;
        }
    }

    private void World_StylusUp(object sender, StylusEventArgs e)
    {
        if (_isStylusPlacingComment &&
            (_activeCommentStylusDevice is null || ReferenceEquals(_activeCommentStylusDevice, e.StylusDevice)))
        {
            _isStylusPlacingComment = false;
            _activeCommentStylusDevice = null;
            World.ReleaseStylusCapture();
            if (!_stylusCommentPlacementMoved)
            {
                _viewModel?.AddCommentAnnotation(e.GetPosition(World));
            }

            e.Handled = true;
            return;
        }

        _isStylusStrokeActive = false;
    }

    private bool TryRestoreInitialViewportImmediately()
    {
        if (_viewModel?.IsWhiteboardDocument != true)
        {
            return false;
        }

        var viewportSize = GetViewportDisplaySize();
        if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
        {
            return false;
        }

        var viewModel = _viewModel;
        _viewportRestoreVersion++;
        _viewportRestorePending = true;
        _isRestoringViewport = true;
        try
        {
            if (viewModel.IsInitialWhiteboardViewportPending)
            {
                viewModel.InitializeWhiteboardCanvasForViewport(viewportSize);
            }

            UpdateLayout();
            Viewport.UpdateLayout();
            viewportSize = GetViewportDisplaySize();
            if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
            {
                return false;
            }

            ScrollWorldPointToViewportPoint(
                new Point(viewModel.WhiteboardCenterX, viewModel.WhiteboardCenterY),
                new Point(viewportSize.Width / 2, viewportSize.Height / 2));
            _firstStylusViewportStabilizationPending = false;
            return true;
        }
        finally
        {
            _viewportRestorePending = false;
            _isRestoringViewport = false;
        }
    }

    private void GrowCanvasAndKeepViewportStable()
    {
        GrowCanvasAndKeepViewportStable(null);
    }

    private void GrowCanvasAndKeepViewportStable(Rect? changedBounds)
    {
        if (_viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        var viewModel = _viewModel;
        var viewportSize = GetViewportDisplaySize();
        var anchorWorldPoint = viewportSize.Width > 0 && viewportSize.Height > 0
            ? GetViewportWorldCenter()
            : new Point(double.NaN, double.NaN);
        var modelCenterBeforeGrowth = new Point(viewModel.WhiteboardCenterX, viewModel.WhiteboardCenterY);
        var previousRestorePending = _viewportRestorePending;
        var previousRestoring = _isRestoringViewport;
        var previousRestoreVersion = _viewportRestoreVersion;
        var didGrow = false;
        _viewportRestorePending = true;
        _isRestoringViewport = true;
        try
        {
            didGrow = changedBounds.HasValue
                ? viewModel.GrowWhiteboardToBoundsIfNeeded(changedBounds.Value)
                : viewModel.GrowWhiteboardToContentIfNeeded();
            if (!didGrow)
            {
                return;
            }

            _viewportRestoreVersion = previousRestoreVersion + 1;
            if (double.IsNaN(anchorWorldPoint.X) || double.IsNaN(anchorWorldPoint.Y))
            {
                return;
            }

            UpdateLayout();
            Viewport.UpdateLayout();
            viewportSize = GetViewportDisplaySize();
            if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
            {
                return;
            }

            var contentShift = new Vector(
                viewModel.WhiteboardCenterX - modelCenterBeforeGrowth.X,
                viewModel.WhiteboardCenterY - modelCenterBeforeGrowth.Y);
            ScrollWorldPointToViewportPoint(
                anchorWorldPoint + contentShift,
                new Point(viewportSize.Width / 2, viewportSize.Height / 2));
        }
        finally
        {
            if (didGrow)
            {
                _viewportRestorePending = false;
                _isRestoringViewport = false;
            }
            else
            {
                _viewportRestorePending = previousRestorePending;
                _isRestoringViewport = previousRestoring;
            }
        }
    }

    private Size GetViewportDisplaySize()
    {
        var width = Viewport.ViewportWidth > 0 ? Viewport.ViewportWidth : Viewport.ActualWidth;
        var height = Viewport.ViewportHeight > 0 ? Viewport.ViewportHeight : Viewport.ActualHeight;
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Viewport.ScrollToHorizontalOffset(Viewport.HorizontalOffset - e.Delta);
            e.Handled = true;
            return;
        }

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        var pointer = e.GetPosition(Viewport);
        var pointerWorld = Viewport.TranslatePoint(pointer, World);
        var currentCenter = GetViewportWorldCenter();
        var oldZoom = _viewModel.WhiteboardZoom;
        var nextZoom = Math.Clamp(oldZoom * (e.Delta > 0 ? 1.12 : 1 / 1.12), 0.1, 8);
        _isPointerZooming = true;
        _isRestoringViewport = true;
        _viewModel.SetWhiteboardViewport(
            nextZoom,
            currentCenter.X,
            currentCenter.Y,
            notifyViewportPosition: false);
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                Viewport.UpdateLayout();
                ScrollWorldPointToViewportPoint(pointerWorld, pointer);
                var nextCenter = GetViewportWorldCenter();
                _viewModel.SetWhiteboardViewport(
                    nextZoom,
                    nextCenter.X,
                    nextCenter.Y,
                    notifyViewportPosition: false);
            }
            finally
            {
                _isRestoringViewport = false;
                _isPointerZooming = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Render);
        e.Handled = true;
    }

    private Point GetViewportWorldCenter()
        => Viewport.TranslatePoint(
            new Point(Viewport.ViewportWidth / 2, Viewport.ViewportHeight / 2),
            World);

    private Size GetViewportWorldSize()
    {
        var topLeft = Viewport.TranslatePoint(new Point(0, 0), World);
        var bottomRight = Viewport.TranslatePoint(
            new Point(Viewport.ViewportWidth, Viewport.ViewportHeight),
            World);
        return new Size(
            Math.Abs(bottomRight.X - topLeft.X),
            Math.Abs(bottomRight.Y - topLeft.Y));
    }

    private void ScrollWorldPointToViewportPoint(Point worldPoint, Point viewportPoint)
    {
        var currentViewportPoint = World.TranslatePoint(worldPoint, Viewport);
        Viewport.ScrollToHorizontalOffset(
            Viewport.HorizontalOffset + currentViewportPoint.X - viewportPoint.X);
        Viewport.ScrollToVerticalOffset(
            Viewport.VerticalOffset + currentViewportPoint.Y - viewportPoint.Y);
    }

    private void FocusContent_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel?.IsWhiteboardDocument != true || Viewport.ViewportWidth <= 0 || Viewport.ViewportHeight <= 0)
        {
            return;
        }

        var contentBounds = _viewModel.GetWhiteboardContentBounds();
        if (contentBounds.IsEmpty)
        {
            _viewModel.SetWhiteboardViewport(1, _viewModel.WhiteboardCanvasWidth / 2, _viewModel.WhiteboardCanvasHeight / 2);
            return;
        }

        const double framingPadding = 160;
        const double minimumFocusExtent = 640;
        var availableWidth = Math.Max(1, Viewport.ViewportWidth - framingPadding);
        var availableHeight = Math.Max(1, Viewport.ViewportHeight - framingPadding);
        var targetZoom = Math.Clamp(
            Math.Min(
                availableWidth / Math.Max(contentBounds.Width, minimumFocusExtent),
                availableHeight / Math.Max(contentBounds.Height, minimumFocusExtent)),
            0.1,
            2.5);

        _viewModel.SetWhiteboardViewport(
            targetZoom,
            contentBounds.Left + contentBounds.Width / 2,
            contentBounds.Top + contentBounds.Height / 2);
        e.Handled = true;
    }

    private void Viewport_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var canPan = (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space));
        if (!canPan || IsInteractiveElement(e.OriginalSource as DependencyObject)) return;
        _isPanning = true;
        _panButton = e.ChangedButton;
        _panStart = e.GetPosition(Viewport);
        _panStartX = Viewport.HorizontalOffset;
        _panStartY = Viewport.VerticalOffset;
        Viewport.CaptureMouse();
        Cursor = Cursors.ScrollAll;
        e.Handled = true;
    }

    private void Viewport_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning || !Viewport.IsMouseCaptured) return;
        var point = e.GetPosition(Viewport);
        Viewport.ScrollToHorizontalOffset(_panStartX - (point.X - _panStart.X));
        Viewport.ScrollToVerticalOffset(_panStartY - (point.Y - _panStart.Y));
        e.Handled = true;
    }

    private void Viewport_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning || e.ChangedButton != _panButton) return;
        _isPanning = false;
        _panButton = MouseButton.Left;
        Viewport.ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        e.Handled = true;
    }

    private void World_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is null || _isPanning) return;
        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject)) return;
        var point = e.GetPosition(World);

        var isDirectSelectionTool = _viewModel.InputTool is EditorToolKind.Select or EditorToolKind.Lasso;
        if (isDirectSelectionTool)
        {
            FocusWorkspaceForKeyboard();

            if (IsLassoResizeHandleHit(point, out var resizeHandle, out var resizePivot))
            {
                BeginLassoMutationUndo();
                _isScalingLassoSelection = true;
                _activeLassoResizeHandle = resizeHandle;
                _lassoScalePivot = resizePivot;
                _lassoScaleLastPoint = point;
                World.CaptureMouse();
                e.Handled = true;
                return;
            }

            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && IsLassoSelectionHit(point))
            {
                BeginLassoMutationUndo();
                _isMovingLassoSelection = true;
                _lassoMoveStart = point;
                World.CaptureMouse();
                e.Handled = true;
                return;
            }

            var toggleSelection = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var annotationHit = _viewModel.SelectAnnotationAt(point, toggleSelection);
            if (annotationHit)
            {
                if (!toggleSelection)
                {
                    InkLayer.ClearInkSelection();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (_viewModel.IsSelectedAnnotationAt(point))
                {
                    BeginLassoMutationUndo();
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = point;
                    World.CaptureMouse();
                }
                e.Handled = true;
                return;
            }

            var inkHit = InkLayer.SelectStrokeAtPoint(point, toggleSelection);
            if (inkHit)
            {
                if (!toggleSelection)
                {
                    _viewModel.ClearAnnotationSelections();
                }
                UpdateLassoSelectionHandlesVisual();
                FocusWorkspaceForKeyboard();
                if (InkLayer.IsPointOverSelectedStrokes(point))
                {
                    BeginLassoMutationUndo();
                    _isMovingLassoSelection = true;
                    _lassoMoveStart = point;
                    World.CaptureMouse();
                }
                e.Handled = true;
                return;
            }

            if (_viewModel.SelectedTool == EditorToolKind.Lasso)
            {
                if (!toggleSelection)
                {
                    InkLayer.ClearInkSelection();
                    _viewModel.ClearAnnotationSelections();
                }
                _isDrawingLasso = true;
                _lassoPoints.Clear();
                _lassoPoints.Add(point);
                UpdateLassoDraftVisual();
                World.CaptureMouse();
                e.Handled = true;
                return;
            }

            if (!toggleSelection)
            {
                InkLayer.ClearInkSelection();
                _viewModel.ClearAnnotationSelections();
                ClearLassoSelectionHandlesVisual();
            }
            e.Handled = true;
            return;
        }

        if (_viewModel.InputTool == EditorToolKind.Comment)
        {
            _isPlacingComment = true;
            _commentPlacementMoved = false;
            _commentPlacementStart = point;
            World.CaptureMouse();
            e.Handled = true;
        }
        else if (_viewModel.InputTool == EditorToolKind.Shape)
        {
            _isDrawingShape = true;
            _shapeTouchDevice = null;
            _shapeStart = point;
            World.CaptureMouse();
            UpdateShapeDraft(point);
            e.Handled = true;
        }
    }

    private void World_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(World));
        if (_isPlacingComment && World.IsMouseCaptured)
        {
            _commentPlacementMoved |= DistanceSquared(_commentPlacementStart, e.GetPosition(World)) >= 16;
            e.Handled = true;
            return;
        }

        if (!World.IsMouseCaptured || _shapeTouchDevice is not null) return;
        var point = e.GetPosition(World);

        if (_isMovingLassoSelection)
        {
            var delta = point - _lassoMoveStart;
            MoveLassoSelection(delta);
            _lassoMoveStart = point;
            e.Handled = true;
            return;
        }

        if (_isScalingLassoSelection)
        {
            var (scaleX, scaleY) = CalculateLassoScaleFactors(point);
            _lassoScaleLastPoint = point;
            ScaleLassoSelection(scaleX, scaleY, _lassoScalePivot);
            e.Handled = true;
            return;
        }

        if (_isDrawingLasso)
        {
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], point) >= 9)
            {
                _lassoPoints.Add(point);
                UpdateLassoDraftVisual();
            }

            e.Handled = true;
            return;
        }

        if (!_isDrawingShape) return;
        UpdateShapeDraft(point);
        e.Handled = true;
    }

    private void World_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPlacingComment && World.IsMouseCaptured)
        {
            _isPlacingComment = false;
            World.ReleaseMouseCapture();
            if (!_commentPlacementMoved)
            {
                _viewModel?.AddCommentAnnotation(e.GetPosition(World));
            }

            e.Handled = true;
            return;
        }

        if (_isScalingLassoSelection)
        {
            _isScalingLassoSelection = false;
            _activeLassoResizeHandle = LassoResizeHandleKind.None;
            _lassoScalePivot = default;
            _lassoScaleLastPoint = default;
            World.ReleaseMouseCapture();
            FinishLassoMutationUndo();
            e.Handled = true;
            return;
        }

        if (_isMovingLassoSelection)
        {
            _isMovingLassoSelection = false;
            _lassoMoveStart = default;
            World.ReleaseMouseCapture();
            FinishLassoMutationUndo();
            e.Handled = true;
            return;
        }

        if (_isDrawingLasso)
        {
            _isDrawingLasso = false;
            World.ReleaseMouseCapture();
            var endPoint = e.GetPosition(World);
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], endPoint) >= 4)
            {
                _lassoPoints.Add(endPoint);
            }

            if (_lassoPoints.Count > 0 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
            {
                _lassoPoints.Add(_lassoPoints[0]);
            }

            UpdateLassoDraftVisual();
            var completedLasso = _lassoPoints.ToArray();
            InkLayer.SelectStrokesInsideLasso(completedLasso);
            _viewModel?.ApplyLassoSelection(completedLasso);
            ClearLassoDraftVisual();
            UpdateLassoSelectionHandlesVisual();
            CommandManager.InvalidateRequerySuggested();
            e.Handled = true;
            return;
        }

        if (!_isDrawingShape) return;
        World.ReleaseMouseCapture();
        var end = e.GetPosition(World);
        CompleteShape(end);
        e.Handled = true;
    }

    private void World_MouseEnter(object sender, MouseEventArgs e)
        => UpdateCommentHoverPreview(e.GetPosition(World));

    private void World_MouseLeave(object sender, MouseEventArgs e)
        => CommentHoverPreview.Visibility = Visibility.Collapsed;

    private void World_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(World));
        if (_isStylusPlacingComment &&
            (_activeCommentStylusDevice is null || ReferenceEquals(_activeCommentStylusDevice, e.StylusDevice)))
        {
            _stylusCommentPlacementMoved |= DistanceSquared(
                _stylusCommentPlacementStart,
                e.GetPosition(World)) >= 16;
            e.Handled = true;
        }
    }

    private void World_StylusLeave(object sender, StylusEventArgs e)
        => CommentHoverPreview.Visibility = Visibility.Collapsed;

    private void UpdateCommentHoverPreview(Point point)
    {
        if (_viewModel?.InputTool != EditorToolKind.Comment)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(CommentHoverPreview, point.X - 14);
        Canvas.SetTop(CommentHoverPreview, point.Y - 14);
        CommentHoverPreview.Visibility = Visibility.Visible;
    }

    private void World_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (_viewModel?.SelectedTool != EditorToolKind.Shape ||
            _isPanning ||
            _isDrawingShape)
        {
            return;
        }

        _isDrawingShape = true;
        _shapeTouchDevice = e.TouchDevice;
        _shapeStart = e.GetTouchPoint(World).Position;
        World.CaptureTouch(e.TouchDevice);
        UpdateShapeDraft(_shapeStart);
        e.Handled = true;
    }

    private void World_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_isDrawingShape ||
            !ReferenceEquals(_shapeTouchDevice, e.TouchDevice))
        {
            return;
        }

        UpdateShapeDraft(e.GetTouchPoint(World).Position);
        e.Handled = true;
    }

    private void World_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_isDrawingShape ||
            !ReferenceEquals(_shapeTouchDevice, e.TouchDevice))
        {
            return;
        }

        World.ReleaseTouchCapture(e.TouchDevice);
        CompleteShape(e.GetTouchPoint(World).Position);
        e.Handled = true;
    }

    private void CompleteShape(Point end)
    {
        if (!_isDrawingShape)
        {
            return;
        }

        _isDrawingShape = false;
        _shapeTouchDevice = null;
        var bounds = CreateRect(_shapeStart, end);
        ShapeDraft.Visibility = Visibility.Collapsed;
        var shape = _viewModel?.AddShapeAnnotation(bounds);
        if (shape is not null)
        {
            GrowCanvasAndKeepViewportStable(new Rect(shape.BaseX, shape.BaseY, shape.BaseWidth, shape.BaseHeight));
        }
    }

    private void UpdateShapeDraft(Point current)
    {
        var rect = CreateRect(_shapeStart, current);
        Canvas.SetLeft(ShapeDraft, rect.Left);
        Canvas.SetTop(ShapeDraft, rect.Top);
        ShapeDraft.Width = rect.Width;
        ShapeDraft.Height = rect.Height;
        ShapeDraft.Visibility = Visibility.Visible;
    }

    private static Rect CreateRect(Point a, Point b)
        => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private void ClearLassoDraftVisual()
    {
        _isDrawingLasso = false;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _activeLassoResizeHandle = LassoResizeHandleKind.None;
        _lassoPoints.Clear();
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    private void UpdateLassoLayerHitTesting()
    {
        var isLassoTool = _viewModel?.SelectedTool == EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isLassoTool;
        if (isLassoTool)
        {
            UpdateLassoSelectionHandlesVisual();
        }
        else
        {
            if (World.IsMouseCaptured)
            {
                World.ReleaseMouseCapture();
            }

            ClearLassoSelectionHandlesVisual();
            LassoDraft.Visibility = Visibility.Collapsed;
            _isDrawingLasso = false;
            _isMovingLassoSelection = false;
            _isScalingLassoSelection = false;
            _activeLassoResizeHandle = LassoResizeHandleKind.None;
        }
    }

    private void World_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isScalingLassoSelection || _isMovingLassoSelection)
        {
            FinishLassoMutationUndo();
        }

        _isDrawingLasso = false;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _activeLassoResizeHandle = LassoResizeHandleKind.None;
        _lassoScalePivot = default;
        _lassoScaleLastPoint = default;
        _lassoMoveStart = default;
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
        var bounds = GetSelectedContentBounds();
        if (bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        _viewModel?.SetEditableSelectionState(HasLassoSelection);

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

    private Rect GetSelectedContentBounds()
    {
        var inkBounds = InkLayer.GetSelectedStrokesDisplayBounds();
        var annotationBounds = _viewModel?.GetSelectedAnnotationBounds() ?? Rect.Empty;
        if (inkBounds.IsEmpty) return annotationBounds;
        if (annotationBounds.IsEmpty) return inkBounds;
        return Rect.Union(inkBounds, annotationBounds);
    }

    private bool IsLassoSelectionHit(Point point)
        => InkLayer.IsPointOverSelectedStrokes(point) || (_viewModel?.IsSelectedAnnotationAt(point) ?? false);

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
        if (new Rect(bounds.Left - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopLeft;
            pivotPoint = new Point(bounds.Right, bounds.Bottom);
            return true;
        }
        if (new Rect(
                bounds.Left + (bounds.Width / 2) - hitRadius,
                bounds.Top - hitRadius,
                hitRadius * 2,
                hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.Top;
            pivotPoint = new Point(bounds.Left + (bounds.Width / 2), bounds.Bottom);
            return true;
        }
        if (new Rect(bounds.Right - hitRadius, bounds.Top - hitRadius, hitRadius * 2, hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.TopRight;
            pivotPoint = new Point(bounds.Left, bounds.Bottom);
            return true;
        }
        if (new Rect(
                bounds.Right - hitRadius,
                bounds.Top + (bounds.Height / 2) - hitRadius,
                hitRadius * 2,
                hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.Right;
            pivotPoint = new Point(bounds.Left, bounds.Top + (bounds.Height / 2));
            return true;
        }
        if (new Rect(bounds.Left - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.BottomLeft;
            pivotPoint = new Point(bounds.Right, bounds.Top);
            return true;
        }
        if (new Rect(bounds.Right - hitRadius, bounds.Bottom - hitRadius, hitRadius * 2, hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.BottomRight;
            pivotPoint = new Point(bounds.Left, bounds.Top);
            return true;
        }
        if (new Rect(
                bounds.Left + (bounds.Width / 2) - hitRadius,
                bounds.Bottom - hitRadius,
                hitRadius * 2,
                hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.Bottom;
            pivotPoint = new Point(bounds.Left + (bounds.Width / 2), bounds.Top);
            return true;
        }
        if (new Rect(
                bounds.Left - hitRadius,
                bounds.Top + (bounds.Height / 2) - hitRadius,
                hitRadius * 2,
                hitRadius * 2).Contains(point))
        {
            handleKind = LassoResizeHandleKind.Left;
            pivotPoint = new Point(bounds.Right, bounds.Top + (bounds.Height / 2));
            return true;
        }

        return false;
    }

    private void MoveLassoSelection(Vector delta)
    {
        if (Math.Abs(delta.X) < 0.001 && Math.Abs(delta.Y) < 0.001)
        {
            return;
        }

        var movedInkCount = InkLayer.MoveSelectedStrokes(delta, recordHistory: false);
        var movedAnnotationCount = _viewModel?.MoveSelectedAnnotations(delta) ?? 0;
        if (movedInkCount > 0 || movedAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
            _lassoMutationChanged = true;
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private void ScaleLassoSelection(double scaleFactor, Point pivotPoint)
        => ScaleLassoSelection(scaleFactor, scaleFactor, pivotPoint);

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
        if (double.IsNaN(scaleX) || double.IsInfinity(scaleX) || scaleX <= 0 ||
            double.IsNaN(scaleY) || double.IsInfinity(scaleY) || scaleY <= 0 ||
            (Math.Abs(scaleX - 1) < 0.001 && Math.Abs(scaleY - 1) < 0.001))
        {
            return;
        }

        var scaledInkCount = InkLayer.ScaleSelectedStrokes(scaleX, scaleY, pivotPoint, recordHistory: false);
        var scaledAnnotationCount = _viewModel?.ScaleSelectedAnnotations(scaleX, scaleY, pivotPoint) ?? 0;
        if (scaledInkCount > 0 || scaledAnnotationCount > 0)
        {
            _viewModel?.MarkCurrentPageInkEdited();
            _lassoMutationChanged = true;
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private bool _lassoMutationChanged;

    private void BeginLassoMutationUndo()
    {
        if (_isApplyingLassoMutation || _lassoMutationUndoActive || _viewModel is null)
        {
            return;
        }

        _lassoUndoStack.Push(_viewModel.CaptureCurrentHandwritingDocumentState());
        _lassoRedoStack.Clear();
        _lassoMutationChanged = false;
        _lassoMutationUndoActive = true;
    }

    private void FinishLassoMutationUndo()
    {
        if (!_lassoMutationUndoActive)
        {
            return;
        }

        if (!_lassoMutationChanged && _lassoUndoStack.Count > 0)
        {
            _lassoUndoStack.Pop();
        }
        _lassoMutationChanged = false;
        _lassoMutationUndoActive = false;
    }

    private void RemoveLastLassoMutationUndo()
    {
        if (_lassoMutationUndoActive && _lassoUndoStack.Count > 0)
        {
            _lassoUndoStack.Pop();
        }
        _lassoMutationChanged = false;
        _lassoMutationUndoActive = false;
    }

    private static double DistanceBetweenPoints(Point left, Point right)
    {
        var dx = left.X - right.X;
        var dy = left.Y - right.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double DistanceSquared(Point left, Point right)
    {
        var dx = left.X - right.X;
        var dy = left.Y - right.Y;
        return dx * dx + dy * dy;
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        for (var current = source; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is TextBox or Button) return true;
        }
        return false;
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
}
