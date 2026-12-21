using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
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
    private readonly Func<bool> _activeInkCommitProvider;
    private readonly Func<Point?> _pointerPositionProvider;
    private readonly Func<byte[]?> _selectedInkSnapshotProvider;
    private readonly Func<byte[], Point?, bool> _pasteInkProvider;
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
    private bool _isMousePanning;
    private Point _mousePanStart;
    private double _mousePanStartHorizontalOffset;
    private double _mousePanStartVerticalOffset;
    private double _pendingMousePanHorizontalOffset;
    private double _pendingMousePanVerticalOffset;
    private System.Windows.Threading.DispatcherOperation? _mousePanRenderOperation;
    private bool _isStylusErasing;
    private ContinuousPageSurface? _activeContinuousStylusEraserSurface;
    private ContinuousPageSurface? _activeContinuousEraserSurface;
    private ContinuousPageSurface? _activeContinuousLassoSurface;
    private string _activeImageResizeHandle = string.Empty;
    private Point _imageInteractionStart;
    private Point _selectionStart;
    private Point _shapeStart;
    private Point _lassoMoveStart;
    private Point _lassoScalePivot;
    private Point _lassoScaleLastPoint;
    private LassoResizeHandleKind _activeLassoResizeHandle = LassoResizeHandleKind.None;
    private readonly List<Point> _lassoPoints = new();
    private bool _lassoMutationUndoActive;
    private TouchDevice? _activePageTouchDevice;
    private readonly Dictionary<int, (TouchDevice Device, Point Position)> _pagePinchTouches = new();
    private bool _isPinchZooming;
    private bool _suppressPageTouchUntilAllUp;
    private double _pinchStartZoom;
    private double _pinchStartDistance;
    private Point _pinchStartCenter;
    private Point _pinchLastCenter;
    private CancellationTokenSource? _textCursorProbeCancellationSource;
    private Point _lastTextCursorProbePoint = new(double.NaN, double.NaN);
    internal PageVirtualizingStackPanel? PageStack { get; set; }
    internal bool IsApplyingPageZoom => _hasPendingZoomAnchor;
    private bool _isSyncingContinuousCurrentPage;
    private System.Windows.Threading.DispatcherOperation? _continuousSyncOperation;
    private bool _isScrollingContinuousIntoView;
    private System.Windows.Threading.DispatcherOperation? _continuousNavigation;
    private bool _isContinuousScrollSyncChangingPage;
    private bool _suppressContinuousScrollIntoViewForPointerInput;
    private bool _panRenderingCacheActive;
    private readonly List<ContinuousPageSurface> _continuousPanCacheSurfaces = new();
    // 已实页容器登记表：滚动同步/缩放锚点/平移缓存都只遍历这批页面，
    // 不再每帧递归整棵视觉树（连续页多时那是滚动掉帧的主要来源之一）。
    private readonly List<ContinuousPageSurface> _realizedContinuousSurfaces = new();
    private System.Windows.Threading.DispatcherTimer? _scrollRenderingCacheReleaseTimer;
    private const int ScrollRenderingCacheReleaseDelayMilliseconds = 450;
    private System.Windows.Threading.DispatcherOperation? _zoomScrollSyncResetOperation;
    private bool _hasPendingZoomAnchor;
    private double _lastKnownPageScale = 1.0;
    private FrameworkElement? _zoomPaper;
    private PageZoomAnchor _zoomAnchor;
    private Point _zoomTarget;
    private System.Windows.Threading.DispatcherOperation? _zoomAnchorOperation;
    private SmoothScrollController? _smoothScroll;
    private int _pointerRequest;
    private static readonly TimeSpan TextCursorProbeDebounce = TimeSpan.FromMilliseconds(32);

    public PdfWorkspace()
    {
        _activeInkCommitProvider = FinalizeActiveInkSession;
        _pointerPositionProvider = GetPointerDisplayPosition;
        _selectedInkSnapshotProvider = () => GetActiveHandwritingLayer()?.GetSelectedStrokesSnapshot();
        _pasteInkProvider = (snapshot, center) =>
            GetActiveHandwritingLayer()?.TryPasteStrokesSnapshot(snapshot, center) == true;
        InitializeComponent();
        _smoothScroll = new SmoothScrollController(PageScrollViewer);
        _smoothScroll.AnimationStateChanged += OnSmoothScrollAnimationStateChanged;
        _scrollRenderingCacheReleaseTimer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(ScrollRenderingCacheReleaseDelayMilliseconds),
        };
        _scrollRenderingCacheReleaseTimer.Tick += (_, _) =>
        {
            _scrollRenderingCacheReleaseTimer?.Stop();
            EndScrollRenderingCaches();
        };
        HandwritingSurface.InkEdited += HandwritingSurface_InkEdited;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateViewportFitScale();
    }

    private void HandwritingSurface_InkEdited(object? sender, EventArgs e)
    {
        _viewModel?.MarkCurrentPageInkEdited();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 标签切回时 DataContext 可能未变，重新订阅卸载时断开的缩放通知。
        if (_viewModel is null && DataContext is EditorViewModel editor)
        {
            AttachViewModel(editor);
        }

        ThemeManager.Shared.ThemeChanged += OnAppThemeChanged;
        QueueCurrentPageNavigation();
        UpdateInlineCommentSettingsPosition();
        UpdateViewportFitScale();
        UpdateTouchPanningMode();
        UpdateOverlayHitTesting();
        await EnsureInitialDocumentLoadAsync().ConfigureAwait(false);
    }

    /// <summary>主题切换：批注卡片等派生外观统一重算（PDF 页面保持文档原色）。</summary>
    private void OnAppThemeChanged(object? sender, EventArgs e)
        => _viewModel?.RefreshThemeVisuals();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.Shared.ThemeChanged -= OnAppThemeChanged;
        ClearReviewCue();
        // 只停动画、保留控制器实例：控件重新进入可视树后实例若被置空，滚轮会静默失效。
        _smoothScroll?.Stop();
        _scrollRenderingCacheReleaseTimer?.Stop();
        EndScrollRenderingCaches();
        _realizedContinuousSurfaces.Clear();
        CancelPageNavigation();
        CancelPendingZoom();
        CloseInlineCommentSettingsPopup(closeViewModel: CanHostInlineCommentSettingsPopup);
        CancelActivePointerEdit();
        _activeContinuousLassoSurface?.CancelActivePointerEdit();
        DetachViewModel();
        ClearSelectionVisual();
        ClearShapeDraftVisual();
        ClearLassoDraftVisual();
        ClearLassoSelectionHandlesVisual();
        ResetSelectableTextCursor();
        UpdateTouchPanningMode();
    }

    private void PageStage_LostMouseCapture(object sender, MouseEventArgs e)
        => CancelActivePointerEdit();

    private void PageStage_LostTouchCapture(object sender, TouchEventArgs e)
        => CancelActivePointerEdit();

    private void CancelActivePointerEdit()
    {
        CancelLink(PageStage);
        _pointerRequest++;
        if (_isMouseErasing)
        {
            // 捕获丢失/页面切换时结束擦除批次，防止残留状态让下一笔
            // 同时被绘制和删除。
            EndMouseEraser();
        }

        CancelMousePan();

        if (_isMovingImage || _isResizingImage || _isRotatingImage)
        {
            _isMovingImage = false;
            _isResizingImage = false;
            _isRotatingImage = false;
            _activeImageResizeHandle = string.Empty;
            _imageInteractionStart = default;
            _viewModel?.EndHistoryTransaction();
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
        CancelSelectionPreview();
        _isPlacingComment = false;
        _isStylusPlacingComment = false;
        _activeCommentStylusDevice = null;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        CancelPageNavigation();
        CancelPendingZoom();
        AttachViewModel(e.NewValue as EditorViewModel);
        ResetPlaces();
        QueueCurrentPageNavigation();
        UpdateInlineCommentSettingsPosition();
        _lassoMutationUndoActive = false;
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

    private void AttachViewModel(EditorViewModel? editor)
    {
        DetachViewModel();
        _viewModel = editor;
        _lastKnownPageScale = _viewModel?.PageScale ?? 1.0;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.EditViewportChanging += CaptureEditViewport;
            _viewModel.ReadingJumpStarting += BeforeReadingJump;
            _viewModel.PointerPositionProvider = _pointerPositionProvider;
            _viewModel.SelectedInkSnapshotProvider = _selectedInkSnapshotProvider;
            _viewModel.PasteInkProvider = _pasteInkProvider;
            UpdateActiveInkCommitProvider();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnViewModelPropertyChanged(sender, e)));
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.CurrentPageNumber) or nameof(EditorViewModel.SelectedTool)
            or nameof(EditorViewModel.IsChoosingOcrArea) or nameof(EditorViewModel.PageDisplayMode)
            or nameof(EditorViewModel.IsPdfEditing) or nameof(EditorViewModel.PageScale)
            or nameof(EditorViewModel.IsTemporaryEraserActive) or nameof(EditorViewModel.IsTemporarySelectionActive)
            or nameof(EditorViewModel.IsTemporaryLassoActive) or nameof(EditorViewModel.DocumentPath))
        {
            CancelLink();
            HideLinkHint();
        }

        switch (e.PropertyName)
        {
            case nameof(EditorViewModel.DocumentPath):
            case nameof(EditorViewModel.TotalPages):
                ResetPlaces();
                break;
            case nameof(EditorViewModel.IsPdfEditing):
            case nameof(EditorViewModel.IsPageOperationInProgress):
            case nameof(EditorViewModel.IsVersionBusy):
            case nameof(EditorViewModel.IsCommentEditorOpen):
                if (!CanTravel) ClearReviewCue();
                RefreshReadingCommands();
                break;
            case nameof(EditorViewModel.CurrentPageImage):
                // 仅位图内容更新：页面布局尺寸没变，不能重算适配比例。
                // 缩放后异步重新渲染的位图会触发本分支；若此时重算 PageFitScale，
                // 滚动条显隐造成的视口宽度差会再次改变 PageScale，表现为缩放后
                // 约 140ms 再“重新定位”并闪一帧。
                EndRenderingCachesForContentChange();
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateLassoSelectionHandlesVisual();
                break;
            case nameof(EditorViewModel.CurrentPageLayoutWidth):
            case nameof(EditorViewModel.CurrentPageLayoutHeight):
                // 页面尺寸/位图变化会让平移缓存的位图比例失效：非滚动期先撤缓存再布局；
                // 滚动动画中保留缓存，BitmapCache 会随内容/尺寸变化自动失效重绘。
                EndRenderingCachesForContentChange();
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateLassoSelectionHandlesVisual();
                if (_viewModel?.IsContinuousPageMode != true || _viewModel.ContinuousPages.Count == 0)
                    UpdateViewportFitScale();
                break;
            case nameof(EditorViewModel.PageScale):
                ClearReviewCue();
                EndPanRenderingCache();
                EndContinuousPanRenderingCache();
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateLassoSelectionHandlesVisual();
                EnsureViewportCenterZoomAnchor();
                break;
            case nameof(EditorViewModel.CurrentPageDisplayWidth):
            case nameof(EditorViewModel.CurrentPageDisplayHeight):
                EndRenderingCachesForContentChange();
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                UpdateLassoSelectionHandlesVisual();
                break;
            case nameof(EditorViewModel.CurrentPageNumber):
                ClearReviewCue();
                // Reopening or remapping the same path passes through page zero.
                if (_viewModel?.CurrentPageNumber == 0) ResetPlaces();
                ClearSelectionVisual();
                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                ClearLassoSelectionHandlesVisual();
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                if (_viewModel?.PageDisplayMode == PageDisplayMode.Continuous &&
                    !_isSyncingContinuousCurrentPage &&
                    !_suppressContinuousScrollIntoViewForPointerInput)
                {
                    QueueCurrentPageNavigation();
                }
                _suppressContinuousScrollIntoViewForPointerInput = false;
                UpdateInlineCommentSettingsPosition();
                break;
            case nameof(EditorViewModel.PageDisplayMode):
            case nameof(EditorViewModel.ContinuousPages):
                if (e.PropertyName == nameof(EditorViewModel.PageDisplayMode))
                {
                    ClearReviewCue();
                    if (HandwritingSurface.HasSelection) HandwritingSurface.ClearInkSelection();
                    if (_viewModel?.HasSelectedAnnotations == true) _viewModel.ClearAnnotationSelections();
                    ClearLassoSelectionHandlesVisual();
                }
                CancelPageNavigation();
                CancelPendingZoom();
                UpdateViewportFitScale();
                QueueCurrentPageNavigation();
                UpdateInlineCommentSettingsPosition();
                break;
            case nameof(EditorViewModel.SelectedTool):
            case nameof(EditorViewModel.IsTemporaryEraserActive):
            case nameof(EditorViewModel.IsTemporarySelectionActive):
            case nameof(EditorViewModel.IsTemporaryLassoActive):
                // 工具切换是擦除手势的硬边界：提升鼠标 Up 可能丢失，不能把
                // 页面级擦除状态带进下一个书写工具。
                if (_isMouseErasing && _viewModel?.InputTool != EditorToolKind.Eraser)
                {
                    EndMouseEraser();
                }

                ClearShapeDraftVisual();
                ClearLassoDraftVisual();
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                UpdateOverlayHitTesting();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.InputTool == EditorToolKind.Select && _viewModel.CurrentPageHasSelectableText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
                }
                break;
            case nameof(EditorViewModel.HasSelectedAnnotations):
                if (_viewModel?.IsPdfDocument == true) UpdateLassoSelectionHandlesVisual();
                break;
            case nameof(EditorViewModel.CurrentPageHasNativeText):
            case nameof(EditorViewModel.CurrentPageHasSelectableText):
                ResetSelectableTextCursor();
                UpdateTouchPanningMode();
                if (PageStage.IsMouseOver && _viewModel is not null && _viewModel.InputTool == EditorToolKind.Select && _viewModel.CurrentPageHasSelectableText)
                {
                    _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
                }
                break;
            case nameof(EditorViewModel.IsCommentHoverPreviewEnabled):
                if (_viewModel?.IsCommentHoverPreviewEnabled != true)
                {
                    CommentHoverPreview.Visibility = Visibility.Collapsed;
                }
                break;
            case nameof(EditorViewModel.IsInlineCommentSettingsOpen):
            case nameof(EditorViewModel.ActiveComment):
                Dispatcher.BeginInvoke(UpdateInlineCommentSettingsPosition, System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            case nameof(EditorViewModel.IsWhiteboardDocument):
                    UpdateActiveInkCommitProvider();
                    UpdateInlineCommentSettingsPosition();
                break;
        }
    }

    private void UpdateInlineCommentSettingsPosition()
    {
        var viewModel = _viewModel;
        var activeComment = viewModel?.ActiveComment;
        if (!CanHostInlineCommentSettingsPopup || activeComment is null)
        {
            if (viewModel?.IsInlineCommentSettingsOpen == true)
            {
                DebugLog.Write(
                    $"[CommentPopup] PdfWorkspace declines host: activeComment={activeComment?.Id ?? "none"}; " +
                    $"page={activeComment?.PageNumber.ToString() ?? "-"}; currentPage={viewModel.CurrentPageNumber}; " +
                    $"mode={viewModel.PageDisplayMode}; isPdf={viewModel.IsPdfDocument}");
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
            // The workspace has no size yet. Do not retry from here: a retry loop on a
            // collapsed layer never sees a size and would freeze the UI thread. The
            // workspace SizeChanged/Loaded handlers call this again once layout is done.
            DebugLog.Write("[CommentPopup] PdfWorkspace panel deferred: workspace size is not available yet");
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
            $"[CommentPopup] PdfWorkspace panel: anchor=({anchor.X:0},{anchor.Y:0}); " +
            $"position=({panelPosition.X:0},{panelPosition.Y:0}); size={panelSize.Width:0}x{panelSize.Height:0}; " +
            $"available={available.Width:0}x{available.Height:0}");
        SetInlineCommentSettingsPopupOpen(true);
    }

    private bool CanHostInlineCommentSettingsPopup =>
        _viewModel?.IsPdfDocument == true &&
        _viewModel.PageDisplayMode == PageDisplayMode.SinglePage &&
        _viewModel.IsInlineCommentSettingsOpen &&
        _viewModel.ActiveComment is { PageNumber: var pageNumber } &&
        pageNumber == _viewModel.CurrentPageNumber;

    /// <summary>
    /// The overlay itself is collapsed while the panel is closed, so it reports a zero
    /// size. Measure the always-laid-out parent instead.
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

        DebugLog.Write($"[CommentPopup] PdfWorkspace panel visible={isOpen}");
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

    private void DetachViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.EditViewportChanging -= CaptureEditViewport;
            _viewModel.ReadingJumpStarting -= BeforeReadingJump;
            _restoreEditViewport?.Abort();
            _restoreEditViewport = null;
            _editFocus = null;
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
            _viewModel = null;
        }
    }

    /// <summary>
    /// 粘贴落点：指针在当前页面显示坐标系中的位置（连续页模式取对应页面表面坐标）。
    /// 指针不可识别时返回 null，由插入逻辑回退到页面/视口中心。
    /// </summary>
    private Point? GetPointerDisplayPosition()
    {
        try
        {
            if (_viewModel?.PageDisplayMode == PageDisplayMode.Continuous)
            {
                var surface = FindContinuousPageSurface(_viewModel.CurrentPageNumber);
                return surface is { IsMouseOver: true } ? Mouse.GetPosition(surface) : null;
            }

            return PageStage.IsMouseOver ? Mouse.GetPosition(PageStage) : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>保存/关闭前提交当前“停顿成形”会话；PDF 与连续页共用同一条活动手写层路径。</summary>
    private bool FinalizeActiveInkSession()
        => GetActiveHandwritingLayer()?.FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true) == true;

    /// <summary>
    /// 输入仲裁入口：冲突手势启动前先收尾本笔。擦除类冲突工具传 discardInFlightInk=true，
    /// 进行中的笔迹直接丢弃，避免“擦除的同时又写了一笔”。
    /// </summary>
    public bool FinalizeActiveInkGesture(bool discardInFlightInk = false)
        => GetActiveHandwritingLayer()?.FinalizeActiveHoldToShapeSession(
            suppressUntilTipUp: true,
            discardInFlightInk: discardInFlightInk) == true;

    private void UpdateActiveInkCommitProvider()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (_viewModel.IsWhiteboardDocument)
        {
            if (ReferenceEquals(_viewModel.ActiveInkCommitProvider, _activeInkCommitProvider))
            {
                _viewModel.ActiveInkCommitProvider = null;
            }

            return;
        }

        _viewModel.ActiveInkCommitProvider = _activeInkCommitProvider;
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

        // 缩放锚定进行中不允许重算适配比例：滚动条显隐会改变视口尺寸，
        // 再改 PageScale 会让锚点补偿与尺寸变化互相追赶。
        if (_hasPendingZoomAnchor ||
            _zoomAnchorOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } ||
            _isPinchZooming)
        {
            return;
        }

        var layoutWidth = _viewModel.CurrentPageLayoutWidth;
        var layoutHeight = _viewModel.CurrentPageLayoutHeight;
        if (_viewModel.IsContinuousPageMode && _viewModel.ContinuousPages.Count > 0)
        {
            // A mixed-size PDF needs a stable scale while moving between portrait
            // and landscape rows. Otherwise the old zoom anchor wins over navigation.
            layoutWidth = _viewModel.ContinuousPages.Max(page => page.LayoutWidth);
            layoutHeight = _viewModel.ContinuousPages.Max(page => page.LayoutHeight);
        }
        if (layoutWidth <= 0 || layoutHeight <= 0)
        {
            return;
        }

        var viewportWidth = PageScrollViewer.ActualWidth;
        var viewportHeight = PageScrollViewer.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        // 适配基准不能随着放大后滚动条的出现而改变。
        if (_viewModel.IsContinuousPageMode)
        {
            viewportWidth -= SystemParameters.VerticalScrollBarWidth;
        }

        const double fitPadding = 18; // 两侧各 8 DIP 留白和 1 DIP 纸边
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
        => _viewModel?.Undo();

    public void Redo()
        => _viewModel?.Redo();

    public bool CanUndo => _viewModel?.CanUndo == true;
    public bool CanRedo => _viewModel?.CanRedo == true;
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

        StopScrollAnimationForPageInteraction();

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

        // 手势是否仍有效由 _isMouseErasing 判定；触控擦除没有鼠标捕获，
        // 不能再把 PageStage.IsMouseCaptured 当作续擦条件。
        if (_isMouseErasing)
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

    public void BeginMouseLasso(Point point)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();

        if (_viewModel.PageDisplayMode == PageDisplayMode.Continuous)
        {
            var surface = FindContinuousPageSurface(_viewModel.CurrentPageNumber);
            _activeContinuousLassoSurface = surface;
            surface?.BeginMouseLasso(TranslatePoint(point, surface));
            return;
        }

        if (GetActiveHandwritingLayer() is null)
        {
            return;
        }

        _isDrawingLasso = true;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _lassoPoints.Clear();
        GetActiveHandwritingLayer()?.ClearInkSelection();
        _viewModel.ClearAnnotationSelections();
        _lassoPoints.Add(ClampPoint(TranslatePoint(point, PageStage)));
        UpdateLassoDraftVisual();
        UpdateOverlayHitTesting();
        PageStage.CaptureMouse();
    }

    public void ContinueMouseLasso(Point point)
    {
        if (_activeContinuousLassoSurface is not null)
        {
            _activeContinuousLassoSurface.ContinueMouseLasso(TranslatePoint(point, _activeContinuousLassoSurface));
            return;
        }

        if (!_isDrawingLasso || !PageStage.IsMouseCaptured)
        {
            return;
        }

        var lassoPoint = ClampPoint(TranslatePoint(point, PageStage));
        if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoPoint) >= 9)
        {
            _lassoPoints.Add(lassoPoint);
            UpdateLassoDraftVisual();
        }
    }

    public void EndMouseLasso(Point? point = null)
    {
        if (_activeContinuousLassoSurface is not null)
        {
            _activeContinuousLassoSurface.EndMouseLasso(point is Point finalPoint
                ? TranslatePoint(finalPoint, _activeContinuousLassoSurface)
                : null);
            _activeContinuousLassoSurface = null;
            return;
        }

        if (!_isDrawingLasso)
        {
            return;
        }

        if (point is Point finalPagePoint)
        {
            var lassoEndPoint = ClampPoint(TranslatePoint(finalPagePoint, PageStage));
            if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], lassoEndPoint) >= 4)
            {
                _lassoPoints.Add(lassoEndPoint);
            }
        }

        _isDrawingLasso = false;
        if (PageStage.IsMouseCaptured)
        {
            PageStage.ReleaseMouseCapture();
        }

        if (_lassoPoints.Count > 0 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
        {
            _lassoPoints.Add(_lassoPoints[0]);
        }

        var completedLasso = _lassoPoints.ToArray();
        GetActiveHandwritingLayer()?.SelectStrokesInsideLasso(completedLasso);
        _viewModel?.ApplyLassoSelection(completedLasso);
        ClearLassoDraftVisual();
        UpdateLassoSelectionHandlesVisual();
        CommandManager.InvalidateRequerySuggested();
    }

    public void BeginStylusEraser(Point point)
    {
        var layer = GetActiveHandwritingLayer();
        var viewModel = _viewModel;
        if (layer is null || viewModel is null || viewModel.IsWhiteboardDocument)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();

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
        var isLassoTool = _viewModel?.InputTool == EditorToolKind.Lasso;
        LassoLayer.IsHitTestVisible = isLassoTool;
    }

    public void DeleteSelection()
    {
        if (_viewModel?.CurrentPageCommentAnnotations.Any(comment => comment.IsSelected) == true)
        {
            _viewModel.DeleteSelectedAnnotations();
            return;
        }

        BeginLassoMutationUndo();
        try
        {
            var deletedInkCount = GetActiveHandwritingLayer()?.DeleteSelectedStrokes(recordHistory: false) ?? 0;
            var deletedAnnotationCount = _viewModel?.DeleteSelectedAnnotations(recordImageHistory: false) ?? 0;

            if (deletedInkCount > 0 || deletedAnnotationCount > 0)
            {
                ClearLassoDraftVisual();
                ClearEditableSelection();
                _viewModel?.MarkCurrentPageInkEdited();
            }
        }
        finally
        {
            FinishLassoMutationUndo();
        }
    }

    public void NudgeSelection(double deltaX, double deltaY)
    {
        if (!HasLassoSelection)
        {
            return;
        }

        BeginLassoMutationUndo();
        try
        {
            var movedInkCount = GetActiveHandwritingLayer()?.MoveSelectedStrokes(new Vector(deltaX, deltaY), recordHistory: false) ?? 0;
            var movedAnnotationCount = _viewModel?.MoveSelectedAnnotations(new Vector(deltaX, deltaY)) ?? 0;
            if (movedInkCount > 0 || movedAnnotationCount > 0)
            {
                _viewModel?.MarkCurrentPageInkEdited();
                UpdateLassoSelectionHandlesVisual();
            }
        }
        finally
        {
            FinishLassoMutationUndo();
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
            BeginLassoMutationUndo();
            try
            {
                var scaledInkCount = activeHandwritingLayer?.ScaleSelectedStrokes(scaleFactor, pivot, recordHistory: false) ?? 0;
                var scaledAnnotationCount = _viewModel?.ScaleSelectedAnnotations(scaleFactor, pivot) ?? 0;
                if (scaledInkCount > 0 || scaledAnnotationCount > 0)
                {
                    _viewModel?.MarkCurrentPageInkEdited();
                    UpdateLassoSelectionHandlesVisual();
                }
            }
            finally
            {
                FinishLassoMutationUndo();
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
        if (_viewModel is { IsContinuousPageMode: true } vm &&
            FindContinuousPageSurface(vm.CurrentPageNumber) is { } surface)
        {
            surface.ClearEditableSelection();
            return;
        }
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

    private void CancelSelectionPreview()
    {
        if (_isSelectingText && _viewModel is { } editor) editor.CancelTextPreview(editor.CurrentPageNumber);
        _isSelectingText = false;
    }

    private void ClearSelectionVisual()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(ClearSelectionVisual);
            return;
        }

        CancelSelectionPreview();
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

    private void PageScrollViewer_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (_viewModel is null || _viewModel.IsWhiteboardDocument)
        {
            return;
        }

        _pagePinchTouches[e.TouchDevice.Id] = (
            e.TouchDevice,
            e.GetTouchPoint(PageScrollViewer).Position);

        if (_pagePinchTouches.Count == 2)
        {
            BeginPagePinch(e.OriginalSource as DependencyObject);
            e.Handled = true;
            return;
        }

        if (_isPinchZooming || _suppressPageTouchUntilAllUp)
        {
            e.Handled = true;
        }
    }

    private void PageScrollViewer_PreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!_pagePinchTouches.TryGetValue(e.TouchDevice.Id, out var tracked))
        {
            return;
        }

        var position = e.GetTouchPoint(PageScrollViewer).Position;
        _pagePinchTouches[e.TouchDevice.Id] = (tracked.Device, position);

        if (!_isPinchZooming || _viewModel is null || _pagePinchTouches.Count < 2)
        {
            if (_isPinchZooming || _suppressPageTouchUntilAllUp)
            {
                e.Handled = true;
            }

            return;
        }

        var points = _pagePinchTouches.Values.Select(entry => entry.Position).ToArray();
        var center = new Point((points[0].X + points[1].X) * 0.5, (points[0].Y + points[1].Y) * 0.5);
        var distance = Distance(points[0], points[1]);
        if (distance < 1 || _pinchStartDistance < 1)
        {
            e.Handled = true;
            return;
        }

        var targetZoom = _pinchStartZoom * (distance / _pinchStartDistance);
        // 将上一帧双指中心下的纸面点直接映到新中心，平移和缩放只提交一次。
        CapturePendingZoomAnchor(_pinchLastCenter, null);
        _zoomTarget = center;
        _viewModel.ZoomToPageZoom(targetZoom);
        QueueZoomAnchor();

        _pinchLastCenter = center;
        e.Handled = true;
    }

    private void PageScrollViewer_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_pagePinchTouches.Remove(e.TouchDevice.Id))
        {
            return;
        }

        if (_isPinchZooming)
        {
            if (_pagePinchTouches.Count < 2)
            {
                EndPagePinch();
            }

            e.Handled = true;
            return;
        }

        if (_suppressPageTouchUntilAllUp)
        {
            if (_pagePinchTouches.Count == 0)
            {
                _suppressPageTouchUntilAllUp = false;
            }

            e.Handled = true;
        }
    }

    private void PageScrollViewer_LostTouchCapture(object sender, TouchEventArgs e)
    {
        if (_isPinchZooming)
        {
            EndPagePinch();
        }
    }

    private void BeginPagePinch(DependencyObject? source)
    {
        var points = _pagePinchTouches.Values.Select(entry => entry.Position).ToArray();
        _pinchStartCenter = new Point((points[0].X + points[1].X) * 0.5, (points[0].Y + points[1].Y) * 0.5);
        _pinchLastCenter = _pinchStartCenter;
        _pinchStartDistance = Math.Max(1, Distance(points[0], points[1]));
        _pinchStartZoom = Math.Max(0.0001, _viewModel?.PageZoom ?? 1);

        CancelPagePointerInteractionForPinch(source);
        _isPinchZooming = true;
        _suppressPageTouchUntilAllUp = true;
        // 双指期间关闭 ScrollViewer 原生平移/惯性，避免与自定义缩放争夺偏移。
        PageScrollViewer.PanningMode = PanningMode.None;
        _isContinuousScrollSyncChangingPage = true;

        foreach (var entry in _pagePinchTouches.Values)
        {
            try
            {
                PageScrollViewer.CaptureTouch(entry.Device);
            }
            catch
            {
                // 触摸可能在捕获瞬间已被系统取消；后续 Move/Up 仍按字典状态处理。
            }
        }
    }

    private void EndPagePinch()
    {
        _isPinchZooming = false;
        ScheduleZoomScrollSyncEnd();
        UpdateTouchPanningMode();
        foreach (var entry in _pagePinchTouches.Values)
        {
            try
            {
                PageScrollViewer.ReleaseTouchCapture(entry.Device);
            }
            catch
            {
            }
        }

        if (_pagePinchTouches.Count == 0)
        {
            _suppressPageTouchUntilAllUp = false;
        }
    }

    private void CancelPagePointerInteractionForPinch(DependencyObject? source)
    {
        _isPlacingComment = false;
        CancelSelectionPreview();
        _isMovingImage = false;
        _isResizingImage = false;
        _isRotatingImage = false;
        _isMovingLassoSelection = false;
        _isScalingLassoSelection = false;
        _isDrawingShape = false;
        _isDrawingLasso = false;
        _isMousePanning = false;
        _isMouseErasing = false;

        ClearShapeDraftVisual();
        ClearLassoDraftVisual();
        ClearSelectionVisual();
        GetActiveHandwritingLayer()?.EndEraserGesture();
        _activeContinuousEraserSurface?.EndMouseEraser();
        _activeContinuousEraserSurface = null;
        FindContinuousPageSurfaceAncestor(source)?.CancelPointerInteractionForPinch();
        ReleasePagePointerCapture();
    }

    private static double Distance(Point first, Point second)
        => Math.Sqrt(Math.Pow(first.X - second.X, 2) + Math.Pow(first.Y - second.Y, 2));

    private void PageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var isInkGestureActive = GetActiveHandwritingLayer()?.IsInkGestureActive == true;
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Shift) && !modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            if (isInkGestureActive)
            {
                _smoothScroll?.ScrollByNow(-e.Delta, 0);
            }
            else
            {
                _smoothScroll?.ScrollBy(-e.Delta, 0);
            }

            return;
        }

        // When Ctrl is held: zoom only, prevent any scroll
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            CapturePendingZoomAnchor(e.GetPosition(PageScrollViewer), e.OriginalSource as DependencyObject);
            if (e.Delta > 0)
            {
                _viewModel.ZoomIn();
            }
            else if (e.Delta < 0)
            {
                _viewModel.ZoomOut();
            }

            QueueZoomAnchor();
            return;
        }

        // 无修饰键：平滑滚动。默认滚轮“每格一跳”是滚动生硬的来源。
        // 笔画进行中直接落偏移：动画帧会移动笔下的页面，且实时笔迹会被冻进滚动缓存。
        e.Handled = true;
        if (isInkGestureActive)
        {
            _smoothScroll?.ScrollByNow(0, -e.Delta);
        }
        else
        {
            _smoothScroll?.ScrollBy(0, -e.Delta);
        }
    }

    public void ScrollHorizontalBy(double delta)
    {
        _smoothScroll?.ScrollBy(delta, 0);
    }

    /// <summary>
    /// 工具栏/快捷键缩放没有自己的指针锚点：统一按视口中心建立锚点，
    /// 否则新比例会以内容左上角为基准布局，表现为每次缩放都重新定位。
    /// 滚轮/双指缩放会提前建立锚点，这里只更新记录的当前比例。
    /// </summary>
    private void EnsureViewportCenterZoomAnchor()
    {
        if (_viewModel is null)
        {
            return;
        }

        var nextScale = Math.Max(0.0001, _viewModel.PageScale);
        var previousScale = _lastKnownPageScale;
        _lastKnownPageScale = nextScale;
        if (_hasPendingZoomAnchor || _isScrollingContinuousIntoView || previousScale <= 0 ||
            Math.Abs(nextScale - previousScale) < 0.00001)
        {
            return;
        }

        // 滚动条显隐会改变 ViewportHeight，连续放大时仍以同一屏幕坐标为中心。
        var viewportWidth = PageScrollViewer.ActualWidth;
        var viewportHeight = PageScrollViewer.ActualHeight;
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        CapturePendingZoomAnchor(new Point(viewportWidth * 0.5, viewportHeight * 0.5), null);
        QueueZoomAnchor();
    }

    private void CapturePendingZoomAnchor(Point pointer, DependencyObject? source)
    {
        if (_hasPendingZoomAnchor || _viewModel is null)
        {
            return;
        }

        _smoothScroll?.Stop();
        _continuousSyncOperation?.Abort();
        _continuousSyncOperation = null;
        _zoomScrollSyncResetOperation?.Abort();
        _isContinuousScrollSyncChangingPage = true;
        _hasPendingZoomAnchor = true;
        _zoomTarget = pointer;
        _zoomPaper = _viewModel.IsContinuousPageMode
            ? FindContinuousPageSurfaceAncestor(source)?.SurfaceRoot ?? FindNearestPaper(pointer)
            : PageStage;

        if (_zoomPaper is { IsVisible: true } paper && paper.IsDescendantOf(PageScrollViewer))
        {
            _zoomAnchor = PageZoomAnchor.Capture(PageScrollViewer.TranslatePoint(pointer, paper), paper.RenderSize);
        }
        else
        {
            _zoomPaper = null;
        }
    }

    // 双指捕获、页间空隙和侧边留白都可能没有命中页面，按纵向距离找最近的纸面。
    private FrameworkElement? FindNearestPaper(Point pointer)
    {
        FrameworkElement? nearest = null;
        var distance = double.MaxValue;
        foreach (var surface in _realizedContinuousSurfaces)
        {
            var paper = surface.SurfaceRoot;
            if (!paper.IsVisible || paper.ActualHeight <= 0 || !paper.IsDescendantOf(PageScrollViewer))
            {
                continue;
            }

            var y = PageScrollViewer.TranslatePoint(pointer, paper).Y;
            var gap = Math.Abs(y - Math.Clamp(y, 0, paper.ActualHeight));
            if (gap < distance)
            {
                nearest = paper;
                distance = gap;
                if (gap == 0) break;
            }
        }

        return nearest;
    }

    private void QueueZoomAnchor()
    {
        // Render 队列中可能已有一次绘制。必须在它之前完成新尺寸的布局和滚动补偿，
        // 否则会先显示一帧“新尺寸 + 旧偏移”，越靠后的页面跳动越大。
        _zoomAnchorOperation ??= Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.DataBind, new Action(ApplyPendingZoomAnchor));
    }

    private void ApplyPendingZoomAnchor()
    {
        _zoomAnchorOperation = null;
        try
        {
            if (_zoomPaper is not { IsVisible: true } paper) return;

            PageScrollViewer.UpdateLayout();
            for (var pass = 0; pass < 2; pass++)
            {
                if (!paper.IsDescendantOf(PageScrollViewer)) break;
                var delta = paper.TranslatePoint(_zoomAnchor.Resolve(paper.RenderSize), PageScrollViewer) - _zoomTarget;
                var x = Math.Clamp(PageScrollViewer.HorizontalOffset + delta.X, 0, PageScrollViewer.ScrollableWidth);
                var y = Math.Clamp(PageScrollViewer.VerticalOffset + delta.Y, 0, PageScrollViewer.ScrollableHeight);
                var moveX = Math.Abs(x - PageScrollViewer.HorizontalOffset) > 0.01;
                var moveY = Math.Abs(y - PageScrollViewer.VerticalOffset) > 0.01;
                if (!moveX && !moveY) break;

                if (moveX) PageScrollViewer.ScrollToHorizontalOffset(x);
                if (moveY) PageScrollViewer.ScrollToVerticalOffset(y);
                PageScrollViewer.UpdateLayout();
            }
        }
        finally
        {
            _hasPendingZoomAnchor = false;
            _zoomPaper = null;
            PageStack?.UpdateViewport();
            ScheduleZoomScrollSyncEnd();
        }
    }

    private void CancelPendingZoom()
    {
        _zoomAnchorOperation?.Abort();
        _zoomAnchorOperation = null;
        _zoomScrollSyncResetOperation?.Abort();
        _zoomScrollSyncResetOperation = null;
        _continuousSyncOperation?.Abort();
        _continuousSyncOperation = null;
        _zoomPaper = null;
        _hasPendingZoomAnchor = false;
        PageStack?.UpdateViewport();
        _isContinuousScrollSyncChangingPage = false;
    }

    private static ContinuousPageSurface? FindContinuousPageSurfaceAncestor(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is ContinuousPageSurface surface)
            {
                return surface;
            }

            current = InputTree.GetParent(current);
        }

        return null;
    }

    /// <summary>
    /// 等布局产生的滚动事件处理完毕，再允许用户滚动更新页码。
    /// </summary>
    private void ScheduleZoomScrollSyncEnd()
    {
        _zoomScrollSyncResetOperation?.Abort();
        _zoomScrollSyncResetOperation = Dispatcher.BeginInvoke(
            new Action(() =>
            {
                _zoomScrollSyncResetOperation = null;
                if (_isPinchZooming || _hasPendingZoomAnchor)
                {
                    // 双指缩放仍在进行：保持页码同步抑制，结束后由 EndPagePinch 解除。
                    return;
                }

                _isContinuousScrollSyncChangingPage = false;
                // 缩放结束后不再按视口中心反推当前页：该同步会触发页面列表刷新
                // 与页顶对齐，是“缩放后重新定位”的另一个来源。当前页由用户
                // 下一次触摸/翻页显式切换；连续页书写也会在落笔前选中触碰页。
            }),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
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
        PageStack?.UpdateViewport();
        // 缩放期间的偏移/尺寸变化不是用户滚动，绝不允许触发当前页重算——
        // 那会在缩放中途把当前页切走（视图跳到别的页）并清空当前页位图（白闪）。
        if (_viewModel is null || _isSyncingContinuousCurrentPage || _placeRequest != null ||
            _isScrollingContinuousIntoView || _isContinuousScrollSyncChangingPage)
        {
            return;
        }

        if (e.VerticalChange == 0 && e.HorizontalChange == 0)
        {
            // 无位移的滚动事件（尺寸变化、程序性刷新）不需要重算当前页。
            return;
        }

        HideLinkHint();
        CancelLink();
        if (ReviewCue.IsVisible) ClearReviewCue();
        // 滚轮平滑动画之外的滚动源（滚动条拖动、触控平移）没有动画开始事件，
        // 在这里补挂渲染缓存；动画进行中由 AnimationStateChanged 负责。
        EnsureScrollRenderingCachesForUserScroll();

        if (_viewModel.PageDisplayMode != PageDisplayMode.Continuous)
        {
            return;
        }

        // 帧合并：每个滚动手势每帧最多计算一次。原实现在每个滚动事件上同步执行
        // O(页数 × 视觉树) 的全树枚举，大文件下连续平移被直接拖垮。
        if (_continuousSyncOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending })
        {
            return;
        }

        _continuousSyncOperation = Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Render,
            new Action(() =>
            {
                _continuousSyncOperation = null;
                if (_viewModel is null || _viewModel.PageDisplayMode != PageDisplayMode.Continuous ||
                    _placeRequest != null || _isContinuousScrollSyncChangingPage || _isScrollingContinuousIntoView)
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
            }));
    }

    private void SyncContinuousCurrentPageFromViewport()
    {
        if (_viewModel is null)
        {
            return;
        }

        var viewportCenter = PageScrollViewer.VerticalOffset + (PageScrollViewer.ViewportHeight * 0.5);
        // Absolute page offsets are valid even during a scrollbar jump, before
        // the recycled containers have received their new DataContext.
        var bestPageNumber = PageStack?.PageAt(viewportCenter) ?? 0;

        if (bestPageNumber > 0 && bestPageNumber != _viewModel.CurrentPageNumber)
        {
            try
            {
                _isContinuousScrollSyncChangingPage = true;
                _viewModel.SelectPage(bestPageNumber);
            }
            finally
            {
                _isContinuousScrollSyncChangingPage = false;
            }
        }
    }

    private ContinuousPageSurface? FindContinuousPageSurface(int pageNumber)
    {
        return _realizedContinuousSurfaces
            .FirstOrDefault(surface =>
                surface.IsLoaded &&
                surface.DataContext is ContinuousPageItemViewModel item &&
                item.PageNumber == pageNumber);
    }

    private ContinuousPageSurface? GetActiveContinuousSurface()
        => _viewModel?.PageDisplayMode == PageDisplayMode.Continuous
            ? FindContinuousPageSurface(_viewModel.CurrentPageNumber)
            : null;

    /// <summary>
    /// 直接在页面上按下指针（书写/擦除/套索/批注）导致的选页不滚动对齐：
    /// 被触碰的页面本来就可见，“页顶对齐视口”会把笔尖正写的内容拉走（写字跳屏）。
    /// 标志在当前输入处理结束后自动失效；缩略图/页码跳转等真正的导航不受影响。
    /// </summary>
    /// <summary>连续模式页面内的拖动同样直接改父 ScrollViewer 偏移，先冻结滚轮动画。</summary>
    /// <summary>屏幕空间的笔尖高亮宿主画布（连续页的书写层共用同一块覆盖层）。</summary>
    internal Canvas TipHighlightHostCanvas => TipHighlightLayer;

    internal void StopSmoothScroll()
        => _smoothScroll?.Stop();

    internal void SuppressContinuousScrollIntoViewForPointerInput()
    {
        _suppressContinuousScrollIntoViewForPointerInput = true;
        Dispatcher.BeginInvoke(
            new Action(() => _suppressContinuousScrollIntoViewForPointerInput = false),
            System.Windows.Threading.DispatcherPriority.Input);
    }

    internal Rect TextSelectionBounds(UIElement relativeTo)
    {
        if (_viewModel is not { ActiveTextRange: { } range } editor ||
            editor.PageSpace(range.PageNumber) is not { } space) return Rect.Empty;
        FrameworkElement? surface = editor.IsContinuousPageMode
            ? FindContinuousPageSurface(range.PageNumber)?.PageImage : PageStage;
        if (surface is not { IsLoaded: true, ActualHeight: > 0, ActualWidth: > 0 } || !IsAncestorOf(surface))
            return Rect.Empty;
        var bounds = Rect.Empty;
        foreach (var quad in range.Quads) bounds.Union(quad.Bounds);
        if (bounds.IsEmpty) return Rect.Empty;
        var visible = space.ToView(bounds, surface.RenderSize);
        return new Rect(surface.TranslatePoint(visible.TopLeft, relativeTo), surface.TranslatePoint(visible.BottomRight, relativeTo));
    }

    // Page navigation first realizes the virtualized item. Locate the actual glyph only
    // after layout, and keep the match clear of the find bar and bottom selection tools.
    internal void RevealText(Services.Text.PageTextRange selection)
    {
        _smoothScroll?.Stop();
        Dispatcher.InvokeAsync(() =>
        {
            var number = selection.PageNumber;
            if (!IsLoaded || _viewModel is not { } editor || editor.CurrentPageNumber != number ||
                !ReferenceEquals(editor.ActiveTextRange,selection) || editor.PageSpace(number) is not { } space) return;
            FrameworkElement? surface = editor.IsContinuousPageMode ? FindContinuousPageSurface(number)?.PageImage : PageStage;
            if (surface is not { IsLoaded:true, ActualHeight:>0, ActualWidth:>0 } || !IsAncestorOf(surface)) return;
            var area = space.ToView(selection.Quads[0].Bounds, surface.RenderSize);
            var point = surface.TranslatePoint(new Point(area.Left + area.Width/2,area.Top + area.Height/2),PageScrollViewer);
            var width = PageScrollViewer.ViewportWidth;
            var height = PageScrollViewer.ViewportHeight;
            if (point.Y < 84 || point.Y > height - 128)
                PageScrollViewer.ScrollToVerticalOffset(Math.Max(0,PageScrollViewer.VerticalOffset + point.Y - height*.48));
            if (point.X - area.Width/2 < 14 || point.X + area.Width/2 > width - 50)
                PageScrollViewer.ScrollToHorizontalOffset(Math.Max(0,PageScrollViewer.HorizontalOffset + point.X - width*.5));
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void CancelPageNavigation()
    {
        _continuousNavigation?.Abort();
        _continuousNavigation = null;
        _isScrollingContinuousIntoView = false;
    }

    private void QueueCurrentPageNavigation()
    {
        if (!IsLoaded || _restoreEditViewport != null ||
            _viewModel is not { IsContinuousPageMode: true, CurrentPageNumber: > 0 }) return;

        CancelPageNavigation();
        _smoothScroll?.Stop();
        _continuousSyncOperation?.Abort();
        _continuousSyncOperation = null;
        _isScrollingContinuousIntoView = true;
        // Wait for the ItemsControl to receive its new rows and finish measuring.
        // This coalesces successive thumbnail clicks and mode switches.
        _continuousNavigation = Dispatcher.InvokeAsync(() =>
        {
            if (_viewModel is not { IsContinuousPageMode: true } editor ||
                PageStack?.GetPageOffset(editor.CurrentPageNumber) is not double top)
            {
                CancelPageNavigation();
                return;
            }

            PageScrollViewer.ScrollToVerticalOffset(Math.Max(0, top - 4));
            _continuousNavigation = Dispatcher.InvokeAsync(() =>
            {
                _continuousNavigation = null;
                _isScrollingContinuousIntoView = false;
                PageStack?.UpdateViewport();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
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
        if (_viewModel?.IsPdfEditing==true) return;
        // 笔尖落到页面上先把平滑滚动停住并撤销滚动位图缓存，
        // 页面不能在笔尖下继续移动，实时笔迹也不能写进旧缓存。
        StopScrollAnimationForPageInteraction();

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
        if (_viewModel?.IsPdfEditing==true) return;
        CancelLink(PageStage);
        HideLinkHint();
        var request = ++_pointerRequest;
        if (_viewModel is null)
        {
            return;
        }

        StopScrollAnimationForPageInteraction();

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

        if (_viewModel.InputTool == EditorToolKind.Eraser)
        {
            // 数位笔擦除由书写层的 PreviewStylusDown 处理；这里收到的是笔尖
            // 提升出的鼠标事件，重复开启页面级擦除会留下无法配对的 Up。
            if (e is MouseButtonEventArgs { StylusDevice: not null })
            {
                return;
            }

            BeginMouseEraser(position);
            e.Handled = true;
            return;
        }

        // Image annotation interaction — works regardless of selected tool
        var clampPos = ClampPoint(position);
        var imageHandle = FindImageHandleHit(e.OriginalSource as DependencyObject);
        if (string.IsNullOrEmpty(imageHandle) &&
            ScanSelectionDrag.TryBegin(PageStage, PageImage.Source, _viewModel, _viewModel.CurrentPageNumber, clampPos, e))
        {
            FocusWorkspaceForKeyboard();
            return;
        }
        if (_viewModel.ShowTextBar) _viewModel.ClearTextRange();
        if (!_viewModel.IsChoosingOcrArea && _viewModel.InputTool == EditorToolKind.Select &&
            !_viewModel.CurrentPageHasSelectableText &&
            _viewModel.TrySelectMark(_viewModel.CurrentPageNumber,clampPos,new Size(PageStage.ActualWidth,PageStage.ActualHeight)))
        {
            e.Handled = true;
            return;
        }
        if (_viewModel.IsChoosingOcrArea ||
            (_viewModel.InputTool == EditorToolKind.Select && string.IsNullOrEmpty(imageHandle) &&
             !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
             _viewModel.HitRecognizedText(_viewModel.CurrentPageNumber,clampPos,new Size(PageStage.ActualWidth,PageStage.ActualHeight))))
        {
            FocusWorkspaceForKeyboard();
            _viewModel.ClearAnnotationSelections();
            GetActiveHandwritingLayer()?.ClearInkSelection();
            if (!_viewModel.IsChoosingOcrArea && touchDevice == null)
                PressLink(PageStage, _viewModel.CurrentPageNumber, clampPos, e);
            _isSelectingText = true;
            _selectionStart = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }
        if (imageHandle == "RotateHandle")
        {
            _viewModel.ClearAnnotationSelections();
            _viewModel.BeginHistoryTransaction();
            _isRotatingImage = true;
            _imageInteractionStart = clampPos;
            BeginPagePointerCapture(touchDevice);
            e.Handled = true;
            return;
        }

        if (imageHandle is "ResizeTL" or "ResizeTR" or "ResizeBL" or "ResizeBR")
        {
            _viewModel.BeginHistoryTransaction();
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
            BeginLassoMutationUndo();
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
            BeginLassoMutationUndo();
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
                    BeginLassoMutationUndo();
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
                    BeginLassoMutationUndo();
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

        if (_viewModel.InputTool != EditorToolKind.Select)
        {
            return;
        }

        if (touchDevice is null && PressLink(PageStage, _viewModel.CurrentPageNumber, clampPos, e) == true)
        {
            if (_viewModel.CurrentPageHasSelectableText)
            {
                _isSelectingText = true;
                _selectionStart = clampPos;
                BeginPagePointerCapture(null);
            }
            else BeginMousePan();
            e.Handled = true;
            return;
        }

        if (touchDevice is null)
        {
            var hasSelectableText = false;
            if (_viewModel.CurrentPageHasSelectableText)
            {
                var editor = _viewModel;
                var pageNumber = editor.CurrentPageNumber;
                try
                {
                    hasSelectableText = await _viewModel.HasTextAtAsync(
                        new Rect(clampPos.X - 8, clampPos.Y - 8, 16, 16),
                        new Size(PageStage.ActualWidth, PageStage.ActualHeight));
                }
                catch
                {
                    hasSelectableText = false;
                }

                // A cold text probe can finish after mouse-up or navigation.
                if (_pointerRequest != request || Mouse.LeftButton != MouseButtonState.Pressed ||
                    !IsLoaded || !ReferenceEquals(editor, _viewModel) ||
                    editor.InputTool != EditorToolKind.Select || editor.CurrentPageNumber != pageNumber) return;
            }

            if (!hasSelectableText)
            {
                BeginMousePan();
                e.Handled = true;
                return;
            }
        }
        else if (!_viewModel.CurrentPageHasSelectableText)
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
        if (_viewModel is null ||
            (contextMenu.PlacementTarget as FrameworkElement)?.DataContext is not CommentAnnotationViewModel comment)
        {
            DebugLog.Write(
                $"[CommentPopup] menu opened without a comment target: viewModel={_viewModel is not null}; " +
                $"placementTarget={contextMenu.PlacementTarget?.GetType().Name ?? "null"}; " +
                $"dataContext={(contextMenu.PlacementTarget as FrameworkElement)?.DataContext?.GetType().Name ?? "null"}");
            return;
        }

        DebugLog.Write(
            $"[CommentPopup] menu opened for id={comment.Id}; kind={comment.Kind}; " +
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
            "[CommentPopup] menu items: " +
            string.Join("; ", contextMenu.Items.OfType<MenuItem>().Select(item =>
                $"{item.Tag}:cmd={item.Command is not null}:enabled={item.IsEnabled}")));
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

            current = InputTree.GetParent(current);
        }

        return string.Empty;
    }

    private void PageStage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_viewModel?.IsPdfEditing==true) return;
        var position = e.GetPosition(PageStage);
        UpdateCommentHoverPreview(position);
        HandlePageStagePointerMove(position, null, e);

        if (!e.Handled && _viewModel?.InputTool == EditorToolKind.Select)
        {
            _ = UpdateSelectableTextCursorAsync(position);
        }
    }

    private void PageStage_PreviewTouchMove(object sender, TouchEventArgs e)
        => HandlePageStagePointerMove(e.GetTouchPoint(PageStage).Position, e.TouchDevice, e);

    private void PageStage_MouseEnter(object sender, MouseEventArgs e)
    {
        UpdateCommentHoverPreview(e.GetPosition(PageStage));
        if (_viewModel is null || _viewModel.InputTool != EditorToolKind.Select)
        {
            ResetSelectableTextCursor();
            return;
        }

        _ = UpdateSelectableTextCursorAsync(e.GetPosition(PageStage));
    }

    private void PageStage_MouseLeave(object sender, MouseEventArgs e)
    {
        HideLinkHint();
        ResetSelectableTextCursor();
        CommentHoverPreview.Visibility = Visibility.Collapsed;
    }

    private void BeginMousePan()
    {
        StopScrollAnimationForPageInteraction();
        _isMousePanning = true;
        // 平移期间把整页（位图 + 笔迹层）缓存为位图：拖动只做位图位移，
        // 避免 ScrollViewer 每帧重绘整页矢量笔迹。
        _panRenderingCacheActive = PanRenderingCache.TryAttach(
            PageStage,
            Math.Max(0.1, _viewModel?.PageScale ?? 1));
        // 平移量必须在“视口坐标系”（ScrollViewer 自身）里度量：PageStage 随滚动
        // 移动，用它的坐标算增量会形成 1:1 反馈环（指针不动内容也在动），
        // 表现为拖动半速/振荡、跟随发虚。
        _mousePanStart = Mouse.GetPosition(PageScrollViewer);
        _mousePanStartHorizontalOffset = PageScrollViewer.HorizontalOffset;
        _mousePanStartVerticalOffset = PageScrollViewer.VerticalOffset;
        _pendingMousePanHorizontalOffset = _mousePanStartHorizontalOffset;
        _pendingMousePanVerticalOffset = _mousePanStartVerticalOffset;
        PageStage.CaptureMouse();
        PageStage.Cursor = Cursors.ScrollAll;
    }

    private void EndMousePan()
    {
        ApplyPendingMousePan();
        _isMousePanning = false;
        EndPanRenderingCache();
        _mousePanStart = default;
        _mousePanStartHorizontalOffset = 0;
        _mousePanStartVerticalOffset = 0;
        _pendingMousePanHorizontalOffset = 0;
        _pendingMousePanVerticalOffset = 0;
        if (PageStage.IsMouseCaptured)
        {
            PageStage.ReleaseMouseCapture();
        }

        _ = UpdateSelectableTextCursorAsync(Mouse.GetPosition(PageStage));
    }

    private void QueueMousePan(Point panPoint)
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
            new Action(ApplyPendingMousePan));
    }

    private void ApplyPendingMousePan()
    {
        _mousePanRenderOperation = null;
        if (!_isMousePanning || !PageStage.IsMouseCaptured)
        {
            return;
        }

        PageScrollViewer.ScrollToHorizontalOffset(_pendingMousePanHorizontalOffset);
        PageScrollViewer.ScrollToVerticalOffset(_pendingMousePanVerticalOffset);
    }

    private void CancelMousePan()
    {
        if (_mousePanRenderOperation is { Status: System.Windows.Threading.DispatcherOperationStatus.Pending } operation)
        {
            operation.Abort();
        }

        _mousePanRenderOperation = null;
        _isMousePanning = false;
        EndPanRenderingCache();
        _mousePanStart = default;
        _mousePanStartHorizontalOffset = 0;
        _mousePanStartVerticalOffset = 0;
        _pendingMousePanHorizontalOffset = 0;
        _pendingMousePanVerticalOffset = 0;
    }

    private void EndPanRenderingCache()
    {
        if (!_panRenderingCacheActive)
        {
            return;
        }

        _panRenderingCacheActive = false;
        PanRenderingCache.Detach(PageStage);
    }

    /// <summary>
    /// 连续模式拖动平移：拖动会同时移动所有可见页，逐页把与视口相交的已实页面
    /// 光栅化缓存，避免每帧重绘多页矢量笔迹。
    /// </summary>
    internal void BeginContinuousPanRenderingCache()
    {
        // 动画可能才开始，保持缓存直到滚动完全停下后的宽限期；
        // 连续滚轮的小间隔不应触发反复光栅化。
        _scrollRenderingCacheReleaseTimer?.Stop();

        if (_continuousPanCacheSurfaces.Count > 0)
        {
            return;
        }

        // 上下各多缓存约三分之一视口：滚动过程中即将进入视口的页面
        // 已经完成光栅化，避免新页出现的第一帧才现画。
        var preloadMargin = PageScrollViewer.ViewportHeight * 0.35;
        var viewport = new Rect(
            0,
            -preloadMargin,
            PageScrollViewer.ViewportWidth,
            PageScrollViewer.ViewportHeight + preloadMargin * 2);
        foreach (var surface in _realizedContinuousSurfaces)
        {
            if (!surface.IsLoaded || surface.ActualWidth <= 0 || surface.ActualHeight <= 0)
            {
                continue;
            }

            try
            {
                var bounds = surface.TransformToAncestor(PageScrollViewer).TransformBounds(
                    new Rect(0, 0, surface.ActualWidth, surface.ActualHeight));
                if (!bounds.IntersectsWith(viewport))
                {
                    continue;
                }
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (surface.AttachPanRenderingCache())
            {
                _continuousPanCacheSurfaces.Add(surface);
            }
        }
    }

    internal void EndContinuousPanRenderingCache()
    {
        foreach (var surface in _continuousPanCacheSurfaces)
        {
            surface.DetachPanRenderingCache();
        }

        _continuousPanCacheSurfaces.Clear();
    }

    /// <summary>
    /// 滚轮平滑滚动期间把当前可见页（单页为 PageStage，连续页为各页表面）
    /// 光栅化成位图：滚动帧只做位图位移，不再每帧重绘页面位图 + 矢量笔迹。
    /// 动画结束后延迟释放，连续滚轮/触控板的小间隔不会反复重建缓存。
    /// </summary>
    private void OnSmoothScrollAnimationStateChanged(object? sender, EventArgs e)
    {
        if (_smoothScroll?.IsAnimating == true)
        {
            _scrollRenderingCacheReleaseTimer?.Stop();
            if (_viewModel is null || GetActiveHandwritingLayer()?.IsInkGestureActive == true)
            {
                return;
            }

            if (_viewModel.PageDisplayMode == PageDisplayMode.Continuous)
            {
                BeginContinuousPanRenderingCache();
            }
            else
            {
                AttachSinglePageRenderingCache();
            }

            return;
        }

        ScheduleScrollRenderingCacheRelease();
    }

    /// <summary>
    /// 滚动条拖动/触控平移等不经过 SmoothScrollController 的滚动没有
    /// 动画开始事件；首次检测到位移时补挂缓存，并在停止滚动后延迟释放。
    /// </summary>
    private void EnsureScrollRenderingCachesForUserScroll()
    {
        if (_viewModel is null ||
            _smoothScroll?.IsAnimating == true ||
            GetActiveHandwritingLayer()?.IsInkGestureActive == true ||
            _isMousePanning ||
            _realizedContinuousSurfaces.Any(surface => surface.IsMousePanning))
        {
            return;
        }

        if (_viewModel.PageDisplayMode == PageDisplayMode.Continuous)
        {
            BeginContinuousPanRenderingCache();
        }
        else
        {
            AttachSinglePageRenderingCache();
        }

        ScheduleScrollRenderingCacheRelease();
    }

    private void AttachSinglePageRenderingCache()
    {
        if (_panRenderingCacheActive || _viewModel is null)
        {
            return;
        }

        _panRenderingCacheActive = PanRenderingCache.TryAttach(
            PageStage,
            Math.Max(0.1, _viewModel.PageScale));
    }

    private void ScheduleScrollRenderingCacheRelease()
    {
        if (_scrollRenderingCacheReleaseTimer is null)
        {
            EndScrollRenderingCaches();
            return;
        }

        _scrollRenderingCacheReleaseTimer.Stop();
        _scrollRenderingCacheReleaseTimer.Start();
    }

    private void EndScrollRenderingCaches()
    {
        EndPanRenderingCache();
        EndContinuousPanRenderingCache();
    }

    /// <summary>
    /// 滚动会随当前页切换更新 CurrentPageImage/布局属性；这些通知以前会
    /// 顺手拆掉滚动缓存，导致长距离滚动只缓存第一页。BitmapCache 本身
    /// 会随内容变化失效重绘，动画期间保留缓存即可。
    /// </summary>
    private void EndRenderingCachesForContentChange()
    {
        if (_smoothScroll?.IsAnimating == true)
        {
            return;
        }

        EndPanRenderingCache();
        EndContinuousPanRenderingCache();
    }

    /// <summary>
    /// 指针落到页面上开始书写/选择/拖动/缩放时，平滑滚动必须立刻停住并撤销
    /// 滚动位图缓存：否则页面会在笔尖下继续移动，新笔迹也会被写进旧缓存。
    /// </summary>
    internal void StopScrollAnimationForPageInteraction()
    {
        _smoothScroll?.Stop();
        _scrollRenderingCacheReleaseTimer?.Stop();
        EndScrollRenderingCaches();
    }

    internal void RegisterContinuousPageSurface(ContinuousPageSurface surface)
    {
        if (!_realizedContinuousSurfaces.Contains(surface))
        {
            _realizedContinuousSurfaces.Add(surface);
        }
    }

    internal void UnregisterContinuousPageSurface(ContinuousPageSurface surface)
        => _realizedContinuousSurfaces.Remove(surface);

    private void PageStage_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_viewModel?.IsPdfEditing==true) return;
        if (_isStylusPlacingComment)
        {
            _stylusCommentPlacementMoved |= DistanceSquared(
                _stylusCommentPlacementStart,
                ClampPoint(e.GetPosition(PageStage))) >= 16;
            e.Handled = true;
            return;
        }

        if (_viewModel?.InputTool == EditorToolKind.Comment || CommentHoverPreview.IsVisible)
        {
            UpdateCommentHoverPreview(e.GetPosition(PageStage));
        }
    }

    private void PageStage_StylusLeave(object sender, StylusEventArgs e)
        => CommentHoverPreview.Visibility = Visibility.Collapsed;

    private void UpdateCommentHoverPreview(Point position)
    {
        if (_viewModel?.InputTool != EditorToolKind.Comment || !_viewModel.IsCommentHoverPreviewEnabled || PageStage.ActualWidth <= 0 || PageStage.ActualHeight <= 0)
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
        if (touchDevice is null && HoldingLink(PageStage, position) == true)
        {
            e.Handled = true;
            return;
        }
        if (_viewModel?.IsPdfEditing==true) return;
        if (_isMouseErasing)
        {
            if (touchDevice is not null || PageStage.IsMouseCaptured)
            {
                ContinueMouseEraser(position);
                e.Handled = true;
                return;
            }

            // 捕获丢失后不会再有配对的 Up：立即收尾，避免后续笔迹被擦除。
            EndMouseEraser();
        }

        if (_isMousePanning && touchDevice is null && PageStage.IsMouseCaptured)
        {
            // 与 BeginMousePan 同一坐标系（视口），否则增量在滚动中漂移。
            var panPoint = e is MouseEventArgs mouseEvent
                ? mouseEvent.GetPosition(PageScrollViewer)
                : Mouse.GetPosition(PageScrollViewer);
            QueueMousePan(panPoint);
            PageStage.Cursor = Cursors.ScrollAll;
            e.Handled = true;
            return;
        }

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
        if (_viewModel?.IsPdfEditing==true) return;
        _pointerRequest++;
        if (_isMouseErasing)
        {
            EndMouseEraser();
            e.Handled = true;
            return;
        }

        if (_isMousePanning && touchDevice is null && PageStage.IsMouseCaptured)
        {
            var target = ReleaseLink(PageStage, position);
            EndMousePan();
            if (target != null) FollowLink(target);
            e.Handled = true;
            return;
        }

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
            _viewModel?.EndHistoryTransaction();
            e.Handled = true;
            return;
        }

        if (_isResizingImage && IsPagePointerCaptured(touchDevice))
        {
            _isResizingImage = false;
            _activeImageResizeHandle = string.Empty;
            _imageInteractionStart = default;
            ReleasePagePointerCapture();
            _viewModel?.EndHistoryTransaction();
            e.Handled = true;
            return;
        }

        if (_isRotatingImage && IsPagePointerCaptured(touchDevice))
        {
            _isRotatingImage = false;
            _imageInteractionStart = default;
            ReleasePagePointerCapture();
            _viewModel?.EndHistoryTransaction();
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
            FinishLassoMutationUndo();
            e.Handled = true;
            return;
        }

        if (_isMovingLassoSelection && IsPagePointerCaptured(touchDevice))
        {
            _isMovingLassoSelection = false;
            _lassoMoveStart = default;
            ReleasePagePointerCapture();
            FinishLassoMutationUndo();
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
        var link = touchDevice == null ? ReleaseLink(PageStage, position) : null;
        ReleasePagePointerCapture();
        if (link != null)
        {
            FollowLink(link);
            e.Handled = true;
            return;
        }

        var endPoint = ClampPoint(position);
        HideSelectionDraftVisual();
        e.Handled = true;
        if (_viewModel is null) return;
        try
        {
            await _viewModel.SelectTextAsync(_viewModel.CurrentPageNumber,_selectionStart,endPoint,
                new Size(PageStage.ActualWidth,PageStage.ActualHeight));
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
        if (_viewModel is { IsChoosingOcrArea:false } vm)
        {
            HideSelectionDraftVisual();
            vm.PreviewTextRange(vm.CurrentPageNumber,startPoint,currentPoint,new Size(PageStage.ActualWidth,PageStage.ActualHeight));
            return;
        }
        var rect = NormalizeRect(new Rect(startPoint, currentPoint));
        if (rect.Width <= 1 || rect.Height <= 1)
        {
            SelectionDraft.Visibility = Visibility.Collapsed;
            return;
        }

        SelectionDraft.Visibility = Visibility.Visible;
        SelectionDraft.Width = rect.Width;
        SelectionDraft.Height = rect.Height;
        Canvas.SetLeft(SelectionDraft, rect.Left);
        Canvas.SetTop(SelectionDraft, rect.Top);
    }

    private void HideSelectionDraftVisual()
    {
        SelectionDraft.Visibility = Visibility.Collapsed;
        SelectionDraft.Width = 0;
        SelectionDraft.Height = 0;
        Canvas.SetLeft(SelectionDraft, 0);
        Canvas.SetTop(SelectionDraft, 0);
    }

    private async Task UpdateSelectableTextCursorAsync(Point position)
    {
        if (_viewModel is null || _viewModel.InputTool != EditorToolKind.Select)
        {
            ResetSelectableTextCursor();
            return;
        }

        if (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
            ScanSelectionDrag.Hit(_viewModel, _viewModel.CurrentPageNumber, position, PageStage.RenderSize))
        {
            CancelSelectableTextCursorProbe();
            _lastTextCursorProbePoint = new Point(double.NaN, double.NaN);
            HideLinkHint();
            PageStage.Cursor = Cursors.SizeAll;
            return;
        }

        if (ShowLinkHint(PageStage, _viewModel.CurrentPageNumber, position) == true || !_viewModel.CurrentPageHasSelectableText)
        {
            CancelSelectableTextCursorProbe();
            _lastTextCursorProbePoint = new Point(double.NaN, double.NaN);
            PageStage.Cursor = Cursors.Hand;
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
            await Task.Delay(TextCursorProbeDebounce, cancellationSource.Token).ConfigureAwait(true);
            cancellationSource.Token.ThrowIfCancellationRequested();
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
                _viewModel.InputTool != EditorToolKind.Select)
            {
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                PageStage.Cursor = hasSelectableText ? Cursors.IBeam : Cursors.Hand;
            }
            else
            {
                Dispatcher.Invoke(() => PageStage.Cursor = hasSelectableText ? Cursors.IBeam : Cursors.Hand);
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
                PageStage.Cursor = Cursors.Hand;
            }
            else
            {
                Dispatcher.Invoke(() => PageStage.Cursor = Cursors.Hand);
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
        PageStage.Cursor = _viewModel?.InputTool == EditorToolKind.Select ? Cursors.Hand : Cursors.Arrow;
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
        if (_viewModel is { IsContinuousPageMode: true } vm)
        {
            FindContinuousPageSurface(vm.CurrentPageNumber)?.UpdateLassoSelectionHandlesVisual();
            return;
        }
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

        var visualBounds = GetSelectionVisualBounds(bounds);
        _viewModel.SetEditableSelectionState(HasLassoSelection);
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

    private Rect GetSelectedContentBounds()
    {
        var inkBounds = GetActiveHandwritingLayer()?.GetSelectedStrokesDisplayBounds() ?? Rect.Empty;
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

    private void BeginLassoMutationUndo()
    {
        if (_lassoMutationUndoActive || _viewModel is null)
        {
            return;
        }

        _lassoMutationUndoActive = true;
        _viewModel.BeginInteractiveEdit();
        GetActiveHandwritingLayer()?.BeginEditGesture();
    }

    private void FinishLassoMutationUndo()
    {
        if (!_lassoMutationUndoActive)
        {
            return;
        }

        GetActiveHandwritingLayer()?.EndEditGesture(commitIfChanged: false);
        _lassoMutationUndoActive = false;
        _viewModel?.EndInteractiveEdit();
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

    private void MoveLassoSelection(Vector displayDelta)
    {
        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return;
        }

        var movedInkCount = GetActiveHandwritingLayer()?.MoveSelectedStrokes(displayDelta, recordHistory: false) ?? 0;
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

        var scaledInkCount = GetActiveHandwritingLayer()?.ScaleSelectedStrokes(scaleX, scaleY, pivotPoint, recordHistory: false) ?? 0;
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

    private static Rect NormalizeRect(Rect rect)
    {
        var x = rect.Width < 0 ? rect.X + rect.Width : rect.X;
        var y = rect.Height < 0 ? rect.Y + rect.Height : rect.Y;
        return new Rect(x, y, Math.Abs(rect.Width), Math.Abs(rect.Height));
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
                if (page != _viewModel.CurrentPageNumber) BeforeReadingJump(this, EventArgs.Empty);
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
