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
    private int _pointerStrokeSession;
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
    private double _pendingPanX;
    private double _pendingPanY;
    private System.Windows.Threading.DispatcherOperation? _panRenderOperation;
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
    private bool _isApplyingLassoMutation;
    private bool _lassoMutationUndoActive;
    private bool _isPointerZooming;
    private System.Windows.Threading.DispatcherOperation? _pointerZoomOperation;
    private Point _pendingPointerZoomPoint;
    private Point _pendingPointerWorldPoint;
    private double _pendingPointerZoom;
    private readonly Dictionary<int, (TouchDevice Device, Point Position)> _pinchTouches = new();
    private bool _isPinchZooming;
    private bool _suppressTouchUntilAllUp;
    private double _pinchStartZoom;
    private double _pinchStartDistance;
    private System.Windows.Threading.DispatcherOperation? _pinchZoomOperation;
    private readonly Func<WhiteboardViewportSnapshot?> _viewportSnapshotProvider;
    private readonly Func<bool> _activeInkCommitProvider;
    private readonly Func<Point?> _pointerPositionProvider;
    private readonly Func<byte[]?> _selectedInkSnapshotProvider;
    private readonly Func<byte[], Point?, bool> _pasteInkProvider;
    private SmoothScrollController? _smoothScroll;
    private bool _panRenderingCacheActive;
    private readonly System.Windows.Threading.DispatcherTimer _panCacheReleaseTimer;

    public WhiteboardWorkspace()
    {
        _viewportSnapshotProvider = CaptureCurrentViewportSnapshot;
        _activeInkCommitProvider = FinalizeActiveInkSession;
        _pointerPositionProvider = GetPointerDisplayPosition;
        _selectedInkSnapshotProvider = () => InkLayer.GetSelectedStrokesSnapshot();
        _pasteInkProvider = (snapshot, center) => InkLayer.TryPasteStrokesSnapshot(snapshot, center);
        InitializeComponent();
        _panCacheReleaseTimer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        _panCacheReleaseTimer.Tick += (_, _) =>
        {
            _panCacheReleaseTimer.Stop();
            EndPanRenderingCache();
        };
        _smoothScroll = new SmoothScrollController(Viewport);
        _smoothScroll.AnimationStateChanged += (_, _) =>
        {
            if (_smoothScroll.IsAnimating)
            {
                BeginPanRenderingCache();
            }
            else
            {
                EndPanRenderingCache();
            }
        };
        InkLayer.InkChanged += InkLayer_InkChanged;
        InkLayer.InkEdited += InkLayer_InkEdited;
        // InkCanvas 收笔时可能把 StylusUp/MouseLeftButtonUp 标记为已处理，普通实例
        // 处理器收不到就永远不会进入笔画收尾——保护标志卡死后视口回写永久失效。
        // 这里用 handledEventsToo 冒泡兜底，保证任何输入路径都能收尾。
        AddHandler(Stylus.StylusUpEvent, new StylusEventHandler(World_StylusUp), handledEventsToo: true);
        AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(World_MouseLeftButtonUpCommitted), handledEventsToo: true);
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            ThemeManager.Shared.ThemeChanged += OnAppThemeChanged;
            InitializeCanvasAndRestoreViewport();
        };
        Unloaded += (_, _) =>
        {
            ThemeManager.Shared.ThemeChanged -= OnAppThemeChanged;
            // 只停动画、保留控制器实例：控件重新进入可视树（Loaded 不会重建它）后
            // 若实例被置空，滚轮会静默失效。
            _smoothScroll?.Stop();
            CloseInlineCommentSettingsPopup(closeViewModel: CanHostInlineCommentSettingsPopup);
            CancelActivePointerEdit();
            CancelPendingPointerZoom();
            CancelPendingPan();
        };
        SizeChanged += (_, _) =>
        {
            InitializeCanvasAndRestoreViewport();
            UpdateInlineCommentSettingsPosition();
        };
        IsVisibleChanged += (_, _) => UpdateInlineCommentSettingsPosition();
    }

    /// <summary>主题切换：白板背景/图案/批注画刷等派生外观统一重算（存储不动）。</summary>
    private void OnAppThemeChanged(object? sender, EventArgs e)
        => _viewModel?.RefreshThemeVisuals();

    private void InkLayer_InkChanged(object? sender, EventArgs e)
    {
        // 新增笔迹时只检查这一笔的包围盒是否碰到画布边缘；不再为每一笔
        // 扫描全部笔迹求内容边界（大图层下这是收笔卡顿的另一个来源）。
        if (InkLayer.LastInkChangeBounds is { } changedBounds)
        {
            GrowCanvasAndKeepViewportStable(changedBounds);
        }
        else
        {
            GrowCanvasAndKeepViewportStable();
        }

        if (_viewModel?.InputTool == EditorToolKind.Lasso)
        {
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private void InkLayer_InkEdited(object? sender, EventArgs e)
    {
        _viewModel?.MarkCurrentPageInkEdited();
    }

    public bool CanUndo => _viewModel?.CanUndo == true;
    public bool CanRedo => _viewModel?.CanRedo == true;
    public HandwritingDocumentState? CaptureCurrentHandwritingDocumentState()
        => _viewModel?.CaptureCurrentHandwritingDocumentState();

    public void RestoreHandwritingDocumentState(HandwritingDocumentState state)
        => _viewModel?.RestoreHandwritingDocumentState(state);

    public void Undo()
    {
        _viewModel?.Undo();
    }

    public void Redo()
    {
        _viewModel?.Redo();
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
        BeginPointerStroke();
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
        EndPointerStroke();
        InkLayer.EndEraserGesture();
        if (World.IsMouseCaptured)
        {
            World.ReleaseMouseCapture();
        }
    }

    public void BeginMouseLasso(Point point)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument != true)
        {
            return;
        }

        var lassoPoint = ClampWorldPoint(TranslatePoint(point, World));
        InkLayer.ClearInkSelection();
        _viewModel.ClearAnnotationSelections();
        _isDrawingLasso = true;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _lassoPoints.Clear();
        _lassoPoints.Add(lassoPoint);
        UpdateLassoDraftVisual();
        UpdateLassoLayerHitTesting();
        World.CaptureMouse();
    }

    public void ContinueMouseLasso(Point point)
    {
        if (!_isDrawingLasso || !World.IsMouseCaptured)
        {
            return;
        }

        var lassoPoint = ClampWorldPoint(TranslatePoint(point, World));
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
            var lassoEndPoint = ClampWorldPoint(TranslatePoint(finalPoint, World));
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoEndPoint) >= 4)
            {
                _lassoPoints.Add(lassoEndPoint);
            }
        }

        _isDrawingLasso = false;
        if (World.IsMouseCaptured)
        {
            World.ReleaseMouseCapture();
        }

        if (_lassoPoints.Count > 0 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
        {
            _lassoPoints.Add(_lassoPoints[0]);
        }

        var completedLasso = _lassoPoints.ToArray();
        InkLayer.SelectStrokesInsideLasso(completedLasso);
        _viewModel?.ApplyLassoSelection(completedLasso);
        ClearLassoDraftVisual();
        UpdateLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void BeginStylusEraser(Point point)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument != true)
        {
            return;
        }

        _isStylusErasing = true;
        BeginPointerStroke();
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
        EndPointerStroke();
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
            var deletedAnnotationCount = _viewModel.DeleteSelectedAnnotations(recordImageHistory: false);
            if (deletedInkCount == 0 && deletedAnnotationCount == 0)
            {
                FinishLassoMutationUndo();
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
            if (ReferenceEquals(_viewModel.ActiveInkCommitProvider, _activeInkCommitProvider))
            {
                _viewModel.ActiveInkCommitProvider = null;
            }
            if (ReferenceEquals(_viewModel.PointerPositionProvider, _pointerPositionProvider))
            {
                _viewModel.PointerPositionProvider = null;
            }
            if (ReferenceEquals(_viewModel.SelectedInkSnapshotProvider, _selectedInkSnapshotProvider))
            {
                _viewModel.SelectedInkSnapshotProvider = null;
            }
            if (ReferenceEquals(_viewModel.PasteInkProvider, _pasteInkProvider))
            {
                _viewModel.PasteInkProvider = null;
            }
        }
        _viewModel = e.NewValue as EditorViewModel;
        _firstStylusViewportStabilizationPending = true;
        _isStylusStrokeActive = false;
        ClearLassoDraftVisual();
        ClearLassoSelectionHandlesVisual();
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += ViewModelOnPropertyChanged;
            _viewModel.WhiteboardViewportSnapshotProvider = _viewportSnapshotProvider;
            _viewModel.ActiveInkCommitProvider = _activeInkCommitProvider;
            _viewModel.PointerPositionProvider = _pointerPositionProvider;
            _viewModel.SelectedInkSnapshotProvider = _selectedInkSnapshotProvider;
            _viewModel.PasteInkProvider = _pasteInkProvider;
        }
        UpdateInlineCommentSettingsPosition();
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

    /// <summary>
    /// 粘贴落点：指针在白板世界坐标系（批注基准坐标）中的位置；
    /// 指针不可识别/不在画布上时取当前视口中心（即屏幕所见的缩放中心）。
    /// 白板画布可向四周扩展、世界坐标远离原点，绝不能再夹回 [0,画布宽高]。
    /// </summary>
    private Point? GetPointerDisplayPosition()
    {
        try
        {
            if (World.IsMouseOver)
            {
                return Mouse.GetPosition(World);
            }

            return GetViewportWorldCenter();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>保存/恢复/关闭前提交当前“停顿成形”数位笔会话。</summary>
    private bool FinalizeActiveInkSession()
        => InkLayer.FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true);

    /// <summary>
    /// 输入仲裁入口：冲突手势启动前先收尾本笔。擦除类冲突工具传 discardInFlightInk=true，
    /// 进行中的笔迹直接丢弃，避免“擦除的同时又写了一笔”。
    /// </summary>
    public bool FinalizeActiveInkGesture(bool discardInFlightInk = false)
        => InkLayer.FinalizeActiveHoldToShapeSession(
            suppressUntilTipUp: true,
            discardInFlightInk: discardInFlightInk);

    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorViewModel.SelectedTool)
            or nameof(EditorViewModel.IsTemporaryEraserActive)
            or nameof(EditorViewModel.IsTemporarySelectionActive)
            or nameof(EditorViewModel.IsTemporaryLassoActive))
        {
            // 工具切换是擦除手势的硬边界：即使 Up 被驱动吞掉/捕获被夺走，
            // 也不能让旧的擦除状态跨工具存活。
            if (_isMouseErasing && _viewModel?.InputTool != EditorToolKind.Eraser)
            {
                EndMouseEraser();
            }
        }

        if (e.PropertyName is nameof(EditorViewModel.WhiteboardZoom)
            or nameof(EditorViewModel.WhiteboardCanvasWidth)
            or nameof(EditorViewModel.WhiteboardCanvasHeight))
        {
            // 滚动范围 = 画布 × 缩放。指针缩放期间同样要更新（下方
            // _isPointerZooming 的提前返回只跳过视口回中，不跳过范围更新）。
            UpdateWorldExtent();
        }

        if (e.PropertyName is nameof(EditorViewModel.SelectedTool)
            or nameof(EditorViewModel.IsTemporarySelectionActive)
            or nameof(EditorViewModel.IsTemporaryLassoActive))
        {
            UpdateLassoLayerHitTesting();
        }

        if (e.PropertyName == nameof(EditorViewModel.IsCommentHoverPreviewEnabled) &&
            _viewModel?.IsCommentHoverPreviewEnabled != true)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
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
        }

        if (e.PropertyName is nameof(EditorViewModel.IsInlineCommentSettingsOpen)
            or nameof(EditorViewModel.ActiveComment)
            or nameof(EditorViewModel.CurrentPageNumber)
            or nameof(EditorViewModel.IsWhiteboardDocument))
        {
            UpdateInlineCommentSettingsPosition();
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

        if (e.PropertyName == nameof(EditorViewModel.WhiteboardZoom))
        {
            // 缓存位图按建立时的缩放光栅化；缩放变化后比例已过期，立即移除。
            EndPanRenderingCache(force: true);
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
        if (_isRestoringViewport || _viewportRestorePending || _isStylusStrokeActive ||
            _viewModel?.IsWhiteboardDocument != true)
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
                if (_isStylusStrokeActive)
                {
                    // 排队期间开始了新笔画：Render 优先级高于输入，不能在两笔之间
                    // 移动视口（InkCanvas 会按新布局解析后续笔尖包，笔迹会畸变）。
                    // 模型与显示的对齐由笔画收尾的 SyncModelViewportFromActual 兜底。
                    return;
                }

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
        if (_panRenderingCacheActive && (e.HorizontalChange != 0 || e.VerticalChange != 0))
        {
            // 触控惯性等没有显式结束事件的滚动：滚动停止 400ms 后释放平移缓存。
            _panCacheReleaseTimer.Stop();
            _panCacheReleaseTimer.Start();
        }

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
                    if (_isStylusStrokeActive)
                    {
                        // 钳制回拉同样不能落在进行中的笔画中间；约束修正会在
                        // 笔画结束后的下一次 ScrollChanged 重新评估。
                        return;
                    }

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
        // 纯视口变化不触发恢复快照：每帧调度一次整文档序列化会把拖拽/书写拖垮。
        _viewModel.SetWhiteboardViewport(
            zoom,
            center.X,
            center.Y,
            markDirty: false,
            notifyViewportPosition: false);
    }

    private void InitializeCanvasAndRestoreViewport()
    {
        UpdateWorldExtent();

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

        BeginPointerStroke();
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

        EndPointerStroke();
    }

    /// <summary>
    /// 冒泡阶段的鼠标抬起：InkCanvas 在事件到达本层之前已提交笔迹（InkChanged →
    /// 画布扩容都已跑完），可以安全进入笔画收尾；隧道 Preview 阶段太早，不能在这里收尾。
    /// </summary>
    private void World_MouseLeftButtonUpCommitted(object sender, MouseButtonEventArgs e)
        => EndPointerStroke();

    /// <summary>
    /// 笔画开始（数位笔/触摸/鼠标书写、擦除）：冻结平滑滚动动画，并以显示层为准
    /// 把模型视口对齐到实际视口。书写期间 ScrollChanged 回写被屏蔽，若进入笔画时
    /// 模型中心已经漂移，笔末画布扩容的锚点补偿与排队的 RestoreViewport 都会按
    /// 过期中心回滚视口——这正是“写字跳屏”的来源。
    /// </summary>
    private void BeginPointerStroke()
    {
        if (_viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        _pointerStrokeSession++;
        _isStylusStrokeActive = true;
        _smoothScroll?.Stop();
        // 书写绝不能落在缓存位图上（否则实时笔迹被冻结到光栅图里）。
        EndPanRenderingCache(force: true);
        SyncModelViewportFromActual();
    }

    /// <summary>
    /// 笔画结束：延到 Input 优先级（布局/Render 队列之后）收尾，此时画布扩容的
    /// 滚动补偿已经生效，能读到补偿后的实际视口；再以它回写模型，消除笔画期间
    /// 被屏蔽的回写所积累的模型/显示漂移。会话号防止迟到的收尾误杀下一笔。
    /// </summary>
    private void EndPointerStroke()
    {
        if (!_isStylusStrokeActive)
        {
            return;
        }

        var session = _pointerStrokeSession;
        Dispatcher.BeginInvoke(() =>
        {
            if (session != _pointerStrokeSession || !_isStylusStrokeActive)
            {
                return;
            }

            _isStylusStrokeActive = false;
            SyncModelViewportFromActual();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>显示层为准：把模型视口中心写成当前实际视口中心（不滚动、不触发属性通知）。</summary>
    private void SyncModelViewportFromActual()
    {
        if (_viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        var viewportSize = GetViewportDisplaySize();
        if (viewportSize.Width <= 0 || viewportSize.Height <= 0)
        {
            return;
        }

        var center = GetViewportWorldCenter();
        _viewModel.SetWhiteboardViewport(
            Math.Max(0.1, _viewModel.WhiteboardZoom),
            center.X,
            center.Y,
            markDirty: false,
            notifyViewportPosition: false);
    }

    private bool TryRestoreInitialViewportImmediately()
    {
        if (_viewModel?.IsWhiteboardDocument != true || _isStylusStrokeActive)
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

    /// <summary>
    /// World 用 RenderTransform 缩放（不占布局空间），滚动范围因此必须由
    /// WorldExtent 显式给出：画布世界尺寸 × 当前缩放。四周再留出一个视口的
    /// 空白——贴边缩放的锚点换算需要负向滚动余量，否则 ScrollViewer 把偏移钳到
    /// 边界后锚点丢失，表现为“缩放到某个阈值后内容整体移位/跑出视野”。
    /// </summary>
    private void UpdateWorldExtent()
    {
        var zoom = _viewModel is null ? 1.0 : Math.Max(0.1, _viewModel.WhiteboardZoom);
        var width = _viewModel?.WhiteboardCanvasWidth ?? 0;
        var height = _viewModel?.WhiteboardCanvasHeight ?? 0;

        var viewport = GetViewportDisplaySize();
        var padX = Math.Max(0, viewport.Width);
        var padY = Math.Max(0, viewport.Height);
        World.Margin = new Thickness(padX, padY, padX, padY);
        WorldExtent.Width = Math.Max(0, width * zoom) + (padX * 2);
        WorldExtent.Height = Math.Max(0, height * zoom) + (padY * 2);
    }

    private void Viewport_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument != true)
        {
            return;
        }

        _pinchTouches[e.TouchDevice.Id] = (e.TouchDevice, e.GetTouchPoint(Viewport).Position);
        if (_pinchTouches.Count == 2)
        {
            BeginPinchZoom();
            e.Handled = true;
            return;
        }

        if (_isPinchZooming || _suppressTouchUntilAllUp)
        {
            e.Handled = true;
        }
    }

    private void Viewport_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_pinchTouches.TryGetValue(e.TouchDevice.Id, out var tracked))
        {
            return;
        }

        var position = e.GetTouchPoint(Viewport).Position;
        _pinchTouches[e.TouchDevice.Id] = (tracked.Device, position);

        if (_isPinchZooming && _pinchTouches.Count >= 2)
        {
            QueuePinchZoom();
            e.Handled = true;
            return;
        }

        if (_isPinchZooming || _suppressTouchUntilAllUp)
        {
            e.Handled = true;
        }
    }

    private void Viewport_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_pinchTouches.Remove(e.TouchDevice.Id))
        {
            return;
        }

        if (_isPinchZooming)
        {
            if (_pinchTouches.Count < 2)
            {
                EndPinchZoom();
            }

            e.Handled = true;
            return;
        }

        if (_suppressTouchUntilAllUp)
        {
            if (_pinchTouches.Count == 0)
            {
                _suppressTouchUntilAllUp = false;
            }

            e.Handled = true;
        }
    }

    private void Viewport_LostTouchCapture(object sender, TouchEventArgs e)
    {
        if (_isPinchZooming)
        {
            EndPinchZoom();
        }
    }

    private void BeginPinchZoom()
    {
        var points = _pinchTouches.Values.Select(entry => entry.Position).ToArray();
        _pinchStartDistance = Math.Max(1, Distance(points[0], points[1]));
        _pinchStartZoom = Math.Max(0.0001, _viewModel?.WhiteboardZoom ?? 1);

        // 结束单指形状/评论放置，避免第二根手指被当成形状终点。
        _isDrawingShape = false;
        _shapeTouchDevice = null;
        ShapeDraft.Visibility = Visibility.Collapsed;
        _isPlacingComment = false;
        if (World.IsMouseCaptured)
        {
            World.ReleaseMouseCapture();
        }

        _isPinchZooming = true;
        _suppressTouchUntilAllUp = true;
        // 暂停 ScrollViewer 原生触控平移，避免和自定义捏合同时改偏移。
        Viewport.PanningMode = PanningMode.None;
        foreach (var entry in _pinchTouches.Values)
        {
            try
            {
                Viewport.CaptureTouch(entry.Device);
            }
            catch
            {
            }
        }
    }

    private void QueuePinchZoom()
    {
        if (_viewModel is null)
        {
            return;
        }

        var points = _pinchTouches.Values.Select(entry => entry.Position).ToArray();
        var center = new Point((points[0].X + points[1].X) * 0.5, (points[0].Y + points[1].Y) * 0.5);
        var distance = Distance(points[0], points[1]);
        if (distance < 1)
        {
            return;
        }

        _pendingPointerZoomPoint = center;
        _pendingPointerWorldPoint = Viewport.TranslatePoint(center, World);
        _pendingPointerZoom = Math.Clamp(_pinchStartZoom * (distance / _pinchStartDistance), 0.1, 8);

        if (_pinchZoomOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending })
        {
            return;
        }

        _pinchZoomOperation = Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (_viewModel is null || !_isPinchZooming)
                {
                    return;
                }

                _isPointerZooming = true;
                _isRestoringViewport = true;
                var currentCenter = GetViewportWorldCenter();
                _viewModel.SetWhiteboardViewport(
                    _pendingPointerZoom,
                    currentCenter.X,
                    currentCenter.Y,
                    notifyViewportPosition: false);
                Viewport.UpdateLayout();
                ScrollWorldPointToViewportPoint(_pendingPointerWorldPoint, _pendingPointerZoomPoint);
                var nextCenter = GetViewportWorldCenter();
                _viewModel.SetWhiteboardViewport(
                    _pendingPointerZoom,
                    nextCenter.X,
                    nextCenter.Y,
                    notifyViewportPosition: false);
            }
            finally
            {
                _pinchZoomOperation = null;
                _isRestoringViewport = false;
                _isPointerZooming = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void EndPinchZoom()
    {
        _isPinchZooming = false;
        Viewport.PanningMode = PanningMode.Both;
        if (_pinchZoomOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } operation)
        {
            operation.Abort();
        }

        _pinchZoomOperation = null;
        foreach (var entry in _pinchTouches.Values)
        {
            try
            {
                Viewport.ReleaseTouchCapture(entry.Device);
            }
            catch
            {
            }
        }

        if (_pinchTouches.Count == 0)
        {
            _suppressTouchUntilAllUp = false;
        }
    }

    private static double Distance(Point first, Point second)
        => Math.Sqrt(Math.Pow(first.X - second.X, 2) + Math.Pow(first.Y - second.Y, 2));

    private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            ScrollWhiteboardWheel(-e.Delta, 0);
            return;
        }

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            // 无修饰键：平滑滚动（默认滚轮“每格一跳”是滚动生硬的来源）。
            e.Handled = true;
            ScrollWhiteboardWheel(0, -e.Delta);
            return;
        }
        // 缩放期间停止滚轮动画：旧动画会在缩放后继续推进偏移，
        // 与锚点补偿互相拉扯，表现为内容缺角/跳动。
        _smoothScroll?.Stop();
        var pointer = e.GetPosition(Viewport);
        var pointerWorld = Viewport.TranslatePoint(pointer, World);
        var oldZoom = _pointerZoomOperation is null ? _viewModel.WhiteboardZoom : _pendingPointerZoom;
        var nextZoom = Math.Clamp(oldZoom * (e.Delta > 0 ? 1.12 : 1 / 1.12), 0.1, 8);
        _pendingPointerZoomPoint = pointer;
        _pendingPointerWorldPoint = pointerWorld;
        _pendingPointerZoom = nextZoom;
        _isPointerZooming = true;
        _isRestoringViewport = true;
        _pointerZoomOperation ??= Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var currentCenter = GetViewportWorldCenter();
                _viewModel.SetWhiteboardViewport(
                    _pendingPointerZoom,
                    currentCenter.X,
                    currentCenter.Y,
                    notifyViewportPosition: false);
                Viewport.UpdateLayout();
                ScrollWorldPointToViewportPoint(_pendingPointerWorldPoint, _pendingPointerZoomPoint);
                var nextCenter = GetViewportWorldCenter();
                _viewModel.SetWhiteboardViewport(
                    _pendingPointerZoom,
                    nextCenter.X,
                    nextCenter.Y,
                    notifyViewportPosition: false);
            }
            finally
            {
                _pointerZoomOperation = null;
                _isRestoringViewport = false;
                _isPointerZooming = false;
            }
        }, System.Windows.Threading.DispatcherPriority.Render);
        e.Handled = true;
    }

    /// <summary>
    /// 滚轮滚动：笔画进行中直接落偏移（平滑动画的每一帧都会在笔下移动页面，
    /// 书写期间的位移又被 ScrollChanged 屏蔽、不会回写模型，事后必然以跳屏偿还）；
    /// 未书写时保持平滑动画。
    /// </summary>
    private void ScrollWhiteboardWheel(double deltaX, double deltaY)
    {
        if (_isStylusStrokeActive)
        {
            _smoothScroll?.ScrollByNow(deltaX, deltaY);
        }
        else
        {
            _smoothScroll?.ScrollBy(deltaX, deltaY);
        }
    }

    public void ScrollHorizontalBy(double delta)
    {
        ScrollWhiteboardWheel(delta, 0);
    }

    private void CancelPendingPointerZoom()
    {
        if (_pointerZoomOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } operation)
        {
            operation.Abort();
        }

        _pointerZoomOperation = null;
        _isPointerZooming = false;
        _isRestoringViewport = false;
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
        // 程序化定位优先于滚轮动画：恢复/扩容补偿/缩放锚定期间不让旧动画目标拉回视口。
        _smoothScroll?.Stop();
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
        _smoothScroll?.Stop();
        _isPanning = true;
        BeginPanRenderingCache();
        _panButton = e.ChangedButton;
        _panStart = e.GetPosition(Viewport);
        _panStartX = Viewport.HorizontalOffset;
        _panStartY = Viewport.VerticalOffset;
        _pendingPanX = _panStartX;
        _pendingPanY = _panStartY;
        Viewport.CaptureMouse();
        Cursor = Cursors.ScrollAll;
        e.Handled = true;
    }

    private void BeginMousePan(Point position)
    {
        _isPanning = true;
        BeginPanRenderingCache();
        _panButton = MouseButton.Left;
        _panStart = position;
        _panStartX = Viewport.HorizontalOffset;
        _panStartY = Viewport.VerticalOffset;
        _pendingPanX = _panStartX;
        _pendingPanY = _panStartY;
        Viewport.CaptureMouse();
        Cursor = Cursors.ScrollAll;
    }

    private void Viewport_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning || !Viewport.IsMouseCaptured) return;
        var point = e.GetPosition(Viewport);
        QueuePan(point);
        e.Handled = true;
    }

    private void Viewport_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning || e.ChangedButton != _panButton) return;
        ApplyPendingPan();
        _isPanning = false;
        EndPanRenderingCache();
        _panButton = MouseButton.Left;
        Viewport.ReleaseMouseCapture();
        Cursor = _viewModel?.InputTool == EditorToolKind.Select ? Cursors.Hand : Cursors.Arrow;
        e.Handled = true;
    }

    private void Viewport_LostMouseCapture(object sender, MouseEventArgs e)
        => CancelPendingPan();

    private void QueuePan(Point point)
    {
        _pendingPanX = _panStartX - (point.X - _panStart.X);
        _pendingPanY = _panStartY - (point.Y - _panStart.Y);

        if (_panRenderOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending })
        {
            return;
        }

        _panRenderOperation = Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Render,
            new Action(ApplyPendingPan));
    }

    private void ApplyPendingPan()
    {
        _panRenderOperation = null;
        if (!_isPanning || !Viewport.IsMouseCaptured)
        {
            return;
        }

        Viewport.ScrollToHorizontalOffset(_pendingPanX);
        Viewport.ScrollToVerticalOffset(_pendingPanY);
    }

    /// <summary>
    /// 拖拽平移期间把整个世界内容缓存为位图：ScrollViewer 改变偏移时会对内容重新
    /// 布局/重绘，笔迹一多（实测 1302 条）平移掉到 ~28fps；缓存后平移只是位图位移。
    /// 在按下时建立（光栅化发生在“按下但尚未拖动”的间隙），抬起/取消时移除。
    /// </summary>
    private void BeginPanRenderingCache()
    {
        if (_panRenderingCacheActive || _viewModel?.IsWhiteboardDocument != true)
        {
            return;
        }

        _panRenderingCacheActive = PanRenderingCache.TryAttach(
            World,
            Math.Max(0.1, _viewModel.WhiteboardZoom));
    }

    private void EndPanRenderingCache(bool force = false)
    {
        if (!_panRenderingCacheActive || (_isPanning && !force))
        {
            return;
        }

        _panRenderingCacheActive = false;
        PanRenderingCache.Detach(World);
    }

    private void CancelPendingPan()
    {
        if (_panRenderOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } operation)
        {
            operation.Abort();
        }

        _panRenderOperation = null;
        _isPanning = false;
        EndPanRenderingCache();
        _panStart = default;
        _panStartX = 0;
        _panStartY = 0;
        _pendingPanX = 0;
        _pendingPanY = 0;
    }

    private void World_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 每次按下落一行：若“看似套索的拖动”来自这里，inputTool 会直接暴露。
        DebugLog.Write($"[World] leftDown inputTool={_viewModel?.InputTool}");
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

            if (_viewModel.InputTool == EditorToolKind.Lasso)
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

            if (_viewModel.InputTool == EditorToolKind.Select)
            {
                BeginMousePan(e.GetPosition(Viewport));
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
        else if (_viewModel.InputTool == EditorToolKind.Eraser)
        {
            // 数位笔的橡皮擦由 InkLayer 的 PreviewStylusDown/Up 自行处理；这里收到的
            // MouseLeftButtonDown 往往是笔尖提升出来的。若再开一条工作区鼠标擦除，
            // 抬笔后提升鼠标 Up 可能不再送达，_isMouseErasing 与擦除批次会永久残留，
            // 之后切回任何书写工具都表现为“边写边擦”。只让真实鼠标走这条路径。
            if (e.StylusDevice is null)
            {
                BeginMouseEraser(point);
                e.Handled = true;
            }
        }
        else
        {
            // 书写工具（铅笔/荧光笔）下用鼠标拖写与数位笔同权，纳入笔画保护；
            // 否则鼠标书写期间 ScrollChanged 回写不被屏蔽，钳制/恢复逻辑会在笔下回拉视口。
            BeginPointerStroke();
        }
    }

    private void World_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(World));
        if (_isMouseErasing)
        {
            if (!World.IsMouseCaptured)
            {
                // 捕获已丢失就说明这次擦除不可能再收到配对的 Up，立即收尾；
                // 否则移动事件会一直按擦除路径删除内容。
                EndMouseEraser();
            }
            else
            {
                ContinueMouseEraser(e.GetPosition(World));
                e.Handled = true;
                return;
            }
        }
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
        if (_isMouseErasing)
        {
            // 不要求 World.IsMouseCaptured：捕获可能在 Up 之前被别的输入夺走，
            // 这时仍然必须结束擦除批次，否则后续书写会继承擦除状态。
            EndMouseEraser();
            e.Handled = true;
            return;
        }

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
    {
        UpdateCommentHoverPreview(e.GetPosition(World));
        if (!_isPanning)
        {
            Cursor = _viewModel?.InputTool == EditorToolKind.Select ? Cursors.Hand : Cursors.Arrow;
        }
    }

    private void World_MouseLeave(object sender, MouseEventArgs e)
    {
        CommentHoverPreview.Visibility = Visibility.Collapsed;
        if (!_isPanning)
        {
            Cursor = Cursors.Arrow;
        }
    }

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

    private void UpdateInlineCommentSettingsPosition()
    {
        var viewModel = _viewModel;
        var activeComment = viewModel?.ActiveComment;
        if (!CanHostInlineCommentSettingsPopup || activeComment is null)
        {
            if (viewModel?.IsInlineCommentSettingsOpen == true)
            {
                DebugLog.Write(
                    $"[CommentPopup] WhiteboardWorkspace declines host: activeComment={activeComment?.Id ?? "none"}; " +
                    $"page={activeComment?.PageNumber.ToString() ?? "-"}; currentPage={viewModel.CurrentPageNumber}; " +
                    $"whiteboard={viewModel.IsWhiteboardDocument}");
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
            DebugLog.Write("[CommentPopup] WhiteboardWorkspace panel deferred: workspace size is not available yet");
            return;
        }

        var panelSize = CommentPanelPlacement.FitPanelSize(available);
        CommentInlineSettingsControl.Width = panelSize.Width;
        CommentInlineSettingsControl.MinWidth = 0;
        CommentInlineSettingsControl.MaxWidth = panelSize.Width;
        CommentInlineSettingsControl.MaxHeight = panelSize.Height;

        // TranslatePoint walks the zoomed world transform, so the panel still lands next to
        // the bubble at any whiteboard zoom.
        var anchor = placementTarget.TranslatePoint(new Point(0, 0), CommentInlineSettingsLayer);
        var panelPosition = CommentPanelPlacement.PlacePanel(
            anchor,
            new Size(placementTarget.ActualWidth, placementTarget.ActualHeight),
            panelSize,
            available);
        CommentInlineSettingsControl.Margin = new Thickness(panelPosition.X, panelPosition.Y, 0, 0);

        DebugLog.Write(
            $"[CommentPopup] WhiteboardWorkspace panel: anchor=({anchor.X:0},{anchor.Y:0}); " +
            $"position=({panelPosition.X:0},{panelPosition.Y:0}); size={panelSize.Width:0}x{panelSize.Height:0}; " +
            $"available={available.Width:0}x{available.Height:0}; zoom={viewModel?.WhiteboardZoom:0.##}");
        SetInlineCommentSettingsPopupOpen(true);
    }

    private bool CanHostInlineCommentSettingsPopup =>
        _viewModel?.IsWhiteboardDocument == true &&
        _viewModel.IsInlineCommentSettingsOpen &&
        _viewModel.ActiveComment is { PageNumber: var pageNumber } &&
        pageNumber == _viewModel.CurrentPageNumber;

    /// <summary>
    /// The overlay is collapsed while the panel is closed, so measure the always-laid-out
    /// parent element instead of the layer itself.
    /// </summary>
    private Size GetCommentPanelAvailableSize()
    {
        if (CommentInlineSettingsLayer.Parent is FrameworkElement parent &&
            parent.ActualWidth > 0 && parent.ActualHeight > 0)
        {
            return new Size(parent.ActualWidth, parent.ActualHeight);
        }

        return new Size(Math.Max(0, ActualWidth), Math.Max(0, ActualHeight));
    }

    private void SetInlineCommentSettingsPopupOpen(bool isOpen)
    {
        var isCurrentlyOpen = CommentInlineSettingsLayer.Visibility == Visibility.Visible;
        if (isCurrentlyOpen == isOpen)
        {
            return;
        }

        DebugLog.Write($"[CommentPopup] WhiteboardWorkspace panel visible={isOpen}");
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
        if (closeViewModel && _viewModel?.IsInlineCommentSettingsOpen == true)
        {
            _viewModel.CloseInlineCommentSettings();
        }
    }

    private void CommentInlineSettingsBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        SetInlineCommentSettingsPopupOpen(false);
        _viewModel?.CloseInlineCommentSettings();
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
    private void UpdateCommentHoverPreview(Point point)
    {
        if (_viewModel?.InputTool != EditorToolKind.Comment || !_viewModel.IsCommentHoverPreviewEnabled)
        {
            CommentHoverPreview.Visibility = Visibility.Collapsed;
            return;
        }

        // The preview lives inside the zoomed world and previews a document sized bubble, so
        // it uses the same world size the new comment will get.
        var markerSize = CommentAnnotationViewModel.DefaultMarkerSize;
        CommentHoverPreview.Width = markerSize;
        CommentHoverPreview.Height = markerSize;
        Canvas.SetLeft(CommentHoverPreview, point.X - (markerSize / 2));
        Canvas.SetTop(CommentHoverPreview, point.Y - (markerSize / 2));
        CommentHoverPreview.Visibility = Visibility.Visible;
    }

    private void World_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        // 触控平移走 ScrollViewer 原生惯性；先冻结滚轮动画，避免两股滚动互相拉扯。
        _smoothScroll?.Stop();
        if (_viewModel?.InputTool == EditorToolKind.Select)
        {
            // 选择工具下触控拖动即平移：提前建立渲染缓存，惯性结束后由释放计时器撤销。
            BeginPanRenderingCache();
        }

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

    private Point ClampWorldPoint(Point point)
    {
        var maxX = Math.Max(0, World.ActualWidth);
        var maxY = Math.Max(0, World.ActualHeight);
        return new Point(
            Math.Clamp(point.X, 0, maxX),
            Math.Clamp(point.Y, 0, maxY));
    }

    private void UpdateLassoLayerHitTesting()
    {
        var isSelectionTool = _viewModel?.InputTool is EditorToolKind.Select or EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isSelectionTool;
        if (isSelectionTool)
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
        // 擦除同样依赖鼠标捕获；失去捕获后不可能再收到配对的 Up，
        // 必须在这里结束，否则 _isErasingStrokeBatch 会让之后每一笔都被当成幽灵笔迹删除。
        if (_isMouseErasing)
        {
            EndMouseEraser();
        }

        // 捕获丢失时可能收不到 MouseLeftButtonUp：兜底收尾，避免笔画保护标志卡死。
        EndPointerStroke();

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

    private void World_LostTouchCapture(object sender, TouchEventArgs e)
        => CancelActivePointerEdit();

    private void CancelActivePointerEdit()
    {
        if (_isMouseErasing)
        {
            EndMouseEraser();
        }

        CancelPendingPan();

        if (_isScalingLassoSelection || _isMovingLassoSelection || _lassoMutationUndoActive)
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
        _isPlacingComment = false;
        _isStylusPlacingComment = false;
        _activeCommentStylusDevice = null;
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

    private bool _selectionHandlesLogShown;

    private void UpdateLassoSelectionHandlesVisual()
    {
        var bounds = GetSelectedContentBounds();
        var shown = !bounds.IsEmpty && bounds.Width >= 1 && bounds.Height >= 1;
        if (shown != _selectionHandlesLogShown)
        {
            // 选框/句柄可见性翻转即落盘：与 [Selection] 调用链交叉定位选区来源。
            _selectionHandlesLogShown = shown;
            DebugLog.Write($"[Selection] handles {(shown ? "shown" : "hidden")}; inputTool={_viewModel?.InputTool}");
        }

        if (!shown)
        {
            ClearLassoSelectionHandlesVisual();
            return;
        }

        var visualBounds = GetSelectionVisualBounds(bounds);
        _viewModel?.SetEditableSelectionState(HasLassoSelection);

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

    private static Rect GetSelectionVisualBounds(Rect bounds)
    {
        bounds.Inflate(6, 6);
        return bounds;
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
            UpdateLassoSelectionHandlesVisual();
        }
    }

    private void BeginLassoMutationUndo()
    {
        if (_isApplyingLassoMutation || _lassoMutationUndoActive || _viewModel is null)
        {
            return;
        }

        _lassoMutationUndoActive = true;
        _viewModel.BeginInteractiveEdit();
        InkLayer.BeginEditGesture();
    }

    private void FinishLassoMutationUndo()
    {
        if (!_lassoMutationUndoActive)
        {
            return;
        }

        InkLayer.EndEditGesture(commitIfChanged: false);
        _lassoMutationUndoActive = false;
        _viewModel?.EndInteractiveEdit();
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
        if (_viewModel is null ||
            (contextMenu.PlacementTarget as FrameworkElement)?.DataContext is not CommentAnnotationViewModel comment)
        {
            DebugLog.Write(
                $"[CommentPopup] whiteboard menu opened without a comment target: viewModel={_viewModel is not null}; " +
                $"placementTarget={contextMenu.PlacementTarget?.GetType().Name ?? "null"}; " +
                $"dataContext={(contextMenu.PlacementTarget as FrameworkElement)?.DataContext?.GetType().Name ?? "null"}");
            return;
        }

        DebugLog.Write(
            $"[CommentPopup] whiteboard menu opened for id={comment.Id}; kind={comment.Kind}; " +
            $"textComment={comment.IsTextComment}; page={comment.PageNumber}; currentPage={_viewModel.CurrentPageNumber}");
        contextMenu.DataContext = comment;
        foreach (var menuItem in contextMenu.Items.OfType<MenuItem>())
        {
            switch (Convert.ToString(menuItem.Tag))
            {
                case "OpenComment":
                    menuItem.Command = _viewModel.OpenCommentCommand;
                    menuItem.CommandParameter = comment;
                    break;
                case "EditComment":
                    menuItem.Command = _viewModel.OpenInlineCommentSettingsCommand;
                    menuItem.CommandParameter = comment;
                    break;
                case "CopyComment":
                    menuItem.Command = _viewModel.CopyCommentTextCommand;
                    menuItem.CommandParameter = comment;
                    menuItem.IsEnabled = comment.IsTextComment;
                    break;
                case "CommentSettings":
                    menuItem.Command = _viewModel.OpenCommentSettingsCommand;
                    menuItem.CommandParameter = null;
                    break;
                case "DeleteComment":
                    menuItem.Command = _viewModel.RequestDeleteCommentCommand;
                    menuItem.CommandParameter = comment;
                    break;
            }
        }

        DebugLog.Write(
            "[CommentPopup] whiteboard menu items: " +
            string.Join("; ", contextMenu.Items.OfType<MenuItem>().Select(item =>
                $"{item.Tag}:cmd={item.Command is not null}:enabled={item.IsEnabled}")));
    }
}
