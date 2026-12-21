using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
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
            new PropertyMetadata(null, OnEditorViewModelChanged));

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
    private PdfWorkspace? _registeredPdfWorkspace;

    // Lasso state
    private bool _isDrawingLasso;
    private bool _isMovingLassoSelection;
    private bool _isScalingLassoSelection;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private Point _lassoScaleLastPoint;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();
    private bool _lassoMutationUndoActive;

    // Image annotation state
    private bool _isMovingImage;
    private bool _isResizingImage;
    private bool _isRotatingImage;
    private bool _isMouseErasing;
    private bool _isMousePanning;
    private bool _panRenderingCacheActive;
    private Point _mousePanStart;
    private double _mousePanStartHorizontalOffset;
    private double _mousePanStartVerticalOffset;
    private double _pendingMousePanHorizontalOffset;
    private double _pendingMousePanVerticalOffset;
    private System.Windows.Threading.DispatcherOperation? _mousePanRenderOperation;
    private bool _isStylusErasing;
    private string _activeImageResizeHandle = string.Empty;
    private Point _imageInteractionStart;

    // Touch / pointer capture
    private TouchDevice? _activeTouchDevice;

    // Cursor probing
    private CancellationTokenSource? _cursorProbeCancellationSource;
    private Point _lastProbePoint = new(double.NaN, double.NaN);
    private int _pointerRequest;
    private static readonly TimeSpan TextCursorProbeDebounce = TimeSpan.FromMilliseconds(32);

    public ContinuousPageSurface()
    {
        InitializeComponent();
        ContinuousHandwritingSurface.InkEdited += ContinuousHandwritingSurface_InkEdited;
        SizeChanged += (_, _) => UpdateInlineCommentSettingsPosition();
        IsVisibleChanged += (_, _) => UpdateInlineCommentSettingsPosition();
        DataContextChanged += Surface_DataContextChanged;
        Loaded += Surface_Loaded;
        Unloaded += Surface_Unloaded;
    }

    private static void OnEditorViewModelChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ContinuousPageSurface surface)
        {
            return;
        }

        if (e.OldValue is EditorViewModel oldViewModel)
        {
            oldViewModel.PropertyChanged -= surface.EditorViewModelOnPropertyChanged;
        }

        if (surface.IsLoaded && e.NewValue is EditorViewModel newViewModel)
        {
            newViewModel.PropertyChanged += surface.EditorViewModelOnPropertyChanged;
        }

        surface.UpdateInlineCommentSettingsPosition();
    }

    private void Surface_Loaded(object sender, RoutedEventArgs e)
    {
        if (EditorViewModel is { } editor)
        {
            editor.PropertyChanged -= EditorViewModelOnPropertyChanged;
            editor.PropertyChanged += EditorViewModelOnPropertyChanged;
        }
        var workspace = FindPdfWorkspace();
        _registeredPdfWorkspace = workspace;
        workspace?.RegisterContinuousPageSurface(this);
        // 笔尖高亮画在工作区的屏幕空间覆盖层上：页面滚动/缩放/平移缓存都不影响它。
        ContinuousHandwritingSurface.TipHighlightHost = workspace?.TipHighlightHostCanvas;
        UpdateInlineCommentSettingsPosition();
    }

    private void Surface_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OldValue, e.NewValue))
        {
            _registeredPdfWorkspace?.CancelLink(SurfaceRoot);
            ResetPageSelection();
            CancelCursorProbe();
            _lastProbePoint = new Point(double.NaN, double.NaN);
            if (_commentEditor is not null)
            {
                CommentInlineSettingsLayer.ClearValue(DataContextProperty);
                _commentEditor.ClearValue(DataContextProperty);
            }
        }
        UpdateInlineCommentSettingsPosition();
    }

    private void EditorViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => EditorViewModelOnPropertyChanged(sender, e)));
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.SelectedTool)
            or nameof(EditorViewModel.IsTemporaryEraserActive)
            or nameof(EditorViewModel.IsTemporarySelectionActive)
            or nameof(EditorViewModel.IsTemporaryLassoActive))
        {
            // 工具切换是擦除手势的硬边界：某个平台的提升鼠标 Up 可能丢失，
            // 不能把页面级擦除状态带进下一个书写工具。
            if (_isMouseErasing && EditorViewModel?.InputTool != EditorToolKind.Eraser)
            {
                EndMouseEraser();
            }
        }

        if (e.PropertyName is nameof(EditorViewModel.CurrentPageNumber) or nameof(EditorViewModel.PageDisplayMode) &&
            (EditorViewModel is not { IsContinuousPageMode: true } current ||
             DataContext is not ContinuousPageItemViewModel page || page.PageNumber != current.CurrentPageNumber))
            ResetPageSelection();

        if (e.PropertyName is nameof(EditorViewModel.IsInlineCommentSettingsOpen)
            or nameof(EditorViewModel.ActiveComment)
            or nameof(EditorViewModel.CurrentPageNumber)
            or nameof(EditorViewModel.PageDisplayMode)
            or nameof(EditorViewModel.IsPdfDocument))
        {
            UpdateInlineCommentSettingsPosition();
        }
    }

    private void ContinuousHandwritingSurface_InkEdited(object? sender, EventArgs e)
    {
        EditorViewModel?.MarkCurrentPageInkEdited();
    }

    private void Surface_Unloaded(object sender, RoutedEventArgs e)
    {
        if (EditorViewModel is { } editor) editor.PropertyChanged -= EditorViewModelOnPropertyChanged;
        DetachPanRenderingCache();
        _registeredPdfWorkspace?.CancelLink(SurfaceRoot);
        _registeredPdfWorkspace?.UnregisterContinuousPageSurface(this);
        _registeredPdfWorkspace = null;
        ContinuousHandwritingSurface.TipHighlightHost = null;
        CloseInlineCommentSettingsPopup(closeViewModel: CanHostInlineCommentSettingsPopup);
        CancelActivePointerEdit();
        CancelMousePan();
        CancelCursorProbe();
    }

    private void SurfaceRoot_LostMouseCapture(object sender, MouseEventArgs e)
        => CancelActivePointerEdit();

    private void SurfaceRoot_LostTouchCapture(object sender, TouchEventArgs e)
        => CancelActivePointerEdit();

    public void CancelActivePointerEdit()
    {
        _registeredPdfWorkspace?.CancelLink(SurfaceRoot);
        _pointerRequest++;
        if (_isMouseErasing)
        {
            // 捕获丢失/页面回收时不能把擦除批次留在打开状态，否则下一笔
            // 会被 InkCanvas 当成幽灵笔迹删除。
            EndMouseEraser();
        }

        if (_isMovingImage || _isResizingImage || _isRotatingImage)
        {
            _isMovingImage = false;
            _isResizingImage = false;
            _isRotatingImage = false;
            _activeImageResizeHandle = string.Empty;
            _imageInteractionStart = default;
            EditorViewModel?.EndHistoryTransaction();
        }

        if (_isScalingLassoSelection || _isMovingLassoSelection || _lassoMutationUndoActive)
        {
            _isScalingLassoSelection = false;
            _isMovingLassoSelection = false;
            _activeLassoResizeHandle = LassoResizeHandleKind.None;
            _lassoScalePivot = default;
            _lassoScaleLastPoint = default;
            _lassoMoveStart = default;
            FinishLassoMutationUndo();
        }

        _isDrawingShape = false;
        _isDrawingLasso = false;
        CancelMousePan();
        if (_isSelecting && DataContext is ContinuousPageItemViewModel page)
            EditorViewModel?.CancelTextPreview(page.PageNumber);
        _isSelecting = false;
        _isPlacingComment = false;
        _isStylusPlacingComment = false;
        _activeCommentStylusDevice = null;
    }

    /// <summary>双指缩放开始前调用：结束单指擦除/选择/放置，释放触控捕获。</summary>
    public void CancelPointerInteractionForPinch()
    {
        CancelActivePointerEdit();
        if (_isMouseErasing)
        {
            EndMouseEraser();
        }

        if (SurfaceRoot.IsMouseCaptured)
        {
            SurfaceRoot.ReleaseMouseCapture();
        }

        if (_activeTouchDevice is not null)
        {
            try
            {
                SurfaceRoot.ReleaseTouchCapture(_activeTouchDevice);
            }
            catch
            {
            }

            _activeTouchDevice = null;
        }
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
    internal bool IsMousePanning => _isMousePanning;
    public bool HasLassoSelection => ContinuousHandwritingSurface.HasSelection || (EditorViewModel?.HasSelectedAnnotations ?? false);
    public bool CanUndo => EditorViewModel?.CanUndo == true;
    public bool CanRedo => EditorViewModel?.CanRedo == true;
    public void Undo()
    {
        EditorViewModel?.Undo();
    }

    public void Redo()
    {
        EditorViewModel?.Redo();
    }

    public void FocusWorkspaceForKeyboard()
    {
        // Focusing a partially visible page asks WPF to bring its entire surface
        // into view. Route shortcuts through the host outside the ScrollViewer
        // so the page under the pointer stays fixed throughout the gesture.
        if ((_registeredPdfWorkspace ?? FindPdfWorkspace()) is { } workspace)
        {
            workspace.FocusWorkspaceForKeyboard();
            return;
        }
        Focusable = true;
        Focus();
        Keyboard.Focus(this);
    }

    /// <summary>
    /// 指针直接落在本页上的选页（书写/擦除/套索/批注）：先通知工作区抑制滚动对齐。
    /// SelectPage 会触发“新当前页页顶对齐视口”，而被触碰的页面本来就可见——
    /// 视口在落笔瞬间被拉走正是“写字跳屏”的来源。
    /// </summary>
    private void SelectPageFromPointerInteraction(int pageNumber)
    {
        // A stylus down can be followed by a promoted mouse down. Re-selecting
        // the active page serializes its entire undo baseline on both events.
        if (EditorViewModel is not { } editor || editor.CurrentPageNumber == pageNumber) return;

        (_registeredPdfWorkspace ?? FindPdfWorkspace())?.SuppressContinuousScrollIntoViewForPointerInput();
        editor.SelectPage(pageNumber);
    }

    private PdfWorkspace? FindPdfWorkspace()
    {
        var current = VisualTreeHelper.GetParent(this);
        while (current is not null)
        {
            if (current is PdfWorkspace workspace)
            {
                return workspace;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    /// <summary>指针落到本页时冻结平滑滚动并撤销滚动位图缓存。</summary>
    private void StopScrollAnimationForPageInteraction()
        => (_registeredPdfWorkspace ?? FindPdfWorkspace())?.StopScrollAnimationForPageInteraction();

    public void BeginMouseEraser(Point point)
    {
        if (EditorViewModel is null)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();
        SelectPageFromPointerInteraction((DataContext as ContinuousPageItemViewModel)?.PageNumber ?? EditorViewModel.CurrentPageNumber);
        _isMouseErasing = true;
        ContinuousHandwritingSurface.BeginEraserGesture();
        SurfaceRoot.CaptureMouse();
        ContinuousHandwritingSurface.EraseStrokesAtPoint(point);
    }

    public void ContinueMouseEraser(Point point)
    {
        // 由调用方判断手势是否仍在进行；触控擦除没有鼠标捕获，
        // 不能再用 SurfaceRoot.IsMouseCaptured 作为续擦条件。
        if (_isMouseErasing)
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

    public void BeginMouseLasso(Point point)
    {
        if (EditorViewModel is null)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();
        SelectPageFromPointerInteraction((DataContext as ContinuousPageItemViewModel)?.PageNumber ?? EditorViewModel.CurrentPageNumber);
        _isDrawingLasso = true;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _lassoPoints.Clear();
        ContinuousHandwritingSurface.ClearInkSelection();
        EditorViewModel.ClearAnnotationSelections();
        _lassoPoints.Add(ClampPoint(point));
        UpdateLassoDraftVisual();
        UpdateOverlayHitTesting();
        SurfaceRoot.CaptureMouse();
    }

    public void ContinueMouseLasso(Point point)
    {
        if (!_isDrawingLasso || !SurfaceRoot.IsMouseCaptured)
        {
            return;
        }

        var lassoPoint = ClampPoint(point);
        if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoPoint) >= 9)
        {
            _lassoPoints.Add(lassoPoint);
            UpdateLassoDraftVisual();
        }
    }

    public void EndMouseLasso(Point? point = null)
    {
        if (!_isDrawingLasso)
        {
            return;
        }

        if (point is Point finalPoint)
        {
            var lassoEndPoint = ClampPoint(finalPoint);
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoEndPoint) >= 4)
            {
                _lassoPoints.Add(lassoEndPoint);
            }
        }

        _isDrawingLasso = false;
        if (SurfaceRoot.IsMouseCaptured)
        {
            SurfaceRoot.ReleaseMouseCapture();
        }

        if (_lassoPoints.Count > 0 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
        {
            _lassoPoints.Add(_lassoPoints[0]);
        }

        var completedLasso = _lassoPoints.ToArray();
        ContinuousHandwritingSurface.SelectStrokesInsideLasso(completedLasso);
        EditorViewModel?.ApplyLassoSelection(completedLasso);
        ClearLassoDraftVisual();
        UpdateLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void BeginStylusEraser(Point point)
    {
        if (EditorViewModel is null)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();
        SelectPageFromPointerInteraction((DataContext as ContinuousPageItemViewModel)?.PageNumber ?? EditorViewModel.CurrentPageNumber);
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
        if (DataContext is not ContinuousPageItemViewModel page)
        {
            return;
        }

        // 笔尖落到本页时先冻结平滑滚动，页面上不能在笔尖下继续移动。
        StopScrollAnimationForPageInteraction();

        // 首笔必须先选定实际触碰的页，并建立连续滚动抑制窗口：
        // 否则笔尖已在书写层落笔后再改 CurrentPageNumber，会触发页顶对齐跳屏。
        SelectPageFromPointerInteraction(page.PageNumber);

        if (EditorViewModel?.InputTool != EditorToolKind.Comment)
        {
            return;
        }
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

        if (EditorViewModel?.InputTool == EditorToolKind.Comment || CommentHoverPreview.IsVisible)
        {
            UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
        }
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
        _registeredPdfWorkspace?.CancelLink(SurfaceRoot);
        _registeredPdfWorkspace?.HideLinkHint();
        var request = ++_pointerRequest;
        if (EditorViewModel is null || DataContext is not ContinuousPageItemViewModel page)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();

        // Ensure this page is the current page for annotation operations
        SelectPageFromPointerInteraction(page.PageNumber);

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

        if (EditorViewModel.InputTool == EditorToolKind.Eraser)
        {
            // 数位笔擦除由本页的 HandwritingLayer 处理；这里收到的是笔尖提升
            // 出来的鼠标事件。再开一条页面级鼠标擦除会与书写层争用捕获，
            // 且抬笔后提升 Up 可能不再送达，残留的擦除状态会让后续书写边写边擦。
            if (e is MouseButtonEventArgs { StylusDevice: not null })
            {
                return;
            }

            BeginMouseEraser(position);
            e.Handled = true;
            return;
        }

        // Image annotation interaction — works regardless of active tool
        var pointerPos = ClampPoint(position);
        var imageHandle = FindImageHandleHit(e.OriginalSource as DependencyObject);
        if (string.IsNullOrEmpty(imageHandle) &&
            ScanSelectionDrag.TryBegin(SurfaceRoot, PageImage.Source, EditorViewModel, page.PageNumber, pointerPos, e))
        {
            FocusWorkspaceForKeyboard();
            return;
        }
        if (EditorViewModel.ShowTextBar) EditorViewModel.ClearTextRange();
        if (!EditorViewModel.IsChoosingOcrArea && EditorViewModel.InputTool == EditorToolKind.Select &&
            !EditorViewModel.CanSelectTextOnPage(page.PageNumber,page.HasNativeText) &&
            EditorViewModel.TrySelectMark(page.PageNumber,pointerPos,new Size(SurfaceRoot.ActualWidth,SurfaceRoot.ActualHeight)))
        {
            e.Handled = true;
            return;
        }
        if (EditorViewModel.IsChoosingOcrArea ||
            (EditorViewModel.InputTool == EditorToolKind.Select && string.IsNullOrEmpty(imageHandle) &&
             !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
             EditorViewModel.HitRecognizedText(page.PageNumber,pointerPos,new Size(SurfaceRoot.ActualWidth,SurfaceRoot.ActualHeight))))
        {
            FocusWorkspaceForKeyboard();
            EditorViewModel.ClearAnnotationSelections();
            ContinuousHandwritingSurface.ClearInkSelection();
            if (!EditorViewModel.IsChoosingOcrArea && touchDevice == null)
                _registeredPdfWorkspace?.PressLink(SurfaceRoot, page.PageNumber, pointerPos, e);
            _isSelecting = true;
            _selectionStart = pointerPos;
            page.SelectionHighlights.Clear();
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }
        if (imageHandle == "RotateHandle")
        {
            EditorViewModel.ClearAnnotationSelections();
            EditorViewModel.BeginHistoryTransaction();
            _isRotatingImage = true;
            _imageInteractionStart = pointerPos;
            CapturePointer(touchDevice);
            e.Handled = true;
            return;
        }

        if (imageHandle is "ResizeTL" or "ResizeTR" or "ResizeBL" or "ResizeBR")
        {
            EditorViewModel.BeginHistoryTransaction();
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
            BeginLassoMutationUndo();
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
            BeginLassoMutationUndo();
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
                    BeginLassoMutationUndo();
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
                    BeginLassoMutationUndo();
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

        // Select tool: mouse uses text selection only when the point actually lands on text;
        // otherwise capture the parent ScrollViewer for hand-tool panning.
        if (EditorViewModel.InputTool != EditorToolKind.Select)
        {
            return;
        }

        if (touchDevice is null && _registeredPdfWorkspace?.PressLink(SurfaceRoot, page.PageNumber, pointerPos, e) == true)
        {
            if (EditorViewModel.CanSelectTextOnPage(page.PageNumber,page.HasNativeText))
            {
                _isSelecting = true;
                _selectionStart = pointerPos;
                CapturePointer(null);
            }
            else BeginMousePan();
            e.Handled = true;
            return;
        }

        if (touchDevice is null)
        {
            var hasSelectableText = false;
            if (EditorViewModel.CanSelectTextOnPage(page.PageNumber,page.HasNativeText))
            {
                try
                {
                    hasSelectableText = await EditorViewModel.HasTextAtOnPageAsync(
                        page.PageNumber,
                        new Rect(pointerPos.X - 8, pointerPos.Y - 8, 16, 16),
                        new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight));
                }
                catch
                {
                    hasSelectableText = false;
                }
            }

            if (_pointerRequest != request || !IsLoaded || !ReferenceEquals(DataContext, page) ||
                EditorViewModel?.InputTool != EditorToolKind.Select || Mouse.LeftButton != MouseButtonState.Pressed) return;
            if (!hasSelectableText)
            {
                BeginMousePan();
                e.Handled = true;
                return;
            }
        }
        else
        {
            try
            {
                var probeBounds = new Rect(pointerPos.X - 8, pointerPos.Y - 8, 16, 16);
                var hasTextAtTouchPoint = await EditorViewModel.HasTextAtOnPageAsync(
                    page.PageNumber,
                    probeBounds,
                    new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight));

                if (!hasTextAtTouchPoint || _pointerRequest != request || !IsLoaded || !touchDevice.IsActive ||
                    !ReferenceEquals(DataContext, page) || EditorViewModel?.InputTool != EditorToolKind.Select)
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
        if (touchDevice is null && _registeredPdfWorkspace?.HoldingLink(SurfaceRoot, position) == true)
        {
            e.Handled = true;
            return;
        }
        if (_isMouseErasing)
        {
            if (touchDevice is not null || SurfaceRoot.IsMouseCaptured)
            {
                ContinueMouseEraser(position);
                e.Handled = true;
                return;
            }

            // 捕获已丢失，配对的 Up 不会再来；立即收尾，避免后续手势
            // 继续按擦除路径删除内容。
            EndMouseEraser();
        }

        if (_isMousePanning && touchDevice is null && SurfaceRoot.IsMouseCaptured)
        {
            var scrollViewer = FindParent<ScrollViewer>(SurfaceRoot);
            if (scrollViewer is not null)
            {
                // 与 BeginMousePan 同一坐标系（视口），否则增量在滚动中漂移。
                var panPoint = e is MouseEventArgs mouseEvent
                    ? mouseEvent.GetPosition(scrollViewer)
                    : Mouse.GetPosition(scrollViewer);
                QueueMousePan(scrollViewer, panPoint);
            }

            SurfaceRoot.Cursor = Cursors.ScrollAll;
            e.Handled = true;
            return;
        }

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
            if (EditorViewModel?.IsChoosingOcrArea == true)
            {
                page.SelectionHighlights.Clear();
                if (rect.Width > 1 && rect.Height > 1) page.SelectionHighlights.Add(rect);
            }
            else EditorViewModel?.PreviewTextRange(page.PageNumber,_selectionStart,currentPoint,
                new Size(SurfaceRoot.ActualWidth,SurfaceRoot.ActualHeight));
        }

        e.Handled = true;
    }

    private async void HandlePointerUpAsync(Point position, TouchDevice? touchDevice, InputEventArgs e)
    {
        _pointerRequest++;
        if (_isMouseErasing)
        {
            // 不要求触摸设备为空或仍持有捕获：Up 之前捕获可能已被夺走，
            // 但擦除批次必须在这里结束，否则会污染后续书写。
            EndMouseEraser();
            e.Handled = true;
            return;
        }

        if (_isMousePanning && touchDevice is null && SurfaceRoot.IsMouseCaptured)
        {
            var target = _registeredPdfWorkspace?.ReleaseLink(SurfaceRoot, position);
            EndMousePan();
            if (target != null) _registeredPdfWorkspace?.FollowLink(target);
            e.Handled = true;
            return;
        }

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
            EditorViewModel?.EndHistoryTransaction();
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
            EditorViewModel?.EndHistoryTransaction();
            e.Handled = true;
            return;
        }

        // Rotating image: done
        if (_isRotatingImage && IsPointerCaptured(touchDevice))
        {
            _isRotatingImage = false;
            _imageInteractionStart = default;
            ReleasePointer(touchDevice);
            EditorViewModel?.EndHistoryTransaction();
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
            FinishLassoMutationUndo();
            e.Handled = true;
            return;
        }

        // Moving lasso: done
        if (_isMovingLassoSelection && IsPointerCaptured(touchDevice))
        {
            _isMovingLassoSelection = false;
            _lassoMoveStart = default;
            ReleasePointer(touchDevice);
            FinishLassoMutationUndo();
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
        var link = touchDevice == null ? _registeredPdfWorkspace?.ReleaseLink(SurfaceRoot, position) : null;
        ReleasePointer(touchDevice);
        if (link != null)
        {
            _registeredPdfWorkspace?.FollowLink(link);
            e.Handled = true;
            return;
        }

        if (EditorViewModel is null || DataContext is not ContinuousPageItemViewModel page)
        {
            if (DataContext is ContinuousPageItemViewModel fallbackPage)
            {
                fallbackPage.SelectionHighlights.Clear();
            }
            return;
        }

        var current = ClampPoint(position);
        page.SelectionHighlights.Clear();
        e.Handled = true;
        try
        {
            await EditorViewModel.SelectTextAsync(page.PageNumber,_selectionStart,current,
                new Size(SurfaceRoot.ActualWidth,SurfaceRoot.ActualHeight));
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            DebugLog.WriteException("Text selection failed",error);
            EditorViewModel?.ClearTextRange();
        }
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

    private void BeginMousePan()
    {
        var scrollViewer = FindParent<ScrollViewer>(SurfaceRoot);
        if (scrollViewer is null)
        {
            return;
        }

        FindPdfWorkspace()?.StopSmoothScroll();
        _isMousePanning = true;
        // 拖动会同时移动所有可见页：由工作区统一给视口内的页面建立渲染缓存，
        // 避免 ScrollViewer 每帧重绘多页矢量笔迹。
        FindPdfWorkspace()?.BeginContinuousPanRenderingCache();
        // 平移量必须在“视口坐标系”（ScrollViewer 自身）里度量：SurfaceRoot 随
        // 滚动移动，用它的坐标算增量会形成 1:1 反馈环（指针不动内容也在动），
        // 表现为拖动半速/振荡、跟随发虚。
        _mousePanStart = Mouse.GetPosition(scrollViewer);
        _mousePanStartHorizontalOffset = scrollViewer.HorizontalOffset;
        _mousePanStartVerticalOffset = scrollViewer.VerticalOffset;
        _pendingMousePanHorizontalOffset = _mousePanStartHorizontalOffset;
        _pendingMousePanVerticalOffset = _mousePanStartVerticalOffset;
        SurfaceRoot.CaptureMouse();
        SurfaceRoot.Cursor = Cursors.ScrollAll;
    }

    private void EndMousePan()
    {
        ApplyPendingMousePan();
        _isMousePanning = false;
        FindPdfWorkspace()?.EndContinuousPanRenderingCache();
        _mousePanStart = default;
        _mousePanStartHorizontalOffset = 0;
        _mousePanStartVerticalOffset = 0;
        _pendingMousePanHorizontalOffset = 0;
        _pendingMousePanVerticalOffset = 0;
        if (SurfaceRoot.IsMouseCaptured)
        {
            SurfaceRoot.ReleaseMouseCapture();
        }

        _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(SurfaceRoot));
    }

    private void QueueMousePan(ScrollViewer scrollViewer, Point panPoint)
    {
        var delta = panPoint - _mousePanStart;
        _pendingMousePanHorizontalOffset = _mousePanStartHorizontalOffset - delta.X;
        _pendingMousePanVerticalOffset = _mousePanStartVerticalOffset - delta.Y;

        if (_mousePanRenderOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending })
        {
            return;
        }

        _mousePanRenderOperation = Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Render,
            new Action(() => ApplyPendingMousePan(scrollViewer)));
    }

    private void ApplyPendingMousePan(ScrollViewer? scrollViewer = null)
    {
        _mousePanRenderOperation = null;
        if (!_isMousePanning || !SurfaceRoot.IsMouseCaptured)
        {
            return;
        }

        scrollViewer ??= FindParent<ScrollViewer>(SurfaceRoot);
        scrollViewer?.ScrollToHorizontalOffset(_pendingMousePanHorizontalOffset);
        scrollViewer?.ScrollToVerticalOffset(_pendingMousePanVerticalOffset);
    }

    internal bool AttachPanRenderingCache()
    {
        if (_panRenderingCacheActive)
        {
            return false;
        }

        _panRenderingCacheActive = PanRenderingCache.TryAttach(
            SurfaceRoot,
            Math.Max(0.1, (DataContext as ContinuousPageItemViewModel)?.DisplayScale ?? 1));
        return _panRenderingCacheActive;
    }

    internal void DetachPanRenderingCache()
    {
        if (!_panRenderingCacheActive)
        {
            return;
        }

        _panRenderingCacheActive = false;
        PanRenderingCache.Detach(SurfaceRoot);
    }

    private void CancelMousePan()
    {
        if (_mousePanRenderOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } operation)
        {
            operation.Abort();
        }

        _mousePanRenderOperation = null;
        var wasMousePanning = _isMousePanning;
        _isMousePanning = false;
        if (wasMousePanning)
        {
            // 只有页面拖动自己持有缓存时才撤销；虚拟化回收/滚轮滚动期间
            // 页面卸载不能顺手拆掉其他手势的滚动位图缓存。
            FindPdfWorkspace()?.EndContinuousPanRenderingCache();
        }

        _mousePanStart = default;
        _mousePanStartHorizontalOffset = 0;
        _mousePanStartVerticalOffset = 0;
        _pendingMousePanHorizontalOffset = 0;
        _pendingMousePanVerticalOffset = 0;
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var parent = VisualTreeHelper.GetParent(child);
        while (parent is not null)
        {
            if (parent is T match)
            {
                return match;
            }

            parent = VisualTreeHelper.GetParent(parent);
        }

        return null;
    }

    // ================================================================
    // Cursor probing (mouse hover for IBeam cursor)
    // ================================================================

    private async void SurfaceRoot_MouseEnter(object sender, MouseEventArgs e)
    {
        if (EditorViewModel?.InputTool == EditorToolKind.Comment || CommentHoverPreview.IsVisible)
        {
            UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
        }
        if (EditorViewModel is null ||
            DataContext is not ContinuousPageItemViewModel page ||
            EditorViewModel.InputTool != EditorToolKind.Select)
        {
            SurfaceRoot.Cursor = Cursors.Arrow;
            return;
        }

        await UpdateSelectableTextCursorAsync(e.GetPosition(SurfaceRoot));
    }

    private void SurfaceRoot_MouseLeave(object sender, MouseEventArgs e)
    {
        _registeredPdfWorkspace?.HideLinkHint();
        CancelCursorProbe();
        SurfaceRoot.Cursor = EditorViewModel?.InputTool == EditorToolKind.Select ? Cursors.Hand : Cursors.Arrow;
        CommentHoverPreview.Visibility = Visibility.Collapsed;
    }

    private async void SurfaceRoot_MouseMove(object sender, MouseEventArgs e)
    {
        if (EditorViewModel?.InputTool is (EditorToolKind.Pen or EditorToolKind.Highlighter) && !CommentHoverPreview.IsVisible)
        {
            return;
        }

        if (EditorViewModel?.InputTool == EditorToolKind.Comment || CommentHoverPreview.IsVisible)
        {
            UpdateCommentHoverPreview(e.GetPosition(SurfaceRoot));
        }
        if (_isSelecting || _isDrawingShape || _isDrawingLasso || _isMovingImage || _isResizingImage || _isRotatingImage)
        {
            return;
        }

        await UpdateSelectableTextCursorAsync(e.GetPosition(SurfaceRoot));
    }

    private CommentInlineSettingsPopover? _commentEditor;

    private CommentInlineSettingsPopover CommentInlineSettingsControl
    {
        get
        {
            if (_commentEditor is null)
            {
                _commentEditor = new CommentInlineSettingsPopover
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Focusable = true,
                };
                CommentInlineSettingsLayer.Children.Add(_commentEditor);
            }
            return _commentEditor;
        }
    }

    private void UpdateInlineCommentSettingsPosition()
    {
        var viewModel = EditorViewModel;
        var activeComment = viewModel?.ActiveComment;
        if (!CanHostInlineCommentSettingsPopup || activeComment is null)
        {
            if (viewModel?.IsInlineCommentSettingsOpen == true)
            {
                DebugLog.Write(
                    $"[CommentPopup] ContinuousPageSurface declines host: activeComment={activeComment?.Id ?? "none"}; " +
                    $"page={activeComment?.PageNumber.ToString() ?? "-"}; " +
                    $"surfacePage={(DataContext as ContinuousPageItemViewModel)?.PageNumber.ToString() ?? "-"}; " +
                    $"currentPage={viewModel.CurrentPageNumber}; mode={viewModel.PageDisplayMode}");
            }

            SetInlineCommentSettingsPopupOpen(false);
            return;
        }

        CommentInlineSettingsLayer.DataContext = viewModel;
        CommentInlineSettingsControl.DataContext = viewModel;

        var placementTarget = FindVisualChildren<Button>(CommentAnnotations)
            .FirstOrDefault(button =>
                button.Tag is string tag &&
                tag == "CommentAnnotationRoot" &&
                ReferenceEquals(button.DataContext, activeComment));
        if (placementTarget is null)
        {
            SetInlineCommentSettingsPopupOpen(false);
            return;
        }

        var available = GetCommentPanelAvailableSize();
        if (available.Width < 1 || available.Height < 1)
        {
            DebugLog.Write(
                $"[CommentPopup] ContinuousPageSurface panel deferred: page surface size is not available yet; " +
                $"page={(DataContext as ContinuousPageItemViewModel)?.PageNumber.ToString() ?? "-"}");
            return;
        }

        var panelSize = CommentPanelPlacement.FitPanelSize(available);
        CommentInlineSettingsControl.Width = panelSize.Width;
        CommentInlineSettingsControl.MinWidth = 0;
        CommentInlineSettingsControl.MaxWidth = panelSize.Width;
        CommentInlineSettingsControl.MaxHeight = panelSize.Height;

        var anchor = placementTarget.TranslatePoint(new Point(0, 0), CommentInlineSettingsLayer);
        var panelPosition = CommentPanelPlacement.PlacePanel(
            anchor,
            new Size(placementTarget.ActualWidth, placementTarget.ActualHeight),
            panelSize,
            available);
        CommentInlineSettingsControl.Margin = new Thickness(panelPosition.X, panelPosition.Y, 0, 0);

        DebugLog.Write(
            $"[CommentPopup] ContinuousPageSurface panel: page={(DataContext as ContinuousPageItemViewModel)?.PageNumber.ToString() ?? "-"}; " +
            $"anchor=({anchor.X:0},{anchor.Y:0}); position=({panelPosition.X:0},{panelPosition.Y:0}); " +
            $"size={panelSize.Width:0}x{panelSize.Height:0}; available={available.Width:0}x{available.Height:0}");
        SetInlineCommentSettingsPopupOpen(true);
    }

    private bool CanHostInlineCommentSettingsPopup =>
        EditorViewModel?.IsPdfDocument == true &&
        EditorViewModel.PageDisplayMode == PageDisplayMode.Continuous &&
        EditorViewModel.IsInlineCommentSettingsOpen &&
        DataContext is ContinuousPageItemViewModel page &&
        EditorViewModel.ActiveComment is { PageNumber: var pageNumber } &&
        pageNumber == page.PageNumber;

    /// <summary>
    /// The overlay is collapsed while the panel is closed, so measure the always-laid-out
    /// page surface instead of the layer itself.
    /// </summary>
    private Size GetCommentPanelAvailableSize()
    {
        if (CommentInlineSettingsLayer.Parent is FrameworkElement parent &&
            parent.ActualWidth > 0 && parent.ActualHeight > 0)
        {
            return new Size(parent.ActualWidth, parent.ActualHeight);
        }

        return new Size(Math.Max(0, SurfaceRoot.ActualWidth), Math.Max(0, SurfaceRoot.ActualHeight));
    }

    private void SetInlineCommentSettingsPopupOpen(bool isOpen)
    {
        var isCurrentlyOpen = CommentInlineSettingsLayer.Visibility == Visibility.Visible;
        if (isCurrentlyOpen == isOpen)
        {
            return;
        }

        DebugLog.Write(
            $"[CommentPopup] ContinuousPageSurface panel visible={isOpen}; " +
            $"page={(DataContext as ContinuousPageItemViewModel)?.PageNumber.ToString() ?? "-"}");
        CommentInlineSettingsLayer.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;

        if (isOpen)
        {
            Dispatcher.BeginInvoke(
                new Action(() => CommentInlineSettingsControl.FocusCommentEditor()),
                System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void CloseInlineCommentSettingsPopup(bool closeViewModel)
    {
        SetInlineCommentSettingsPopupOpen(false);
        if (closeViewModel && EditorViewModel?.IsInlineCommentSettingsOpen == true)
        {
            EditorViewModel.CloseInlineCommentSettings();
        }
    }

    private void CommentInlineSettingsBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        SetInlineCommentSettingsPopupOpen(false);
        EditorViewModel?.CloseInlineCommentSettings();
        e.Handled = true;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is null)
        {
            yield break;
        }

        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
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
    private void UpdateCommentHoverPreview(Point position)
    {
        if (EditorViewModel?.InputTool != EditorToolKind.Comment || !EditorViewModel.IsCommentHoverPreviewEnabled || SurfaceRoot.ActualWidth <= 0 || SurfaceRoot.ActualHeight <= 0)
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
            EditorViewModel.InputTool != EditorToolKind.Select)
        {
            SurfaceRoot.Cursor = Cursors.Arrow;
            return;
        }

        if (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
            ScanSelectionDrag.Hit(EditorViewModel, page.PageNumber, position, SurfaceRoot.RenderSize))
        {
            CancelCursorProbe();
            _lastProbePoint = new Point(double.NaN, double.NaN);
            _registeredPdfWorkspace?.HideLinkHint();
            SurfaceRoot.Cursor = Cursors.SizeAll;
            return;
        }

        if (_registeredPdfWorkspace?.ShowLinkHint(SurfaceRoot, page.PageNumber, position) == true || !EditorViewModel.CanSelectTextOnPage(page.PageNumber,page.HasNativeText))
        {
            CancelCursorProbe();
            _lastProbePoint = new Point(double.NaN, double.NaN);
            SurfaceRoot.Cursor = Cursors.Hand;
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
            await Task.Delay(TextCursorProbeDebounce, cancellationSource.Token).ConfigureAwait(true);
            cancellationSource.Token.ThrowIfCancellationRequested();
            var probeBounds = new Rect(position.X - 2, position.Y - 2, 4, 4);
            var hasText = await EditorViewModel.HasTextAtOnPageAsync(page.PageNumber, probeBounds,
                new Size(SurfaceRoot.ActualWidth, SurfaceRoot.ActualHeight), cancellationSource.Token);
            if (cancellationSource.IsCancellationRequested || !ReferenceEquals(page, DataContext) ||
                EditorViewModel?.InputTool != EditorToolKind.Select)
            {
                return;
            }

            SurfaceRoot.Cursor = hasText ? Cursors.IBeam : Cursors.Hand;
        }
        catch
        {
            if (!cancellationSource.IsCancellationRequested)
            {
                SurfaceRoot.Cursor = Cursors.Hand;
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
        FinishLassoMutationUndo();
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    // ================================================================
    // Lasso selection handles
    // ================================================================

    internal void UpdateLassoSelectionHandlesVisual()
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

        var visualBounds = GetSelectionVisualBounds(bounds);
        EditorViewModel?.SetEditableSelectionState(HasLassoSelection);

        UpdateSelectionBoxVisual(LassoSelectionBox, LassoSelectionBoxAccent, visualBounds);

        var centerX = visualBounds.Left + (visualBounds.Width / 2);
        var centerY = visualBounds.Top + (visualBounds.Height / 2);
        PositionLassoResizeHandle(LassoResizeHandleTopLeft, visualBounds.Left, visualBounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleTop, centerX, visualBounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleTopRight, visualBounds.Right, visualBounds.Top);
        PositionLassoResizeHandle(LassoResizeHandleRight, visualBounds.Right, centerY);
        PositionLassoResizeHandle(LassoResizeHandleBottomRight, visualBounds.Right, visualBounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleBottom, centerX, visualBounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleBottomLeft, visualBounds.Left, visualBounds.Bottom);
        PositionLassoResizeHandle(LassoResizeHandleLeft, visualBounds.Left, centerY);
    }

    private void ClearLassoSelectionHandlesVisual()
    {
        HideLassoSelectionHandles();
        EditorViewModel?.SetEditableSelectionState(false);
    }

    // Inactive or recycled surfaces only own their local ink and visuals.
    // They must not clear the selection belonging to the new active page.
    private void ResetPageSelection()
    {
        if (ContinuousHandwritingSurface.HasSelection) ContinuousHandwritingSurface.ClearInkSelection();
        if (LassoSelectionBox.Visibility != Visibility.Collapsed) HideLassoSelectionHandles();
    }

    private void HideLassoSelectionHandles()
    {
        HideLassoResizeHandle(LassoResizeHandleTopLeft);
        HideLassoResizeHandle(LassoResizeHandleTop);
        HideLassoResizeHandle(LassoResizeHandleTopRight);
        HideLassoResizeHandle(LassoResizeHandleRight);
        HideLassoResizeHandle(LassoResizeHandleBottomLeft);
        HideLassoResizeHandle(LassoResizeHandleBottom);
        HideLassoResizeHandle(LassoResizeHandleBottomRight);
        HideLassoResizeHandle(LassoResizeHandleLeft);
        LassoSelectionBox.Visibility = Visibility.Collapsed;
        LassoSelectionBoxAccent.Visibility = Visibility.Collapsed;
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

    private static void UpdateSelectionBoxVisual(Rectangle outline, Rectangle accent, Rect bounds)
    {
        outline.Visibility = Visibility.Visible;
        accent.Visibility = Visibility.Visible;
        Canvas.SetLeft(outline, bounds.Left);
        Canvas.SetTop(outline, bounds.Top);
        Canvas.SetLeft(accent, bounds.Left);
        Canvas.SetTop(accent, bounds.Top);
        outline.Width = Math.Max(1, bounds.Width);
        outline.Height = Math.Max(1, bounds.Height);
        accent.Width = Math.Max(1, bounds.Width);
        accent.Height = Math.Max(1, bounds.Height);
    }

    private static Rect GetSelectionVisualBounds(Rect bounds)
    {
        bounds.Inflate(6, 6);
        return bounds;
    }

    private void BeginLassoMutationUndo()
    {
        if (_lassoMutationUndoActive || EditorViewModel is null)
        {
            return;
        }

        _lassoMutationUndoActive = true;
        EditorViewModel.BeginInteractiveEdit();
        ContinuousHandwritingSurface.BeginEditGesture();
    }

    private void FinishLassoMutationUndo()
    {
        if (!_lassoMutationUndoActive)
        {
            return;
        }

        ContinuousHandwritingSurface.EndEditGesture(commitIfChanged: false);
        _lassoMutationUndoActive = false;
        EditorViewModel?.EndInteractiveEdit();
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

        var visualBounds = GetSelectionVisualBounds(bounds);
        // 选框命中必须“精准到线/手柄上”：
        // 角部 = 可见角手柄方块（12×12 可视 + 2px 容差）；边部 = 边线细带（±3px）。
        // 线内、线外一律不触发单向缩放，只有压在边线/角柄上才生效。
        const double handleHalf = 8;
        const double edgeBand = 3;
        var edgeL = visualBounds.Left;
        var edgeT = visualBounds.Top;
        var edgeR = visualBounds.Right;
        var edgeB = visualBounds.Bottom;
        var spanX = Math.Max(0, visualBounds.Width - (handleHalf * 2));
        var spanY = Math.Max(0, visualBounds.Height - (handleHalf * 2));

        var topLeft = new Rect(edgeL - handleHalf, edgeT - handleHalf, handleHalf * 2, handleHalf * 2);
        var topRight = new Rect(edgeR - handleHalf, edgeT - handleHalf, handleHalf * 2, handleHalf * 2);
        var bottomLeft = new Rect(edgeL - handleHalf, edgeB - handleHalf, handleHalf * 2, handleHalf * 2);
        var bottomRight = new Rect(edgeR - handleHalf, edgeB - handleHalf, handleHalf * 2, handleHalf * 2);
        var top = new Rect(edgeL + handleHalf, edgeT - edgeBand, spanX, edgeBand * 2);
        var bottom = new Rect(edgeL + handleHalf, edgeB - edgeBand, spanX, edgeBand * 2);
        var left = new Rect(edgeL - edgeBand, edgeT + handleHalf, edgeBand * 2, spanY);
        var right = new Rect(edgeR - edgeBand, edgeT + handleHalf, edgeBand * 2, spanY);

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

        var movedInkCount = ContinuousHandwritingSurface.MoveSelectedStrokes(displayDelta, recordHistory: false);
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

        var scaledInkCount = ContinuousHandwritingSurface.ScaleSelectedStrokes(scaleX, scaleY, pivotPoint, recordHistory: false);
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
        var isLassoTool = EditorViewModel?.InputTool == EditorToolKind.Lasso;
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

            current = InputTree.GetParent(current);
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

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private void CommentContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu contextMenu)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
            ConfigureCommentContextMenu(contextMenu);
        }
    }

    private void ConfigureCommentContextMenu(ContextMenu contextMenu)
    {
        // The built-in ContextMenuService owns opening the bubble menu (mouse, touch and
        // keyboard). Re-configuring the items here keeps the commands bound to the
        // annotation that the menu was actually opened for.
        if (EditorViewModel is null ||
            (contextMenu.PlacementTarget as FrameworkElement)?.DataContext is not CommentAnnotationViewModel comment)
        {
            DebugLog.Write(
                $"[CommentPopup] continuous menu opened without a comment target: viewModel={EditorViewModel is not null}; " +
                $"placementTarget={contextMenu.PlacementTarget?.GetType().Name ?? "null"}; " +
                $"dataContext={(contextMenu.PlacementTarget as FrameworkElement)?.DataContext?.GetType().Name ?? "null"}");
            return;
        }

        DebugLog.Write(
            $"[CommentPopup] continuous menu opened for id={comment.Id}; kind={comment.Kind}; " +
            $"textComment={comment.IsTextComment}; page={comment.PageNumber}; currentPage={EditorViewModel.CurrentPageNumber}");
        contextMenu.DataContext = comment;
        foreach (var menuItem in contextMenu.Items.OfType<MenuItem>())
        {
            switch (Convert.ToString(menuItem.Tag))
            {
                case "OpenComment":
                    menuItem.Command = EditorViewModel.OpenCommentCommand;
                    menuItem.CommandParameter = comment;
                    break;
                case "EditComment":
                    menuItem.Command = EditorViewModel.OpenInlineCommentSettingsCommand;
                    menuItem.CommandParameter = comment;
                    break;
                case "CopyComment":
                    menuItem.Command = EditorViewModel.CopyCommentTextCommand;
                    menuItem.CommandParameter = comment;
                    menuItem.IsEnabled = comment.IsTextComment;
                    break;
                case "CommentSettings":
                    menuItem.Command = EditorViewModel.OpenCommentSettingsCommand;
                    menuItem.CommandParameter = null;
                    break;
                case "DeleteComment":
                    menuItem.Command = EditorViewModel.RequestDeleteCommentCommand;
                    menuItem.CommandParameter = comment;
                    break;
            }
        }

        DebugLog.Write(
            "[CommentPopup] continuous menu items: " +
            string.Join("; ", contextMenu.Items.OfType<MenuItem>().Select(item =>
                $"{item.Tag}:cmd={item.Command is not null}:enabled={item.IsEnabled}")));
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
