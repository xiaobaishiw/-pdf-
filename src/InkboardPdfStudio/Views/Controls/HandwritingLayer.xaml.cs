using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Diagnostics;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Views.Controls;

public partial class HandwritingLayer : UserControl
{
    private sealed class StrokeHistoryState
    {
        // 历史快照使用压缩 ISF 字节：对大图层（万笔级）来说，逐 Stroke 深拷贝
        // 全量点位比 ISF 保存更慢更占内存；解码只在撤销/重做时发生。
        // 撤销历史带上限：无界增长是长会话“越写越卡”的来源之一；
        // 活跃页保留 30 步，切走的页裁剪到 TrimInactiveHistoryKeep（见 TrimHistoryFor）。
        public BoundedStack<InkHistorySnapshot> UndoSnapshots { get; } = new(30);
        public BoundedStack<InkHistorySnapshot> RedoSnapshots { get; } = new(30);
        public InkHistorySnapshot? LastSnapshot { get; set; }
        public bool SnapshotPending { get; set; }
        public bool IsHooked { get; set; }
        public int DeferredChangeDepth { get; set; }
        public bool HasDeferredChanges { get; set; }
        public InkHistorySnapshot? DeferredSnapshotBeforeChange { get; set; }
    }

    private DispatcherTimer? _historySnapshotTimer;
    private StrokeHistoryState? _pendingHistorySnapshotState;
    private StrokeCollection? _pendingHistorySnapshotStrokes;
    private const int HistorySnapshotDelayMilliseconds = 400;

    private bool _isSelectingInk;
    private bool _isNativeStrokeActive;
    private bool _pendingInputStateApply;
    private DispatcherOperation? _pendingInputStateOperation;
    private InkCanvasEditingMode? _appliedEditingMode;
    private bool? _appliedHitTestVisible;
    private System.ComponentModel.DependencyPropertyDescriptor? _editingModeDescriptor;
    private DispatcherOperation? _editingModeReapplyOperation;
    private bool _editingModeWatchdogAttached;
    private bool _isMouseEraserGesture;
    private bool _isErasingStrokeBatch;
    private bool _isStylusEraserGesture;
    private bool _isExternalStylusEraserGesture;
    private StylusDevice? _stylusEraserDevice;
    private Point _lastStylusErasePoint;
    private int _removedByStylus;
    private double? _externalStylusEraserHitDiameter;
    private readonly List<Point> _lassoPoints = new();
    private StrokeCollection _selectedStrokes = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<StrokeCollection, StrokeHistoryState> _strokeHistory = new();
    private bool _isRestoringHistory;
    private bool _commandRequeryPending;
    private bool _tipHighlightShown;
    private Point _tipHighlightPoint;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Canvas, PenTipTracker> TipTrackers = new();
    private PenTipTracker _tipTracker = new();
    private Point _tipHighlightRenderedPoint;
    private double _tipHighlightRenderedScale;
    private double _tipHighlightRenderedDiameter;
    private bool? _appliedTipHighlightIsTip;
    private bool _tipHighlightGeometryInitialized;
    private SolidColorBrush? _tipHighlightBrush;
    private Color _tipHighlightBrushColor;
    private bool _tipHighlightBrushInitialized;
    private bool _tipHighlightFrameSubscribed;
    private DispatcherTimer? _remoteTipExpiry;
    private long _remoteTipDue;
    private bool _tipHighlightMouseEraserSuppressed;
    private bool _isStylusInContact;
    private long _lastStylusDiagnosticTick;
    private bool _renderedCompact;
    private double _appliedTipHighlightOpacity;
    private readonly MatrixTransform _tipHighlightTransform = new();
    private readonly HoldToShapeGestureController _holdToShapeController = new();
    private readonly List<HoldToShapeSample> _holdToShapeSamples = new();
    private DispatcherTimer? _holdToShapeDwellTimer;
    private HoldToShapeGestureToken _holdToShapeDwellToken;
    private readonly PointCollection _holdToShapePreviewPoints = new();
    private HoldToShapeAdjuster? _holdToShapeAdjuster;
    private HoldToShapeGeometry? _holdToShapeGeometry;
    private HoldToShapeAnchorKind _holdToShapeAnchor;
    private StylusDevice? _holdToShapeDevice;
    private Point _holdToShapeLastPoint;
    private bool _holdToShapeFinalizing;
    private bool _holdToShapeBaselineIsCircle;
    private bool _suppressNativeStrokeCommit;
    private DispatcherOperation? _nativeStrokeSuppressionReleaseOperation;

    private const double TipHighlightDiameter = 20.0;
    /// <summary>单笔采样软上限；超出后隔点抽稀，保证预览与提交开销有界?/summary>
    private const int HoldToShapeSampleSoftLimit = 8192;
    private const double TipHighlightStrokeThickness = 1.5;
    private const double TipHighlightTipBorderThickness = 1.5;
    private const int TrimInactiveHistoryKeep = 5;
    private static readonly TimeSpan TipHighlightFadeDuration = TimeSpan.FromMilliseconds(55);

    public event EventHandler? InkChanged;
    public event EventHandler? InkEdited;

    /// <summary>
    /// 最近一次 InkChanged 新增笔迹的包围盒（仅事件派发期间有效）。
    /// 白板扩容检查用它避免每写一笔都扫描全部笔迹求内容边界。
    /// </summary>
    public Rect? LastInkChangeBounds { get; private set; }

    public static readonly DependencyProperty StrokesProperty =
        DependencyProperty.Register(
            nameof(Strokes),
            typeof(StrokeCollection),
            typeof(HandwritingLayer),
            new PropertyMetadata(null, OnStrokesChanged));

    public static readonly DependencyProperty SelectedToolProperty =
        DependencyProperty.Register(
            nameof(SelectedTool),
            typeof(EditorToolKind),
            typeof(HandwritingLayer),
            new PropertyMetadata(EditorToolKind.Select, OnInputStateChanged));

    public static readonly DependencyProperty IsRecognitionModeEnabledProperty =
        DependencyProperty.Register(
            nameof(IsRecognitionModeEnabled),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInputStateChanged));

    public static readonly DependencyProperty HoldToShapeEnabledProperty =
        DependencyProperty.Register(
            nameof(HoldToShapeEnabled),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInputStateChanged));

    public static readonly DependencyProperty HoldToShapeDwellMillisecondsProperty =
        DependencyProperty.Register(
            nameof(HoldToShapeDwellMilliseconds),
            typeof(int),
            typeof(HandwritingLayer),
            new PropertyMetadata(450));

    public static readonly DependencyProperty IsPenTipHighlightEnabledProperty =
        DependencyProperty.Register(
            nameof(IsPenTipHighlightEnabled),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty IsTemporaryEraserActiveProperty =
        DependencyProperty.Register(
            nameof(IsTemporaryEraserActive),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnTemporaryEraserStateChanged));

    public static readonly DependencyProperty IsTemporarySelectionActiveProperty =
        DependencyProperty.Register(
            nameof(IsTemporarySelectionActive),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInputStateChanged));

    public static readonly DependencyProperty IsTemporaryLassoActiveProperty =
        DependencyProperty.Register(
            nameof(IsTemporaryLassoActive),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInputStateChanged));

    public static readonly DependencyProperty CurrentDrawingAttributesProperty =
        DependencyProperty.Register(
            nameof(CurrentDrawingAttributes),
            typeof(DrawingAttributes),
            typeof(HandwritingLayer),
            new PropertyMetadata(CreateDefaultDrawingAttributes(), OnDrawingAttributesChanged));

    public static readonly DependencyProperty EraserHitDiameterProperty =
        DependencyProperty.Register(
            nameof(EraserHitDiameter),
            typeof(double),
            typeof(HandwritingLayer),
            new PropertyMetadata(2.5, OnEraserHitDiameterChanged));

    public static readonly DependencyProperty DisplayScaleProperty =
        DependencyProperty.Register(
            nameof(DisplayScale),
            typeof(double),
            typeof(HandwritingLayer),
            new PropertyMetadata(1.0, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty TipHighlightExternalScaleProperty =
        DependencyProperty.Register(
            nameof(TipHighlightExternalScale),
            typeof(double),
            typeof(HandwritingLayer),
            new PropertyMetadata(1.0, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty TipHighlightModeProperty =
        DependencyProperty.Register(
            nameof(TipHighlightMode),
            typeof(Editor.Core.TipHighlightMode),
            typeof(HandwritingLayer),
            new PropertyMetadata(Editor.Core.TipHighlightMode.Ring, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty TipHighlightMinimumSizeProperty =
        DependencyProperty.Register(
            nameof(TipHighlightMinimumSize),
            typeof(double),
            typeof(HandwritingLayer),
            new PropertyMetadata(10.0, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty TipHighlightHostProperty =
        DependencyProperty.Register(
            nameof(TipHighlightHost),
            typeof(Canvas),
            typeof(HandwritingLayer),
            new PropertyMetadata(null, OnTipHighlightHostChanged));

    /// <summary>
    /// 深色表面上启用笔迹颜色翻转（默认黑→白）。由工作区按“当前表面显示背
    /// 是否为深色”绑定：白板翻黑后为 true，PDF 页（保持文档原色）恒?false
    /// </summary>
    public static readonly DependencyProperty IsInkColorInversionEnabledProperty =
        DependencyProperty.Register(
            nameof(IsInkColorInversionEnabled),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInkColorInversionChanged));

    /// <summary>每笔“作者色”（存储色）?ISF 属性键：显示色随时可由它重算还原?/summary>
    private static readonly Guid StrokeAuthoredColorKey = new("9F1B24A6-6E2C-4D33-9B6A-5E0C6F2B7A11");

    public HandwritingLayer()
    {
        InitializeComponent();
        TipHighlightVisual.RenderTransform = _tipHighlightTransform;
        // InkCanvas may handle stylus packets internally. Listen at the layer
        // as well (including handled events) so the hover ring keeps receiving
        // every in-air packet and can follow the pen continuously.
        AddHandler(
            Stylus.PreviewStylusMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusInAirMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusInAirMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusInAirMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusDownEvent,
            new StylusDownEventHandler(HandwritingLayer_PreviewStylusDown),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusUpEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusUp),
            handledEventsToo: true);
        AddHandler(
            UIElement.LostStylusCaptureEvent,
            new StylusEventHandler(HandwritingLayer_LostStylusCapture),
            handledEventsToo: true);
        AddHandler(
            Stylus.StylusOutOfRangeEvent,
            new StylusEventHandler(HandwritingLayer_StylusOutOfRange),
            handledEventsToo: true);

        // InkCanvas 会自己改 EditingMode：笔侧键/右键按下时它内置切换?Select（框选）
        // 松开后若事件被吞/焦点切换就可能停?Select。应用层缓存此时仍认为已?Ink
        // ApplyInputState 会永远跳过纠正——表现就是“工具栏显示笔、画布却一直套索框选”
        // 订阅?DP，任何外部改写都清缓存并推迟一拍按当前工具重新对齐
        _editingModeDescriptor = DependencyPropertyDescriptor.FromProperty(
            InkCanvas.EditingModeProperty,
            typeof(InkCanvas));
        Loaded += (_, _) =>
        {
            ApplyTipHighlightHost();
            RefreshTipHighlightTracking();
            AttachEditingModeWatchdog();
            ThemeManager.Shared.ThemeChanged += OnAppThemeChanged;
            ApplyCurrentState();
        };
        Unloaded += (_, _) =>
        {
            EndTipErase("卸载");
            ThemeManager.Shared.ThemeChanged -= OnAppThemeChanged;
            StopTipHighlightWatchdog();
            InkSurface.EndPen();
            InkSurface.TakePenContact();
            DetachEditingModeWatchdog();
            _editingModeReapplyOperation?.Abort();
            _editingModeReapplyOperation = null;
            _isNativeStrokeActive = false;
            _pendingInputStateApply = false;
            _nativeStrokeSuppressionReleaseOperation?.Abort();
            _nativeStrokeSuppressionReleaseOperation = null;
            _pendingInputStateOperation?.Abort();
            _pendingInputStateOperation = null;
            _suppressNativeStrokeCommit = false;
            EndEraserBatchIfNeeded();
            _isStylusEraserGesture = false;
            _isExternalStylusEraserGesture = false;
            _stylusEraserDevice = null;
            _tipHighlightMouseEraserSuppressed = false;
            _isStylusInContact = false;
            FlushPendingHistorySnapshotCore();
            FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true);
            ReleaseHiddenInk();
            HideTipHighlight();
            // An external canvas can outlive a virtualized page. Detach its visual.
            if (TipHighlightVisual.Parent is Canvas parent && parent != TipHighlightOverlay)
            {
                parent.Children.Remove(TipHighlightVisual);
                TipHighlightOverlay.Children.Add(TipHighlightVisual);
            }
        };
        LostMouseCapture += (_, _) =>
        {
            // Mouse promotion can lose capture independently of the pen.
            // It must not end a stylus or workspace-owned history batch.
            if (_isStylusEraserGesture || _isExternalStylusEraserGesture) return;
            EndNativeStrokeTracking();
            ReleaseNativeStrokeSuppression();
            if (_isMouseEraserGesture) EndEraserBatchIfNeeded();
            _isMouseEraserGesture = false;
            _tipHighlightMouseEraserSuppressed = false;
            if (RemotePenMode.Enabled) RefreshTipHighlightTracking();
        };
        DataContextChanged += (_, _) => HideTipHighlight();
        IsVisibleChanged += (_, _) =>
        {
            RefreshTipHighlightTracking();
            if (!IsLoaded) return;
            if (IsVisible) ApplyStrokes(Strokes);
            else ReleaseHiddenInk();
        };
        InkSurface.MouseEnter += (_, _) => RefreshTipHighlightTracking();
        InkSurface.StylusEnter += (_, _) => RefreshTipHighlightTracking();
    }

    public StrokeCollection? Strokes
    {
        get => (StrokeCollection?)GetValue(StrokesProperty);
        set => SetValue(StrokesProperty, value);
    }

    public EditorToolKind SelectedTool
    {
        get => (EditorToolKind)GetValue(SelectedToolProperty);
        set => SetValue(SelectedToolProperty, value);
    }

    public bool IsRecognitionModeEnabled
    {
        get => (bool)GetValue(IsRecognitionModeEnabledProperty);
        set => SetValue(IsRecognitionModeEnabledProperty, value);
    }

    public bool HoldToShapeEnabled
    {
        get => (bool)GetValue(HoldToShapeEnabledProperty);
        set => SetValue(HoldToShapeEnabledProperty, value);
    }

    public int HoldToShapeDwellMilliseconds
    {
        get => (int)GetValue(HoldToShapeDwellMillisecondsProperty);
        set => SetValue(HoldToShapeDwellMillisecondsProperty, Math.Clamp(value, 250, 900));
    }

    public bool HasActiveHoldToShapeSession => _holdToShapeController.State != HoldToShapeGestureState.Idle;

    /// <summary>
    /// 任意擦除手势是否进行中。聚合了临时橡皮?DP 与三条不经过?DP 的入
    /// （InkSurface 内部鼠标/数位笔擦除、工作区鼠标擦除、外侧笔按键擦除），
    /// 是“现在绝不能开始成形采样”的统一判据
    /// </summary>
    public bool IsAnyEraserGestureActive =>
        IsTemporaryEraserActive ||
        _isMouseEraserGesture ||
        _isStylusEraserGesture ||
        _isExternalStylusEraserGesture ||
        _isErasingStrokeBatch;

    /// <summary>
    /// 书写层当前是否处于落笔手势中（书写、擦除或停顿成形）。
    /// 滚动优化据此避免在笔画期间把实时笔迹光栅化进旧的滚动缓存。
    /// </summary>
    public bool IsInkGestureActive =>
        _isNativeStrokeActive ||
        IsAnyEraserGestureActive ||
        HasActiveHoldToShapeSession;

    public bool IsPenTipHighlightEnabled
    {
        get => (bool)GetValue(IsPenTipHighlightEnabledProperty);
        set => SetValue(IsPenTipHighlightEnabledProperty, value);
    }

    public bool IsTemporaryEraserActive
    {
        get => (bool)GetValue(IsTemporaryEraserActiveProperty);
        set => SetValue(IsTemporaryEraserActiveProperty, value);
    }

    public bool IsTemporarySelectionActive
    {
        get => (bool)GetValue(IsTemporarySelectionActiveProperty);
        set => SetValue(IsTemporarySelectionActiveProperty, value);
    }

    public bool IsTemporaryLassoActive
    {
        get => (bool)GetValue(IsTemporaryLassoActiveProperty);
        set => SetValue(IsTemporaryLassoActiveProperty, value);
    }

    public DrawingAttributes CurrentDrawingAttributes
    {
        get => (DrawingAttributes)GetValue(CurrentDrawingAttributesProperty);
        set => SetValue(CurrentDrawingAttributesProperty, value);
    }

    public double EraserHitDiameter
    {
        get => (double)GetValue(EraserHitDiameterProperty);
        set => SetValue(EraserHitDiameterProperty, value);
    }

    public double DisplayScale
    {
        get => (double)GetValue(DisplayScaleProperty);
        set => SetValue(DisplayScaleProperty, value);
    }

    public double TipHighlightExternalScale
    {
        get => (double)GetValue(TipHighlightExternalScaleProperty);
        set => SetValue(TipHighlightExternalScaleProperty, value);
    }

    /// <summary>笔尖高亮样式：光标环 / 笔尖圆点（圆点按笔迹粗细、带最小尺寸）?/summary>
    public Editor.Core.TipHighlightMode TipHighlightMode
    {
        get => (Editor.Core.TipHighlightMode)GetValue(TipHighlightModeProperty);
        set => SetValue(TipHighlightModeProperty, value);
    }

    /// <summary>笔尖圆点的最小显示尺寸（屏幕像素）?/summary>
    public double TipHighlightMinimumSize
    {
        get => (double)GetValue(TipHighlightMinimumSizeProperty);
        set => SetValue(TipHighlightMinimumSizeProperty, value);
    }

    /// <summary>
    /// 屏幕空间的渲染宿主画布。设置后笔尖高亮画在宿主上（世界之外），
    /// 不再随画布滚?缩放/平移缓存移动；为空时退回控件内部覆盖层
    /// </summary>
    public Canvas? TipHighlightHost
    {
        get => (Canvas?)GetValue(TipHighlightHostProperty);
        set => SetValue(TipHighlightHostProperty, value);
    }

    public bool IsInkColorInversionEnabled
    {
        get => (bool)GetValue(IsInkColorInversionEnabledProperty);
        set => SetValue(IsInkColorInversionEnabledProperty, value);
    }

    internal bool CacheWhiteboardTranslations { get; set; }

    public bool CanUndo => TryGetCurrentHistoryState(out var state) && state.UndoSnapshots.Count > 0;
    public bool CanRedo => TryGetCurrentHistoryState(out var state) && state.RedoSnapshots.Count > 0;
    public bool HasSelection => _selectedStrokes.Count > 0;

    public void BeginEditGesture()
        => BeginHistoryBatch();

    public void EndEditGesture(bool commitIfChanged = true)
        => EndHistoryBatch(commitIfChanged);

    public void BeginEraserGesture()
    {
        // 工作区右?鼠标擦除可能绕过 EditorLayout 的快捷键派发
        // 因此在真正打开擦除批次的最底层再收尾一次，禁止成形会话继续采样擦除轨迹
        // 擦除是“丢弃当前笔迹”的明确意图：按下擦除时不再把半截轨迹写进文档，
        // 否则表现为“擦除的同时又写了一笔”
        FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true, discardInFlightInk: true);
        SuppressNativeStrokeCommit();
        BeginEraserBatchIfNeeded();
        ApplyInputState();
    }

    public void EndEraserGesture()
    {
        EndEraserBatchIfNeeded();
        // Workspace mouse-up is handled outside the ink canvas. Do not wait
        // for another routed up that may never reach this layer. A pen still
        // touching the page keeps its native-stroke guard until its own up.
        if (Stylus.CurrentStylusDevice is not { InAir: false } && Mouse.LeftButton != MouseButtonState.Pressed)
            ReleaseNativeStrokeSuppression();
        ApplyInputState();
    }

    // EditorLayout owns the stylus barrel-button gesture. This explicit state
    // keeps that temporary mode active even when the pen was hovering when the
    // button was pressed and the tip packets arrive later.
    public void BeginStylusEraserGesture(Point point, double? hitDiameter = null)
    {
        FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true, discardInFlightInk: true);
        SuppressNativeStrokeCommit();
        _isExternalStylusEraserGesture = true;
        _externalStylusEraserHitDiameter = hitDiameter is > 0 ? hitDiameter : null;
        BeginEraserBatchIfNeeded();
        ApplyInputState();
        EraseStrokesAtPoint(point);
    }

    public void EndStylusEraserGesture()
    {
        _isExternalStylusEraserGesture = false;
        _externalStylusEraserHitDiameter = null;
        EndEraserBatchIfNeeded();
        ApplyInputState();
    }

    public bool EraseStrokesAtPoint(Point displayPoint)
    {
        // Workspace and right-button input are outside the scaled grid.
        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        return EraseInkAt(new Point(displayPoint.X / scale, displayPoint.Y / scale));
    }

    // InkSurface.GetPosition and GetStylusPoints already return unscaled page
    // coordinates. Applying DisplayScale twice misses the ink at almost any zoom.
    private bool EraseInkAt(Point basePoint, Point[]? path = null)
    {
        var strokes = InkSurface.Strokes;
        if (strokes is null || strokes.Count == 0)
        {
            return false;
        }

        var hitDiameter = _isExternalStylusEraserGesture && _externalStylusEraserHitDiameter is { } externalDiameter
            ? Math.Max(0.5, externalDiameter)
            : GetEraserHitDiameter();
        var hits = (path is null ? strokes.HitTest(basePoint, hitDiameter) :
                strokes.HitTest(path, InkSurface.EraserShape))
            .Distinct()
            .ToArray();
        if (hits.Length == 0)
        {
            hits = strokes
                .Where(stroke => InkStrokeHitTesting.IsHit(stroke, basePoint, hitDiameter))
                .ToArray();
        }

        if (hits.Length == 0)
        {
            return false;
        }

        BeginEraserBatchIfNeeded();
        foreach (var stroke in hits)
        {
            strokes.Remove(stroke);
        }

        if (_isStylusEraserGesture) _removedByStylus += hits.Length;
        SetInkSelection(_selectedStrokes.Where(strokes.Contains));
        InkChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Undo()
    {
        if (!TryGetCurrentHistoryState(out var state) || InkSurface.Strokes is null || state.UndoSnapshots.Count == 0)
        {
            return;
        }

        FlushPendingHistorySnapshot(state);
        var currentSnapshot = InkHistorySnapshot.Capture(InkSurface.Strokes, state.LastSnapshot);
        var previousSnapshot = state.UndoSnapshots.Pop();
        state.RedoSnapshots.Push(currentSnapshot);
        RestoreStrokeCollection(InkSurface.Strokes, previousSnapshot);
        state.LastSnapshot = previousSnapshot;
        InkChanged?.Invoke(this, EventArgs.Empty);
        RequestCommandRequery();
    }

    public void Redo()
    {
        if (!TryGetCurrentHistoryState(out var state) || InkSurface.Strokes is null || state.RedoSnapshots.Count == 0)
        {
            return;
        }

        FlushPendingHistorySnapshot(state);
        var currentSnapshot = InkHistorySnapshot.Capture(InkSurface.Strokes, state.LastSnapshot);
        var nextSnapshot = state.RedoSnapshots.Pop();
        state.UndoSnapshots.Push(currentSnapshot);
        RestoreStrokeCollection(InkSurface.Strokes, nextSnapshot);
        state.LastSnapshot = nextSnapshot;
        InkEdited?.Invoke(this, EventArgs.Empty);
        InkChanged?.Invoke(this, EventArgs.Empty);
        RequestCommandRequery();
    }

    public int SelectStrokesInsideLasso(IReadOnlyList<Point> displayLassoPoints)
    {
        if (InkSurface.Strokes is null || displayLassoPoints.Count < 3)
        {
            ClearInkSelection();
            return 0;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var baseLassoPoints = displayLassoPoints
            .Select(point => new Point(point.X / scale, point.Y / scale))
            .ToArray();

        var selectedStrokes = InkLassoSelection.SelectStrokes(InkSurface.Strokes, baseLassoPoints, 80);
        SetInkSelection(selectedStrokes);
        return selectedStrokes.Count;
    }

    public bool SelectStrokeAtPoint(Point displayPoint, bool toggleSelection = false)
    {
        if (InkSurface.Strokes is null)
        {
            return false;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var basePoint = new Point(displayPoint.X / scale, displayPoint.Y / scale);
        var hitDiameter = Math.Max(8, 18 / scale);
        var hits = InkSurface.Strokes.HitTest(basePoint, hitDiameter);
        if (hits.Count == 0)
        {
            if (!toggleSelection)
            {
                ClearInkSelection();
            }
            return false;
        }

        var target = hits[^1];
        var selected = new StrokeCollection(_selectedStrokes);
        if (toggleSelection)
        {
            if (selected.Contains(target))
            {
                selected.Remove(target);
            }
            else
            {
                selected.Add(target);
            }
        }
        else if (!selected.Contains(target))
        {
            selected.Clear();
            selected.Add(target);
        }

        SetInkSelection(selected);
        return true;
    }

    public bool IsPointOverStroke(Point displayPoint)
    {
        if (InkSurface.Strokes is null || InkSurface.Strokes.Count == 0)
        {
            return false;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var basePoint = new Point(displayPoint.X / scale, displayPoint.Y / scale);
        var hitDiameter = Math.Max(8, 18 / scale);
        return InkSurface.Strokes.HitTest(basePoint, hitDiameter).Count > 0;
    }

    public int SelectAllStrokes()
    {
        if (InkSurface.Strokes is null || InkSurface.Strokes.Count == 0)
        {
            ClearInkSelection();
            return 0;
        }

        SetInkSelection(InkSurface.Strokes);
        return InkSurface.Strokes.Count;
    }

    public void ClearInkSelection()
    {
        SetInkSelection(Array.Empty<Stroke>());
    }

    public int ApplySelectedStrokeColor(Color color)
    {
        var strokes = InkSurface.Strokes;
        var selected = new StrokeCollection(_selectedStrokes);
        if (strokes is null || selected.Count == 0)
        {
            return 0;
        }

        ExecuteHistoryBatch(() =>
        {
            foreach (var stroke in selected)
            {
                // color 是作者色（工具色）；登记后再映射显示色
                SetStrokeAuthoredColor(stroke, color);
                var attributes = stroke.DrawingAttributes.Clone();
                attributes.Color = ThemeDisplayColor.MapInk(color, IsInkColorInversionEnabled);
                stroke.DrawingAttributes = attributes;
            }
        });
        InkEdited?.Invoke(this, EventArgs.Empty);
        InkChanged?.Invoke(this, EventArgs.Empty);
        return selected.Count;
    }

    public int ApplySelectedStrokeThickness(double thickness)
    {
        var strokes = InkSurface.Strokes;
        var selected = new StrokeCollection(_selectedStrokes);
        if (strokes is null || selected.Count == 0 || double.IsNaN(thickness) || double.IsInfinity(thickness))
        {
            return 0;
        }

        var clamped = Math.Clamp(thickness, 0.5, 60);
        ExecuteHistoryBatch(() =>
        {
            foreach (var stroke in selected)
            {
                var attributes = stroke.DrawingAttributes.Clone();
                attributes.Width = clamped;
                attributes.Height = clamped;
                stroke.DrawingAttributes = attributes;
            }
        });
        InkEdited?.Invoke(this, EventArgs.Empty);
        InkChanged?.Invoke(this, EventArgs.Empty);
        return selected.Count;
    }

    public int DeleteSelectedStrokes(bool recordHistory = true)
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = new StrokeCollection(_selectedStrokes);
        if (strokes is null || selectedStrokes.Count == 0)
        {
            return 0;
        }

        void DeleteSelectedStrokesCore()
        {
            var strokesToRemove = selectedStrokes.ToList();
            SetInkSelection(Array.Empty<Stroke>());
            foreach (var stroke in strokesToRemove)
            {
                strokes.Remove(stroke);
            }
        }

        if (recordHistory)
        {
            ExecuteHistoryBatch(DeleteSelectedStrokesCore);
        }
        else
        {
            DeleteSelectedStrokesCore();
        }

        return selectedStrokes.Count;
    }

    public bool IsPointOverSelectedStrokes(Point displayPoint)
    {
        var selectedStrokes = _selectedStrokes;
        if (selectedStrokes.Count == 0)
        {
            return false;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var basePoint = new Point(displayPoint.X / scale, displayPoint.Y / scale);
        var hitDiameter = Math.Max(6, 14 / scale);
        return selectedStrokes.HitTest(basePoint, hitDiameter).Count > 0;
    }

    public int MoveSelectedStrokes(Vector displayDelta, bool recordHistory = true)
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = new StrokeCollection(_selectedStrokes);
        if (strokes is null || selectedStrokes.Count == 0)
        {
            return 0;
        }

        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return 0;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var transform = Matrix.Identity;
        transform.Translate(displayDelta.X / scale, displayDelta.Y / scale);

        var state = GetOrCreateHistoryState(strokes);
        if (recordHistory && state.LastSnapshot is not null)
        {
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        if (recordHistory)
        {
            state.RedoSnapshots.Clear();
        }
        selectedStrokes.Transform(transform, false);
        if (recordHistory)
        {
            state.LastSnapshot = InkHistorySnapshot.Capture(strokes, state.LastSnapshot);
        }
        RequestCommandRequery();
        return selectedStrokes.Count;
    }

    public Rect GetSelectedStrokesDisplayBounds()
    {
        var selectedStrokes = _selectedStrokes;
        if (selectedStrokes.Count == 0)
        {
            return Rect.Empty;
        }

        var baseBounds = selectedStrokes.GetBounds();
        if (baseBounds.IsEmpty)
        {
            return Rect.Empty;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        return new Rect(
            baseBounds.X * scale,
            baseBounds.Y * scale,
            baseBounds.Width * scale,
            baseBounds.Height * scale);
    }

    public int ScaleSelectedStrokes(double scaleFactor, Point displayCenter, bool recordHistory = true)
        => ScaleSelectedStrokes(scaleFactor, scaleFactor, displayCenter, recordHistory);

    public int ScaleSelectedStrokes(
        double scaleX,
        double scaleY,
        Point displayCenter,
        bool recordHistory = true)
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = new StrokeCollection(_selectedStrokes);
        if (strokes is null || selectedStrokes.Count == 0)
        {
            return 0;
        }

        if (double.IsNaN(scaleX) || double.IsInfinity(scaleX) ||
            double.IsNaN(scaleY) || double.IsInfinity(scaleY) ||
            (Math.Abs(scaleX - 1.0) < 0.001 && Math.Abs(scaleY - 1.0) < 0.001))
        {
            return 0;
        }

        var baseBounds = selectedStrokes.GetBounds();
        if (baseBounds.IsEmpty)
        {
            return 0;
        }

        var clampedScaleX = Math.Clamp(scaleX, 0.2, 5.0);
        var clampedScaleY = Math.Clamp(scaleY, 0.2, 5.0);
        if ((baseBounds.Width * clampedScaleX) < 2 || (baseBounds.Height * clampedScaleY) < 2)
        {
            return 0;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var baseCenter = new Point(displayCenter.X / scale, displayCenter.Y / scale);
        var transform = Matrix.Identity;
        transform.ScaleAt(clampedScaleX, clampedScaleY, baseCenter.X, baseCenter.Y);

        var state = GetOrCreateHistoryState(strokes);
        if (recordHistory && state.LastSnapshot is not null)
        {
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        if (recordHistory)
        {
            state.RedoSnapshots.Clear();
        }
        selectedStrokes.Transform(transform, true);
        if (recordHistory)
        {
            state.LastSnapshot = InkHistorySnapshot.Capture(strokes, state.LastSnapshot);
        }
        RequestCommandRequery();
        return selectedStrokes.Count;
    }

    private static void OnStrokesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyStrokes((StrokeCollection?)e.NewValue);
    }

    private static void OnInputStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        if (e.Property.Name == nameof(SelectedTool))
        {
            // 手动切走橡皮擦时收掉所有擦除手势残留。鼠标擦除的 Up 事件在
            // 数位笔提升鼠标/捕获被夺走时可能永远收不到，旧实现会把这个
            // 状态一路带进钢笔/荧光笔：落笔既画新笔迹，又按擦除路径删内容。
            control.ClearStaleEraserGestureState();
        }

        if (control.HasActiveHoldToShapeSession &&
            (!control.HoldToShapeEnabled || control.SelectedTool != EditorToolKind.Pen ||
             control.IsTemporaryEraserActive || control.IsTemporarySelectionActive || control.IsTemporaryLassoActive))
        {
            control.FinalizeActiveHoldToShapeSession(
                suppressUntilTipUp: true,
                discardInFlightInk: control.SelectedTool == EditorToolKind.Eraser || control.IsTemporaryEraserActive);
        }

        // 输入状态逐属性落盘：任何来源（绑?代码）改写工具或临时状态都会在此现形，
        // ?[Tool] 调用链互为交叉验证
        DebugLog.Write(
            $"[InputState] {e.Property.Name}: tool={control.SelectedTool}, " +
            $"tempEraser={control.IsTemporaryEraserActive}, tempSelect={control.IsTemporarySelectionActive}, " +
            $"tempLasso={control.IsTemporaryLassoActive}, hitTest={control.IsHitTestVisible}");
        control.ApplyInputState();
        control.RefreshTipHighlightTracking();
    }

    /// <summary>
    /// 临时橡皮擦历史走 OnTipHighlightPropertyChanged（它不参?OnInputStateChanged
    /// 因为擦除?EditorLayout 的显?EraseStrokesAtPoint 驱动），因此上面的会话收
    /// 守卫永远看不到它。这里必须单独补上，否则按住侧键/E键擦除时停顿成形会话
    /// 仍在采样，松手就把整条“擦除轨迹”当成一笔写进文档——擦除和书写同时生效
    /// </summary>
    private static void OnTemporaryEraserStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HandwritingLayer control)
        {
            return;
        }

        if (control.HasActiveHoldToShapeSession)
        {
            // 临时橡皮擦是“丢弃当前笔迹”的明确意图：按下它时不再安全提交，
            // 否则表现为“擦除的同时又写了一笔”
            control.FinalizeActiveHoldToShapeSession(
                suppressUntilTipUp: true,
                discardInFlightInk: e.NewValue is true);
        }

        if (e.NewValue is true)
        {
            control.SuppressNativeStrokeCommit();
        }
        else
        {
            // 临时橡皮擦结束同样不能把外部擦除手势残留带进下一个工具。
            control.ClearStaleEraserGestureState();
        }

        // 无条件应用一次：显式收尾入口（侧?键盘/右键）通常跑在 BeginTemporaryEraser
        // 之前，那一?ResolveInputTool 还是 Pen，EditingMode 会被设成 Ink 且无人还原
        // 必须?DP 已经?true 的此刻再应用，让它切?EraseByStroke——否则任何漏网的
        // Down 事件都会?InkCanvas 在擦除的同时写出一条笔迹
        control.ApplyInputState();

        // ?OnInputStateChanged 同格式，便于从日志确认实际走的是哪条橡皮擦入
        // （右键擦除不改这?DP，日志里就不会出?tempEraser=True）
        DebugLog.Write(
            $"[InputState] {e.Property.Name}: tool={control.SelectedTool}, " +
            $"tempEraser={control.IsTemporaryEraserActive}, tempSelect={control.IsTemporarySelectionActive}, " +
            $"tempLasso={control.IsTemporaryLassoActive}, hitTest={control.IsHitTestVisible}");

        OnTipHighlightPropertyChanged(d, e);
    }

    private static void OnInkColorInversionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyDrawingAttributes(control.CurrentDrawingAttributes);
        control.ApplyThemeStrokeMapping();
        if (control._tipHighlightShown)
        {
            control.UpdateTipHighlightBrush();
        }
    }

    private static void OnTipHighlightPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HandwritingLayer control)
        {
            return;
        }

        control.RefreshTipHighlightTracking();
    }

    private static void OnTipHighlightHostChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HandwritingLayer control)
        {
            control.ApplyTipHighlightHost();
            control.RefreshTipHighlightTracking();
        }
    }

    private static void OnDrawingAttributesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyDrawingAttributes((DrawingAttributes?)e.NewValue);
        if (control._tipHighlightShown)
        {
            control.UpdateTipHighlightBrush();
        }
    }

    private static void OnEraserHitDiameterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyEraserHitDiameter();
    }

    private void ApplyCurrentState()
    {
        ApplyStrokes(Strokes);
        ApplyDrawingAttributes(CurrentDrawingAttributes);
        ApplyEraserHitDiameter();
        ApplyInputState();
    }

    private void ReleaseHiddenInk()
    {
        EndTipErase("页面隐藏");
        // A collapsed InkCanvas still rebuilds its drawing when strokes move.
        // The model owns the collection. Leave only the active presenter attached.
        var previous = InkSurface.Strokes;
        FlushPendingHistorySnapshotCore();
        DetachHistoryTracking(previous);
        TrimHistoryFor(previous);
        if (ReferenceEquals(previous, Strokes) || previous.Count > 0)
        {
            InkSurface.Strokes = new StrokeCollection();
        }
    }

    private void ApplyStrokes(StrokeCollection? strokes)
    {
        if (!IsLoaded || !IsVisible)
        {
            return;
        }

        if (strokes is null)
        {
            // 绑定瞬时?null（标?数据上下文切换）时保留当前笔迹集合，
            // 否则会把可见笔迹替换成孤儿空集合，表现为“写一笔消失一笔”
            return;
        }

        var previousStrokes = InkSurface.Strokes;
        if (previousStrokes is not null && !ReferenceEquals(previousStrokes, strokes))
        {
            EndTipErase("切页");
            // 切页/切层前先把待拍快照落定，否则新集合会覆盖旧页尚未编码的末几笔
            FlushPendingHistorySnapshotCore();
            // 切走的页（不再持有的集合）把撤销快照裁到最近几步：
            // 每页一份全量克隆，写过的页越多内存越大，是大文件“越写越卡”的来源
            DetachHistoryTracking(previousStrokes);
            TrimHistoryFor(previousStrokes);
        }

        // Mapping a newly opened page assigns its authored colors. Do this
        // before capturing the baseline, or the first idle flush needlessly
        // encodes every stroke again and the first undo loses that metadata.
        MapStrokeColors(strokes);
        InkSurface.Strokes = strokes;
        AttachHistoryTracking(InkSurface.Strokes);
        ResetInkSelection();
    }

    /// <summary>切走的页只保留最近几步撤销/重做，释放内存（保留跨页撤销能力）?/summary>
    private void TrimHistoryFor(StrokeCollection strokes)
    {
        if (_strokeHistory.TryGetValue(strokes, out var state))
        {
            state.UndoSnapshots.Trim(TrimInactiveHistoryKeep);
            state.RedoSnapshots.Trim(TrimInactiveHistoryKeep);
        }
    }

    private void ApplyDrawingAttributes(DrawingAttributes? attributes)
    {
        if (!IsLoaded)
        {
            return;
        }

        // CurrentDrawingAttributes（DP）始终保持作者色；进?InkCanvas 渲染
        // 才映射显示色（暗色深色表面上的黑色字迹→白）。原生新笔迹复制的是
        // DefaultDrawingAttributes 的显示色，作者色?collection 变化钩子登记
        var authored = attributes ?? CreateDefaultDrawingAttributes();
        var display = authored.Clone();
        display.IgnorePressure = false;
        display.Color = ThemeDisplayColor.MapInk(display.Color, IsInkColorInversionEnabled);
        InkSurface.DefaultDrawingAttributes = display;
        ApplyEraserHitDiameter();
        if (_tipHighlightShown)
        {
            UpdateTipHighlightBrush();
        }
    }

    /// <summary>
    /// 按当前主题重写所有笔迹的显示色：每笔以登记的“作者色”（存储色）为输
    /// 重新映射，因此主题来回切?100% 可逆，存储数据永不被改动
    /// </summary>
    private void ApplyThemeStrokeMapping() => MapStrokeColors(InkSurface.Strokes);

    private void MapStrokeColors(StrokeCollection? strokes)
    {
        if (strokes is null)
        {
            return;
        }

        var invert = IsInkColorInversionEnabled;
        foreach (var stroke in strokes)
        {
            if (!TryGetStrokeAuthoredColor(stroke, out var authored))
            {
                authored = stroke.DrawingAttributes.Color;
                SetStrokeAuthoredColor(stroke, authored);
            }

            var display = ThemeDisplayColor.MapInk(authored, invert);
            if (stroke.DrawingAttributes.Color != display)
            {
                var attributes = stroke.DrawingAttributes.Clone();
                attributes.Color = display;
                stroke.DrawingAttributes = attributes;
            }
        }
    }

    /// <summary>登记笔迹的作者色（存储色），?ISF 一起跨粘贴/撤销保留?/summary>
    public static void SetStrokeAuthoredColor(Stroke stroke, Color authoredColor)
    {
        var argb = (uint)authoredColor.A << 24 | (uint)authoredColor.R << 16 | (uint)authoredColor.G << 8 | authoredColor.B;
        if (stroke.ContainsPropertyData(StrokeAuthoredColorKey))
        {
            stroke.RemovePropertyData(StrokeAuthoredColorKey);
        }

        stroke.AddPropertyData(StrokeAuthoredColorKey, argb);
    }

    public static bool TryGetStrokeAuthoredColor(Stroke stroke, out Color authoredColor)
    {
        if (stroke.ContainsPropertyData(StrokeAuthoredColorKey))
        {
            // ISF 往返后整数类型可能变宽/变窄，三种整型都接受
            var value = stroke.GetPropertyData(StrokeAuthoredColorKey);
            uint argb;
            if (value is uint unsigned)
            {
                argb = unsigned;
            }
            else if (value is int signed)
            {
                argb = (uint)signed;
            }
            else if (value is long wide)
            {
                argb = (uint)wide;
            }
            else
            {
                argb = 0;
                value = null;
            }

            if (value is not null)
            {
                authoredColor = Color.FromArgb(
                    (byte)(argb >> 24),
                    (byte)(argb >> 16),
                    (byte)(argb >> 8),
                    (byte)argb);
                return true;
            }
        }

        authoredColor = default;
        return false;
    }

    private void ApplyEraserHitDiameter()
    {
        if (!IsLoaded)
        {
            return;
        }

        var diameter = double.IsFinite(EraserHitDiameter) && EraserHitDiameter > 0
            ? EraserHitDiameter
            : 0.5;
        InkSurface.EraserShape = new EllipseStylusShape(Math.Max(0.5, diameter), Math.Max(0.5, diameter));
    }

    private void ApplyInputState()
    {
        if (!IsLoaded)
        {
            return;
        }

        var inputTool = ResolveInputTool();
        if (inputTool == EditorToolKind.Eraser || IsAnyEraserGestureActive)
        {
            // 擦除必须拥有最高优先级：E/侧键可能在原生书写跟踪内按下
            // 若继续等待抬笔，同一数据包会一边被显式擦除、一边交?InkCanvas
            // ?Ink 模式形成第二条笔迹。这里立即关闭原生收集，保留擦除路径
            _pendingInputStateApply = false;
            ApplyInkCanvasInputState(InkCanvasEditingMode.EraseByStroke, true);
            return;
        }

        if (_suppressNativeStrokeCommit)
        {
            // 当前落笔属于“会?擦除”窗口（含擦除刚结束但笔尖未抬）
            // 一律禁止原生收集。若此刻放回 Ink，余下的拖动会被 InkCanvas
            // 实时画成一条跟着擦除路径的笔迹——这正是“擦除和写字同时生效”
            _pendingInputStateApply = false;
            ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);
            return;
        }

        if (_isNativeStrokeActive)
        {
            // 非擦除的书写中状态切换推迟到抬笔提交之后，否则中途切
            // EditingMode/IsHitTestVisible 会让 InkCanvas 丢弃正在书写的动态笔迹，
            // 表现为“写一笔消失一笔”（幻影笔按?工具临时切换都可能在拖动中触发）
            _pendingInputStateApply = true;
            return;
        }

        // 笔迹始终?InkCanvas 原生实时渲染，保持笔尖上报的几何和压感
        //
        // 会话期间我们不再?e.Handled 拦截路由事件——那会同时掐?WPF 
        // Stylus→Mouse 提升?StylusButton 派发，EditorLayout 的笔快捷键随之失效
        // 作为替代，“原生不落笔”改由这里结构化保证：只要会话还在，
        // EditingMode 恒为 None，无论谁中途调用本方法都不会重新打开收集
        if (HasActiveHoldToShapeSession)
        {
            // 必须保持可命中：EditorLayout ?stylus.DirectlyOver / OriginalSource
            // 判断“事件是否落在画布上”，IsHitTestVisible=false 会让快捷键上下文判定失败
            ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);
        }
        else
        {
            var mode = ResolveEditingMode(inputTool, IsRecognitionModeEnabled);
            ApplyInkCanvasInputState(
                mode,
                ShouldAllowInkSelection(inputTool, IsRecognitionModeEnabled) || mode != InkCanvasEditingMode.None);
        }

        if (_isSelectingInk && !ShouldAllowInkSelection(inputTool, IsRecognitionModeEnabled))
        {
            ClearLassoDraft();
        }
    }

    /// <summary>
    /// 幂等写入 InkCanvas 输入态：EditingMode/IsHitTestVisible 的重复赋值会
    /// InkCanvas 重配动态渲染器，落笔瞬间被 StylusDown 与提升的 MouseLeftButtonDown
    /// 各调一次时会出现可感知的顿挫。目标值不变时直接跳过写入
    /// </summary>
    private void ApplyInkCanvasInputState(InkCanvasEditingMode mode, bool hitTestVisible)
    {
        // 与实?DP 值比较，不能只看缓存：InkCanvas 自身会在笔侧?右键按下
        // ?EditingMode 换成 Select（框选），缓存却仍认为已是目标模式，于是
        // 永远跳过纠正——用户看到的就是“工具栏显示笔、画布一直套索框选”
        if (InkSurface.EditingMode != mode)
        {
            InkSurface.EditingMode = mode;
        }

        _appliedEditingMode = mode;

        if (InkSurface.IsHitTestVisible != hitTestVisible)
        {
            InkSurface.IsHitTestVisible = hitTestVisible;
        }

        _appliedHitTestVisible = hitTestVisible;
    }

    private void AttachEditingModeWatchdog()
    {
        if (_editingModeWatchdogAttached || _editingModeDescriptor is null)
        {
            return;
        }

        _editingModeDescriptor.AddValueChanged(InkSurface, InkSurface_EditingModeChanged);
        _editingModeWatchdogAttached = true;
    }

    private void DetachEditingModeWatchdog()
    {
        if (!_editingModeWatchdogAttached || _editingModeDescriptor is null)
        {
            return;
        }

        _editingModeDescriptor.RemoveValueChanged(InkSurface, InkSurface_EditingModeChanged);
        _editingModeWatchdogAttached = false;
    }

    /// <summary>
    /// EditingMode 看门狗：任何非当前工具期望的改写（典型是 InkCanvas 内置
    /// 侧键/右键框?Select）都会清缓存并推迟一拍重新对齐，杜绝“笔工具被框选劫持”
    /// </summary>
    private void InkSurface_EditingModeChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (InkSurface.EditingMode == ResolveExpectedEditingMode())
        {
            _appliedEditingMode = InkSurface.EditingMode;
            return;
        }

        var expectedMode = ResolveExpectedEditingMode();
        DebugLog.Write(
            $"[InputState] editing-mode drift corrected: actual={InkSurface.EditingMode}, " +
            $"expected={expectedMode}, tool={ResolveInputTool()}");
        _appliedEditingMode = null;

        // InkCanvas 在落笔的同一事件里切到内置 Select 会先画出一段框选/落点
        // 指示；等到 Input 优先级再纠正，第一段输入已经被它消费，起点会留下
        // 一个瞬时的笔尖残影。笔/荧光笔期望 Ink 时立即改回，后续输入直接
        // 按书写处理；其它漂移仍走推迟路径，避免打断正在收尾的手势。
        if (expectedMode == InkCanvasEditingMode.Ink &&
            InkSurface.EditingMode == InkCanvasEditingMode.Select)
        {
            InkSurface.EditingMode = expectedMode;
            _appliedEditingMode = expectedMode;
            return;
        }

        if (_editingModeReapplyOperation is { Status: DispatcherOperationStatus.Pending })
        {
            return;
        }

        _editingModeReapplyOperation = Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                _editingModeReapplyOperation = null;
                if (IsLoaded)
                {
                    ApplyInputState();
                }
            }));
    }

    private InkCanvasEditingMode ResolveExpectedEditingMode()
    {
        var inputTool = ResolveInputTool();
        if (inputTool == EditorToolKind.Eraser || IsAnyEraserGestureActive)
        {
            return InkCanvasEditingMode.EraseByStroke;
        }

        if (_suppressNativeStrokeCommit || HasActiveHoldToShapeSession)
        {
            return InkCanvasEditingMode.None;
        }

        return ResolveEditingMode(inputTool, IsRecognitionModeEnabled);
    }

    private void EndNativeStrokeTracking()
    {
        _isNativeStrokeActive = false;
        if (!_pendingInputStateApply)
        {
            return;
        }

        _pendingInputStateApply = false;
        // InkCanvas 在当前输入事件的后续处理中提交动态笔迹；
        // 推迟到整个事件派发完成后再应用输入状态，避免提交前切换模式
        // 合并排队：连续收尾最多保留一个待应用操作，不叠加调度
        if (_pendingInputStateOperation is not null)
        {
            return;
        }

        _pendingInputStateOperation = Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                _pendingInputStateOperation = null;
                ApplyInputState();
            }));
    }

    private static InkCanvasEditingMode ResolveEditingMode(EditorToolKind tool, bool recognitionModeEnabled)
    {
        return tool switch
        {
            EditorToolKind.Pen => InkCanvasEditingMode.Ink,
            EditorToolKind.Highlighter => InkCanvasEditingMode.Ink,
            EditorToolKind.Eraser => InkCanvasEditingMode.EraseByStroke,
            EditorToolKind.Lasso => InkCanvasEditingMode.None,
            EditorToolKind.Select when recognitionModeEnabled => InkCanvasEditingMode.None,
            EditorToolKind.Select => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.None,
        };
    }

    private static bool ShouldAllowInkSelection(EditorToolKind tool, bool recognitionModeEnabled)
        => false;

    private EditorToolKind ResolveInputTool()
        => IsTemporaryEraserActive
            ? EditorToolKind.Eraser
            : IsTemporarySelectionActive
                ? EditorToolKind.Select
                : IsTemporaryLassoActive
                    ? EditorToolKind.Lasso
                    : SelectedTool;

    /// <summary>
    /// 工具已不再是橡皮擦时，清掉所有擦除手势状态。擦除的 Up/Release
    /// 事件在数位笔提升鼠标、捕获被夺走或页面切换时都可能丢失；
    /// 残留的 <see cref="IsAnyEraserGestureActive"/> 会让后续每一笔
    /// 都被 InkCanvas 按 EraseByStroke 处理，提交时又被当成幽灵笔迹删除。
    /// 工具切换是用户明确的操作边界，此时收尾不会打断正常书写。
    /// </summary>
    private void ClearStaleEraserGestureState()
    {
        if (SelectedTool == EditorToolKind.Eraser || IsTemporaryEraserActive)
        {
            return;
        }

        if (!_isMouseEraserGesture && !_isStylusEraserGesture &&
            !_isExternalStylusEraserGesture && !_isErasingStrokeBatch)
        {
            return;
        }

        DebugLog.Write(
            $"[InputState] stale eraser gesture cleared on tool change: tool={SelectedTool}, " +
            $"mouse={_isMouseEraserGesture}, stylus={_isStylusEraserGesture}, " +
            $"external={_isExternalStylusEraserGesture}, batch={_isErasingStrokeBatch}");

        EndTipErase("切换工具");
        _isMouseEraserGesture = false;
        _isStylusEraserGesture = false;
        _stylusEraserDevice = null;
        _isExternalStylusEraserGesture = false;
        _externalStylusEraserHitDiameter = null;
        _tipHighlightMouseEraserSuppressed = false;
        EndEraserBatchIfNeeded();
    }

    private double GetEraserHitDiameter()
    {
        return double.IsFinite(EraserHitDiameter) && EraserHitDiameter > 0
            ? EraserHitDiameter
            : 0.5;
    }

    private void DetachHistoryTracking(StrokeCollection strokes)
    {
        if (_strokeHistory.TryGetValue(strokes, out var state) && state.IsHooked)
        {
            ((INotifyCollectionChanged)strokes).CollectionChanged -= Strokes_CollectionChanged;
            state.IsHooked = false;
        }
    }

    private void AttachHistoryTracking(StrokeCollection strokes)
    {
        var state = GetOrCreateHistoryState(strokes);

        if (!state.IsHooked)
        {
            ((INotifyCollectionChanged)strokes).CollectionChanged += Strokes_CollectionChanged;
            state.IsHooked = true;
        }

        state.LastSnapshot ??= InkHistorySnapshot.Capture(strokes);
    }

    private void Strokes_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isRestoringHistory || sender is not StrokeCollection strokes)
        {
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is { } newItems)
        {
            foreach (var stroke in newItems.OfType<Stroke>())
            {
                if (TryGetStrokeAuthoredColor(stroke, out _))
                {
                    continue;
                }

                // 原生书写的新笔迹：显示色＝DefaultDrawingAttributes 的映射色
                // 作者色＝当前工具色（CurrentDrawingAttributes DP 存作者色）
                // 粘贴的笔迹带来源登记；缺登记时以自身颜色为作者色（浅色语义）
                var displayColor = stroke.DrawingAttributes.Color;
                var authored = displayColor == InkSurface.DefaultDrawingAttributes.Color
                    ? CurrentDrawingAttributes?.Color ?? displayColor
                    : displayColor;
                SetStrokeAuthoredColor(stroke, authored);
            }
        }

        // 会话认为在“书写”、集合却在删笔——说明原生橡皮（笔尾橡皮?驱动级橡皮）
        // 正在工作，这一笔其实是擦除。立即丢弃会话，绝不把擦除轨迹写成一笔
        // 这是不依?StylusDevice.Inverted 的兜底信号，兼容不上报倒置状态的驱动
        if (e.Action == NotifyCollectionChangedAction.Remove && HasActiveHoldToShapeSession)
        {
            FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true, discardInFlightInk: true);
            SuppressNativeStrokeCommit();
        }

        if (HandwritingStrokeHistorySuppression.IsSuppressed(strokes))
        {
            return;
        }

        // 同一 StrokeCollection 可能同时绑在可见与折叠的工作区书写层
        // （如白板文档时折叠的 PDF 单页层）。不可见层不做历史快照，
        // 否则同一笔会被深度克隆两次
        if (!IsVisible)
        {
            return;
        }

        var state = GetOrCreateHistoryState(strokes);
        if (state.DeferredChangeDepth > 0)
        {
            state.HasDeferredChanges = true;
            return;
        }

        if (state.LastSnapshot is not null && !state.SnapshotPending)
        {
            // 同一轮连续变化只入栈一次（撤销粒度按停顿分批），避免逐笔克隆
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        bool commandStateChanged = !state.SnapshotPending || state.RedoSnapshots.Count > 0 ||
                                   e.Action != NotifyCollectionChangedAction.Add;
        state.RedoSnapshots.Clear();
        ScheduleHistorySnapshot(state, strokes);
        LastInkChangeBounds = InkChanged is not null && e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null
            ? GetStrokesBounds(e.NewItems)
            : null;
        try
        {
            InkChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            LastInkChangeBounds = null;
        }
        if (commandStateChanged) RequestCommandRequery();
    }

    private static Rect? GetStrokesBounds(System.Collections.IList items)
    {
        Rect? bounds = null;
        foreach (var stroke in items.OfType<Stroke>())
        {
            var strokeBounds = stroke.GetBounds();
            if (strokeBounds.IsEmpty)
            {
                continue;
            }

            bounds = bounds is null ? strokeBounds : Rect.Union(bounds.Value, strokeBounds);
        }

        return bounds;
    }

    /// <summary>
    /// 历史快照合并调度：连续书写期间只保留最后一个待拍快照，并在停笔
    /// <see cref="HistorySnapshotDelayMilliseconds"/>ms 后才真正落盘编码；
    /// 避免每一笔的笔画间隙都做一次全量 ISF 保存。
    /// </summary>
    private void ScheduleHistorySnapshot(StrokeHistoryState state, StrokeCollection strokes)
    {
        if (_pendingHistorySnapshotState is not null &&
            !ReferenceEquals(_pendingHistorySnapshotState, state))
        {
            FlushPendingHistorySnapshotCore();
        }

        state.SnapshotPending = true;
        _pendingHistorySnapshotState = state;
        _pendingHistorySnapshotStrokes = strokes;

        if (_historySnapshotTimer is null)
        {
            _historySnapshotTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(HistorySnapshotDelayMilliseconds),
            };
            _historySnapshotTimer.Tick += (_, _) =>
            {
                // Never encode the previous page of strokes midway through the next line.
                if (!IsInkGestureActive || (!InkSurface.IsStylusCaptured && !InkSurface.IsMouseCaptured))
                {
                    FlushPendingHistorySnapshotCore();
                }
            };
        }

        _historySnapshotTimer.Stop();
        _historySnapshotTimer.Start();
    }

    private void FlushPendingHistorySnapshotCore()
    {
        _historySnapshotTimer?.Stop();
        var state = _pendingHistorySnapshotState;
        var strokes = _pendingHistorySnapshotStrokes;
        _pendingHistorySnapshotState = null;
        _pendingHistorySnapshotStrokes = null;
        if (state is null || strokes is null || !state.SnapshotPending)
        {
            return;
        }

        state.SnapshotPending = false;
        var started = Stopwatch.GetTimestamp();
        state.LastSnapshot = InkHistorySnapshot.Capture(strokes, state.LastSnapshot);
        PenSessionTrace.Current?.Snapshot(started);
        RequestCommandRequery();
    }

    /// <summary>撤销/重做等需要“当前完整快照”的操作前，先把合并中的快照同步拍完。</summary>
    private void FlushPendingHistorySnapshot(StrokeHistoryState state)
    {
        if (!state.SnapshotPending || InkSurface.Strokes is null)
        {
            return;
        }

        if (ReferenceEquals(_pendingHistorySnapshotState, state))
        {
            FlushPendingHistorySnapshotCore();
            return;
        }

        state.SnapshotPending = false;
        state.LastSnapshot = InkHistorySnapshot.Capture(InkSurface.Strokes, state.LastSnapshot);
    }

    private bool TryGetCurrentHistoryState(out StrokeHistoryState state)
    {
        state = default!;
        var strokes = InkSurface.Strokes;
        if (strokes is null)
        {
            return false;
        }

        if (_strokeHistory.TryGetValue(strokes, out var historyState))
        {
            state = historyState;
            return true;
        }

        return false;
    }

    private StrokeHistoryState GetOrCreateHistoryState(StrokeCollection strokes)
    {
        if (_strokeHistory.TryGetValue(strokes, out var state))
        {
            return state;
        }

        state = new StrokeHistoryState
        {
            LastSnapshot = InkHistorySnapshot.Capture(strokes),
        };
        _strokeHistory.Add(strokes, state);
        return state;
    }

    private void BeginHistoryBatch()
    {
        if (!TryGetCurrentHistoryState(out var state))
        {
            return;
        }

        FlushPendingHistorySnapshot(state);
        state.DeferredChangeDepth++;
        if (state.DeferredChangeDepth == 1)
        {
            state.HasDeferredChanges = false;
            // 快照内容在创建后不再被修改（恢复时以克隆入列），可直接引用，
            // 不必再拷贝一份
            state.DeferredSnapshotBeforeChange = state.LastSnapshot;
        }
    }

    private void EndHistoryBatch(bool commitIfChanged)
    {
        if (!TryGetCurrentHistoryState(out var state) || state.DeferredChangeDepth == 0)
        {
            return;
        }

        // 批处理开始前 LastSnapshot 必须是最新状态，否则批次会引用到旧快照
        FlushPendingHistorySnapshot(state);
        state.DeferredChangeDepth--;
        if (state.DeferredChangeDepth > 0)
        {
            return;
        }

        if (state.HasDeferredChanges || state.DeferredSnapshotBeforeChange is null ||
            !StrokesContentEqual(state.DeferredSnapshotBeforeChange, InkSurface.Strokes!))
        {
            if (commitIfChanged && state.DeferredSnapshotBeforeChange is not null)
            {
                state.UndoSnapshots.Push(state.DeferredSnapshotBeforeChange);
            }

            state.RedoSnapshots.Clear();
            state.LastSnapshot = InkHistorySnapshot.Capture(InkSurface.Strokes!, state.LastSnapshot);
        }

        state.HasDeferredChanges = false;
        state.DeferredSnapshotBeforeChange = null;
        RequestCommandRequery();
    }

    private void ExecuteHistoryBatch(Action action)
    {
        BeginHistoryBatch();
        try
        {
            action();
        }
        finally
        {
            EndHistoryBatch(commitIfChanged: true);
        }
    }

    private void RequestCommandRequery()
    {
        if (_commandRequeryPending)
        {
            return;
        }

        _commandRequeryPending = true;
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                _commandRequeryPending = false;
                CommandManager.InvalidateRequerySuggested();
            }));
    }

    /// <summary>跨文档复制粘贴用?ISF 字节快照（唯一保留编码的路径）?/summary>
    private static byte[] EncodeStrokesSnapshot(StrokeCollection strokes)
    {
        if (strokes.Count == 0)
        {
            return Array.Empty<byte>();
        }

        using var stream = new MemoryStream();
        strokes.Save(stream, compress: false);
        return stream.ToArray();
    }

    /// <summary>
    /// 批量历史的“有没有变化”判定：解码快照后直接比较点与绘制属性。
    /// 只在移动/缩放/改色等批处理收尾时调用，不在逐笔输入路径上。
    /// </summary>
    private static bool StrokesContentEqual(InkHistorySnapshot? snapshot, StrokeCollection? current)
    {
        if (snapshot is null || current is null)
        {
            return false;
        }

        try
        {
            return snapshot.Matches(current) || StrokesContentEqual(snapshot.Decode(), current);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// 批量历史的“有没有变化”判定：直接比较克隆内容（点与绘制属性）
    /// 替代以前?ISF 字节比较——不再为一次比较做全量编码
    /// </summary>
    private static bool StrokesContentEqual(StrokeCollection? a, StrokeCollection? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null || a.Count != b.Count)
        {
            return false;
        }

        for (var index = 0; index < a.Count; index++)
        {
            var left = a[index];
            var right = b[index];
            if (left.StylusPoints.Count != right.StylusPoints.Count ||
                !DrawingAttributesEqual(left.DrawingAttributes, right.DrawingAttributes))
            {
                return false;
            }

            for (var pointIndex = 0; pointIndex < left.StylusPoints.Count; pointIndex++)
            {
                var leftPoint = left.StylusPoints[pointIndex];
                var rightPoint = right.StylusPoints[pointIndex];
                if (leftPoint.X != rightPoint.X ||
                    leftPoint.Y != rightPoint.Y ||
                    leftPoint.PressureFactor != rightPoint.PressureFactor)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool DrawingAttributesEqual(DrawingAttributes a, DrawingAttributes b)
        => a.Color == b.Color &&
           a.Width == b.Width &&
           a.Height == b.Height &&
           a.FitToCurve == b.FitToCurve &&
           a.IsHighlighter == b.IsHighlighter &&
           a.IgnorePressure == b.IgnorePressure &&
           a.StylusTip == b.StylusTip;

    private void RestoreStrokeCollection(StrokeCollection target, InkHistorySnapshot snapshot)
    {
        var restored = snapshot.Decode();
        // A snapshot may come from a different theme or page background.
        MapStrokeColors(restored);
        _isRestoringHistory = true;
        try
        {
            target.Clear();
            if (restored.Count > 0) target.Add(restored);
        }
        finally
        {
            _isRestoringHistory = false;
        }
    }

    private void InkSurface_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.StylusDevice is null) InkSurface.BeginMouseInput();
        var stylusGraceTicks = Stopwatch.Frequency / 2;
        var hasRecentStylusInput = Stopwatch.GetTimestamp() - _lastStylusDiagnosticTick <= stylusGraceTicks;
        if (e.StylusDevice is null && !hasRecentStylusInput && Stylus.CurrentStylusDevice is not { InRange: true })
        {
            PenSessionTrace.Current?.MouseDown();
            PenInputDiagnostics.Shared.RecordPointer("Mouse", "鼠标指针");
        }

        RecordMouseTipInput(e);

        // 数位笔会提升为鼠标事件。这里只跳过本控件的处理，绝不能?e.Handled
        // 一?Stylus 路由事件被标 Handled，WPF 就不再提升成 Mouse
        // EditorLayout 的笔快捷键通道（提升右?中键）会一并失效
        // 原生落笔已由会话?EditingMode=None 关闭，不会多出一条鼠标笔迹
        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        if (IsAnyEraserGestureActive)
        {
            // E/侧键/右键都可能在原生笔迹跟踪内启动；这个 Down 只属于擦除，
            // 不能重新打开 _isNativeStrokeActive ?InkCanvas 再收集一笔
            _isNativeStrokeActive = false;
            _pendingInputStateApply = false;
            SuppressNativeStrokeCommit();
            ApplyInputState();
            return;
        }

        if (ResolveInputTool() == EditorToolKind.Eraser)
        {
            // The page and ink surface both see a promoted mouse down. It has
            // no independent lifetime and its mouse up is not guaranteed.
            if (e.StylusDevice is not null) return;
            SuppressNativeStrokeCommit();
            _tipHighlightMouseEraserSuppressed = true;
            HideTipHighlight();
            _isMouseEraserGesture = true;
            BeginEraserBatchIfNeeded();
            EraseInkAt(e.GetPosition(InkSurface));
            InkSurface.CaptureMouse();
            e.Handled = true;
            return;
        }

        // 正常落笔：先解除上一手势的原生抑制并恢复模式，再标记原生跟踪
        // 不先恢复模式的话，上一手势残留?None 会让这一笔写不出来
        _nativeStrokeSuppressionReleaseOperation?.Abort();
        _nativeStrokeSuppressionReleaseOperation = null;
        _suppressNativeStrokeCommit = false;
        ApplyInputState();
        LogPenDownAnomalyIfAny(ResolveInputTool());
        _isNativeStrokeActive = true;

        if (!ShouldAllowInkSelection(ResolveInputTool(), IsRecognitionModeEnabled) || InkSurface.Strokes is null)
        {
            return;
        }

        _isSelectingInk = true;
        _lassoPoints.Clear();
        _lassoPoints.Add(ClampPoint(e.GetPosition(InkSurface)));
        UpdateLassoDraftVisual();
        InkSurface.CaptureMouse();
        e.Handled = true;
    }

    private void InkSurface_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        RecordMouseTipInput(e);

        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        if (_isMouseEraserGesture && InkSurface.IsMouseCaptured)
        {
            EraseInkAt(e.GetPosition(InkSurface));
            e.Handled = true;
            return;
        }

        // 环的位置在事件里只“喂点”、渲染由每帧同步器统一驱动
        // （消除事件路径与渲染路径的双写竞争和一帧延迟）?
        if (!_isSelectingInk || !InkSurface.IsMouseCaptured)
        {
            return;
        }

        var point = ClampPoint(e.GetPosition(InkSurface));
        if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], point) >= 9)
        {
            _lassoPoints.Add(point);
            UpdateLassoDraftVisual();
        }

        e.Handled = true;
    }

    private void InkSurface_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        ReleaseNativeStrokeSuppression();

        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        EndNativeStrokeTracking();

        if (_isMouseEraserGesture)
        {
            _isMouseEraserGesture = false;
            _tipHighlightMouseEraserSuppressed = false;
            EndEraserBatchIfNeeded();
            InkSurface.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (!_isSelectingInk)
        {
            return;
        }

        _isSelectingInk = false;
        InkSurface.ReleaseMouseCapture();

        var releasePoint = ClampPoint(e.GetPosition(InkSurface));
        if (_lassoPoints.Count == 0 || DistanceSquared(_lassoPoints[^1], releasePoint) >= 4)
        {
            _lassoPoints.Add(releasePoint);
        }

        if (_lassoPoints.Count >= 3 && DistanceSquared(_lassoPoints[0], _lassoPoints[^1]) > 4)
        {
            _lassoPoints.Add(_lassoPoints[0]);
        }

        ApplyInkLassoSelection();
        ClearLassoDraft();
        e.Handled = true;
    }

    private void ApplyInkLassoSelection()
    {
        if (InkSurface.Strokes is null)
        {
            return;
        }

        var selectedStrokes = InkLassoSelection.SelectStrokes(InkSurface.Strokes, _lassoPoints, 80);
        SetInkSelection(selectedStrokes);
    }

    // The selected eraser stays active across contacts. Each contact owns
    // exactly one path and undo batch. An interrupted contact cannot lock out
    // the next one or connect two separate sweeps with an invisible segment.
    internal bool BeginTipErase(Point pagePoint, StylusDevice? device)
    {
        if (SelectedTool != EditorToolKind.Eraser || ResolveInputTool() != EditorToolKind.Eraser ||
            IsTemporaryEraserActive || _isExternalStylusEraserGesture ||
            device?.TabletDevice?.Type == TabletDeviceType.Touch) return false;
        if (_isStylusEraserGesture) EndTipErase("新落笔");
        if (IsAnyEraserGestureActive) return false;

        _isNativeStrokeActive = false;
        _pendingInputStateApply = false;
        SuppressNativeStrokeCommit();
        _isStylusEraserGesture = true;
        _stylusEraserDevice = device;
        _lastStylusErasePoint = pagePoint;
        _removedByStylus = 0;
        BeginEraserBatchIfNeeded();
        PenSessionTrace.Current?.EraserContact();
        EraseInkAt(pagePoint);
        return true;
    }

    private bool OwnsTipErase(StylusDevice? device)
        => _isStylusEraserGesture && (_stylusEraserDevice is null ||
            ReferenceEquals(_stylusEraserDevice, device) || _stylusEraserDevice.Id == device?.Id);

    internal void ContinueTipErase(StylusPointCollection points)
    {
        if (!_isStylusEraserGesture || points.Count == 0) return;
        // Sweep the whole packet, including a line between the last sample of
        // the previous packet and the first of this one. Fast moves can otherwise
        // jump over a fine line without any individual sample touching it.
        var path = new Point[points.Count + 1];
        path[0] = _lastStylusErasePoint;
        for (var i = 0; i < points.Count; i++)
            path[i + 1] = new Point(points[i].X, points[i].Y);
        if (path.Length == 2 && path[0] == path[1]) return;
        _lastStylusErasePoint = path[^1];
        EraseInkAt(_lastStylusErasePoint, path);
    }

    internal void EndTipErase(string? interruption = null)
    {
        if (!_isStylusEraserGesture) return;
        // Clear the owner before releasing capture, which raises a nested lost event.
        _isStylusEraserGesture = false;
        _stylusEraserDevice = null;
        EndEraserBatchIfNeeded();
        if (InkSurface.IsStylusCaptured) InkSurface.ReleaseStylusCapture();
        if (interruption is null || Stylus.CurrentStylusDevice is not { InAir: false })
            ReleaseNativeStrokeSuppression();
        PenSessionTrace.Current?.EraserEnd(_removedByStylus, interruption);
    }

    private void InkSurface_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        if (SelectedTool == EditorToolKind.Eraser &&
            BeginTipErase(e.GetPosition(InkSurface), e.StylusDevice))
        {
            InkSurface.CaptureStylus();
            e.Handled = true;
            return;
        }

        if (IsAnyEraserGestureActive)
        {
            // 与鼠标入口同一仲裁：聚合擦除状态下不启动原生跟踪，
            // 否则同一笔尖数据会同时被显式擦除?InkCanvas ?Ink 模式处理
            _isNativeStrokeActive = false;
            _pendingInputStateApply = false;
            SuppressNativeStrokeCommit();
            ApplyInputState();
            return;
        }

        if (ResolveInputTool() == EditorToolKind.Eraser) return;

        // 正常落笔：解除上一手势的原生抑制并恢复模式后再开原生跟踪
        _nativeStrokeSuppressionReleaseOperation?.Abort();
        _nativeStrokeSuppressionReleaseOperation = null;
        _suppressNativeStrokeCommit = false;
        ApplyInputState();
        LogPenDownAnomalyIfAny(ResolveInputTool());
        _isNativeStrokeActive = true;
    }

    /// <summary>
    /// ?荧光笔落笔时画布必须处于 Ink 模式，否则这一笔写不出来或被其它手势接管
    /// 正常路径永不记录；一旦出现即把当时的完整输入态落盘，便于定位
    /// “显示笔、实际套?不落笔”的真实触发条件
    /// </summary>
    private void LogPenDownAnomalyIfAny(EditorToolKind inputTool)
    {
        if (inputTool is not (EditorToolKind.Pen or EditorToolKind.Highlighter) ||
            InkSurface.EditingMode == InkCanvasEditingMode.Ink)
        {
            return;
        }

        DebugLog.Write(
            $"[InputState] pen-down anomaly: tool={inputTool}, mode={InkSurface.EditingMode}, " +
            $"inkHitTest={InkSurface.IsHitTestVisible}, suppress={_suppressNativeStrokeCommit}, " +
            $"nativeActive={_isNativeStrokeActive}, tempEraser={IsTemporaryEraserActive}, " +
            $"tempSelect={IsTemporarySelectionActive}, tempLasso={IsTemporaryLassoActive}");
    }

    private void InkSurface_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        if (_isExternalStylusEraserGesture)
        {
            return;
        }

        if (e.StylusDevice is not { } device)
        {
            return;
        }

        // 环由每帧同步器按“事件喂入的最新点”追踪，不在移动事件里渲染?
        if (OwnsTipErase(device))
        {
            ContinueTipErase(e.GetStylusPoints(InkSurface));
            e.Handled = true;
        }
    }

    private void InkSurface_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        ReleaseNativeStrokeSuppression();

        if (HasActiveHoldToShapeSession)
        {
            return;
        }

        EndNativeStrokeTracking();

        if (_isExternalStylusEraserGesture)
        {
            e.Handled = true;
        }
    }

    private void HandwritingLayer_StylusOutOfRange(object sender, StylusEventArgs e)
    {
        if (OwnsTipErase(e.StylusDevice)) EndTipErase("离开感应范围");
        if (e.StylusDevice is { } device && device.TabletDevice?.Type != TabletDeviceType.Touch)
        {
            _tipTracker.Leave(device.Id);
        }
    }

    private void HandwritingLayer_PreviewStylusInAirMove(object sender, StylusEventArgs e)
    {
        var trace = PenSessionTrace.Current;
        var contact = e.RoutedEvent == Stylus.PreviewStylusMoveEvent;
        var started = trace is null ? 0 : Stopwatch.GetTimestamp();
        if (trace is not null && e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Stylus)
        {
            trace.Tool(e.StylusDevice.Inverted);
            if (contact) trace.Wpf(started, e.Timestamp, e.GetStylusPoints(InkSurface), false, false);
        }
        RecordPenTipInput(e, contact);

        if (HasActiveHoldToShapeSession && ReferenceEquals(_holdToShapeDevice, e.StylusDevice) && e.StylusDevice?.InAir == false)
        {
            ProcessHoldToShapePacket(e);
            // 同样不标 Handled：EditorLayout ?WorkspaceHost 监听挂在祖先上，
            // ?Stylus→Mouse 提升?StylusButton 派发都会?Handled 掐断
        }
        if (contact) trace?.Handler(started);
    }

    private void HandwritingLayer_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        var started = Stopwatch.GetTimestamp();
        InkSurface.TakePenContact();
        RecordPenTipInput(e, contact: true);
        if (e.StylusDevice?.TabletDevice?.Type != TabletDeviceType.Touch)
        {
            RecordStylusDiagnostic(e, started);
        }

        if (TryBeginHoldToShapeSession(e))
        {
            // 不标 Handled：原生收集已?EditingMode=None 关闭
            // 而标 Handled 会让 InkCanvas 之后?StylusButton/提升鼠标通道全部收不到事件
            return;
        }

        // 其余情况（含擦除）都由每帧同步器维持环的追踪，这里不显隐
    }

    private void HandwritingLayer_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        InkSurface.EndPen();
        if (PenSessionTrace.Current is { } trace && e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Stylus)
            trace.Wpf(Stopwatch.GetTimestamp(), e.Timestamp, null, false, true);
        RestoreTipHighlightAfterStylusUp(e);
        // This ancestor listens with handledEventsToo. A consumed or promoted
        // up can never leave the selected tool stuck in the previous contact.
        if (OwnsTipErase(e.StylusDevice))
        {
            EndTipErase();
            return;
        }
        // 本手势收尾开始：解锁推迟到下一个调度帧，确?InkCanvas 在本?Up
        // 派发内提交的任何原生笔迹仍会被防火墙拦下
        ReleaseNativeStrokeSuppression();

        if (HasActiveHoldToShapeSession && ReferenceEquals(_holdToShapeDevice, e.StylusDevice))
        {
            AddHoldToShapeSamples(e);
            // 笔尾橡皮擦收尾：这一笔是擦除，丢弃会话，绝不写成笔迹
            FinalizeActiveHoldToShapeSession(
                suppressUntilTipUp: false,
                discardInFlightInk: e.StylusDevice?.Inverted == true);
        }
    }

    /// <summary>
    /// 会话期间我们显式 CaptureStylus；窗口失?捕获被夺走时必须安全提交
    /// 否则会留下挂起计时器、预览和 None 编辑模式。只在活动采集态响应，
    /// 避免 Finalize 内部 ReleaseStylusCapture 触发本处理造成重入
    /// </summary>
    private void HandwritingLayer_LostStylusCapture(object sender, StylusEventArgs e)
    {
        InkSurface.EndPen();
        if (OwnsTipErase(e.StylusDevice) && !InkSurface.IsStylusCaptured)
            EndTipErase("失去捕获");
        var state = _holdToShapeController.State;
        var isActiveCapture = state is HoldToShapeGestureState.CapturingRaw
            or HoldToShapeGestureState.Recognizing
            or HoldToShapeGestureState.AdjustingShape;
        if (isActiveCapture && ReferenceEquals(_holdToShapeDevice, e.StylusDevice))
        {
            FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true);
        }
    }

    private bool TryBeginHoldToShapeSession(StylusDownEventArgs e)
    {
        var device = e.StylusDevice;
        if (_holdToShapeController.State != HoldToShapeGestureState.Idle || !HoldToShapeEnabled ||
            SelectedTool != EditorToolKind.Pen || IsTemporaryEraserActive ||
            IsTemporarySelectionActive || IsTemporaryLassoActive ||
            // 橡皮擦入口不止“临时橡皮擦”一条：右键擦除（BeginRightButtonEraser）
            // 工作?BeginMouseEraser / BeginStylusEraserGesture 都只开批次、不?DP
            // 这些状态下若再开会话，会把整条擦除轨迹采样下来，松手当成一笔写进文档—
            // 表现就是“擦除的同时又写了一笔”。只要批次开着就一律拒绝成形
            IsAnyEraserGestureActive ||
            // 笔尾橡皮擦（倒置笔尖）不走任何按?快捷键入口，WPF 
            // InkCanvas.EditingModeInverted 原生擦除；若当成普通落笔开会话
            // 就会一边原生擦除、一边把擦除轨迹采样成一笔——擦除与书写同时激活
            device is null || device.Inverted || device.InAir ||
            device.TabletDevice?.Type != TabletDeviceType.Stylus)
        {
            return false;
        }

        var decision = _holdToShapeController.TipDown();
        if (decision.IsIgnored) return false;
        SuppressNativeStrokeCommit();
        _holdToShapeDevice = device;
        _holdToShapeSamples.Clear();
        _holdToShapeGeometry = null;
        _holdToShapeAdjuster = null;
        _holdToShapeFinalizing = false;
        _holdToShapeBaselineIsCircle = false;
        _holdToShapeLastPoint = e.GetPosition(InkSurface);
        AddHoldToShapeSamples(e);
        InkSurface.CaptureStylus();
        // 事件在隧道路由到 InkCanvas 之前被拦下；这里再显式把原生画布置为 None
        // 保证原生笔迹收集绝不会与会话预览叠加（这是在 InkCanvas 开始收集之前设置，
        // 不属于“书写中途切?EditingMode”那一类会丢笔的危险改动）
        ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);
        StartHoldToShapeTimer(decision.Token);
        ShowHoldToShapePreview();
        return true;
    }

    private void StartHoldToShapeTimer(HoldToShapeGestureToken token)
    {
        // 复用同一个计时器：每?每次移动?new DispatcherTimer 会在落笔
        // 瞬间产生可感知的分配与调度抖动
        if (_holdToShapeDwellTimer is null)
        {
            _holdToShapeDwellTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
            _holdToShapeDwellTimer.Tick += OnHoldToShapeDwellTimerTick;
        }

        _holdToShapeDwellTimer.Stop();
        _holdToShapeDwellTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(HoldToShapeDwellMilliseconds, 250, 900));
        _holdToShapeDwellToken = token;
        _holdToShapeDwellTimer.Start();
    }

    private void OnHoldToShapeDwellTimerTick(object? sender, EventArgs e)
    {
        _holdToShapeDwellTimer?.Stop();
        var decision = _holdToShapeController.DwellElapsed(_holdToShapeDwellToken);
        if (!decision.HasCommand(HoldToShapeGestureCommand.RequestRecognition)) return;
        _ = RecognizeHoldToShapeAsync(decision.Token, _holdToShapeSamples.ToArray());
    }

    private async Task RecognizeHoldToShapeAsync(HoldToShapeGestureToken token, IReadOnlyList<HoldToShapeSample> samples)
    {
        HoldToShapeRecognitionResult result;
        try
        {
            result = await Task.Run(() => new HoldToShapeRecognizer().Recognize(samples));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Hold-to-shape recognition failed", exception);
            _ = Dispatcher.BeginInvoke(new Action(() => _holdToShapeController.RecognitionRejected(token)));
            return;
        }

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!HasActiveHoldToShapeSession || _holdToShapeController.CurrentToken.GestureId != token.GestureId) return;
            if (!result.IsRecognized || result.Geometry is null)
            {
                _holdToShapeController.RecognitionRejected(token);
                return;
            }
            var decision = _holdToShapeController.RecognitionAccepted(token);
            if (decision.IsIgnored) return;
            _holdToShapeGeometry = result.Geometry;
            _holdToShapeAdjuster = new HoldToShapeAdjuster(result.Geometry);
            _holdToShapeBaselineIsCircle = IsNearCircle(result.Geometry);
            _holdToShapeAnchor = FindNearestAnchor(result.Geometry, _holdToShapeSamples[^1].Position);
            ShowHoldToShapePreview(RenderHoldGeometry(result.Geometry));
        }));
    }

    /// <summary>
    /// 识别器只?Ellipse 一种闭合曲线类型，但产品契约要求“圆保持正圆、椭圆可自由宽高”
    /// 这里用相对轴比判定识别结果是否本就是圆；一旦判定，后续调整会锁回等轴
    /// </summary>
    private static bool IsNearCircle(HoldToShapeGeometry geometry)
    {
        if (geometry is not HoldToShapeEllipseGeometry ellipse)
        {
            return false;
        }

        var maximumRadius = Math.Max(ellipse.RadiusX, ellipse.RadiusY);
        if (maximumRadius <= 0)
        {
            return false;
        }

        return Math.Abs(ellipse.RadiusX - ellipse.RadiusY) / maximumRadius <= 0.12;
    }

    private HoldToShapeGeometry PreserveCircleIfRequired(HoldToShapeGeometry geometry)
    {
        if (!_holdToShapeBaselineIsCircle || geometry is not HoldToShapeEllipseGeometry ellipse)
        {
            return geometry;
        }

        // 以被拖动的那个轴为准，把另一轴锁到同一半径，保持正圆不被拉成椭圆
        var radius = _holdToShapeAnchor == HoldToShapeAnchorKind.EllipseRadiusY
            ? ellipse.RadiusY
            : ellipse.RadiusX;
        return ellipse with { RadiusX = radius, RadiusY = radius };
    }

    private void ProcessHoldToShapePacket(StylusEventArgs e)
    {
        // 书写中途把笔倒过来用笔尾橡皮擦：这一笔从此就是擦除，
        // 立刻丢弃会话（不留半截笔迹），原?EditingModeInverted 擦除继续工作
        if (e.StylusDevice is { Inverted: true })
        {
            FinalizeActiveHoldToShapeSession(suppressUntilTipUp: true, discardInFlightInk: true);
            SuppressNativeStrokeCommit();
            return;
        }

        // 抑制/擦除窗口内不采样、不重画预览：否则预览折线会跟着擦除路径生长
        // 松手前看起来就像“边擦边写”。状态机层面 MeaningfulMovement 本就忽略
        // 这里从源头掐断数据与视觉两条通道
        if (!CanContinueHoldToShapeSampling())
        {
            return;
        }

        AddHoldToShapeSamples(e);
        var point = _holdToShapeSamples.Count > 0 ? _holdToShapeSamples[^1].Position : e.GetPosition(InkSurface);
        if (DistanceSquared(point, _holdToShapeLastPoint) >= 4)
        {
            _holdToShapeLastPoint = point;
            var decision = _holdToShapeController.MeaningfulMovement(_holdToShapeController.CurrentToken.GestureId);
            if (decision.HasCommand(HoldToShapeGestureCommand.ScheduleDwell)) StartHoldToShapeTimer(decision.Token);
        }
        if (_holdToShapeController.State == HoldToShapeGestureState.AdjustingShape && _holdToShapeAdjuster is not null)
        {
            _holdToShapeController.Packet(_holdToShapeController.CurrentToken.GestureId);
            _holdToShapeGeometry = PreserveCircleIfRequired(_holdToShapeAdjuster.Adjust(_holdToShapeAnchor, point));
            ShowHoldToShapePreview(RenderHoldGeometry(_holdToShapeGeometry));
        }
        else
        {
            ShowHoldToShapePreview();
        }
    }

    private void AddHoldToShapeSamples(StylusEventArgs e)
    {
        if (e.StylusDevice is { Inverted: true } || !CanContinueHoldToShapeSampling())
        {
            return;
        }

        var timestamp = TimeSpan.FromSeconds((double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
        foreach (var point in e.GetStylusPoints(InkSurface))
        {
            var position = new Point(point.X, point.Y);
            if (_holdToShapeSamples.Count > 0 && DistanceSquared(position, _holdToShapeSamples[^1].Position) < 0.0625 &&
                (!RemotePenMode.Enabled || e.RoutedEvent == Stylus.PreviewStylusUpEvent ||
                 Math.Abs(point.PressureFactor - _holdToShapeSamples[^1].Pressure) < 1d/1024)) continue;
            _holdToShapeSamples.Add(new HoldToShapeSample(position, Math.Clamp(point.PressureFactor, 0, 1), timestamp));
        }

        if (_holdToShapeSamples.Count > HoldToShapeSampleSoftLimit)
        {
            CompactHoldToShapeSamples();
        }
    }

    /// <summary>
    /// 只有“活动采集态且当前没有任何擦除手势”才允许继续采样
    /// SuppressedUntilTipUp / Committing / Idle 一律拒绝：被打断的会话若继
    /// 收集擦除拖动，松手时就会把整条擦除轨迹写进文档
    /// </summary>
    private bool CanContinueHoldToShapeSampling()
    {
        if (IsAnyEraserGestureActive)
        {
            return false;
        }

        return _holdToShapeController.State is HoldToShapeGestureState.CapturingRaw
            or HoldToShapeGestureState.Recognizing
            or HoldToShapeGestureState.AdjustingShape;
    }

    private void CompactHoldToShapeSamples()
    {
        var count = _holdToShapeSamples.Count;
        if (count <= HoldToShapeSampleSoftLimit)
        {
            return;
        }

        var compacted = new List<HoldToShapeSample>((count / 2) + 2) { _holdToShapeSamples[0] };
        for (var index = 1; index < count - 1; index += 2)
        {
            compacted.Add(_holdToShapeSamples[index]);
        }

        compacted.Add(_holdToShapeSamples[count - 1]);
        _holdToShapeSamples.Clear();
        _holdToShapeSamples.AddRange(compacted);
        _holdToShapePreviewPoints.Clear();
    }

    public bool FinalizeActiveHoldToShapeSession(bool suppressUntilTipUp = true, bool discardInFlightInk = false)
    {
        if (_holdToShapeController.State == HoldToShapeGestureState.SuppressedUntilTipUp)
        {
            _holdToShapeController.TipUp(_holdToShapeController.CurrentToken.GestureId);
            _holdToShapeDevice = null;
            _holdToShapeSamples.Clear();
            _holdToShapeGeometry = null;
            _holdToShapeAdjuster = null;
            _holdToShapeBaselineIsCircle = false;
            ClearHoldToShapePreview();
            InkSurface.ReleaseStylusCapture();
            ApplyInputState();
            return true;
        }

        if (_holdToShapeFinalizing || _holdToShapeController.State == HoldToShapeGestureState.Idle) return false;
        _holdToShapeFinalizing = true;
        var decision = suppressUntilTipUp
            ? _holdToShapeController.Interrupt(_holdToShapeController.CurrentToken.GestureId)
            : _holdToShapeController.TipUp(_holdToShapeController.CurrentToken.GestureId);
        _holdToShapeDwellTimer?.Stop();
        var geometry = _holdToShapeGeometry;
        var commitShape = decision.HasCommand(HoldToShapeGestureCommand.CommitShape) && geometry is not null;
        var shapePoints = commitShape ? RenderHoldGeometry(geometry!) : null;
        // 擦除意图（discardInFlightInk）下本次笔迹整体丢弃：用户正在擦除，
        // 任何“安全提交”都会表现为擦除的同时又冒出一笔
        var canCommit = !discardInFlightInk && (commitShape
            ? shapePoints is { Count: >= 2 }
            // 原始轨迹连“点一下”也要提交，否则开着功能时轻点会比原?InkCanvas 少一笔
            : _holdToShapeSamples.Count >= 1);
        if (canCommit && InkSurface.Strokes is { } strokes)
        {
            var started = Stopwatch.GetTimestamp();
            var attributes = InkSurface.DefaultDrawingAttributes.Clone();
            StylusPointCollection stylusPoints;
            if (commitShape)
            {
                // 成形结果用均匀线宽（固定压感），角形关闭曲线拟合以免圆?过冲
                attributes.FitToCurve = geometry!.Kind is HoldToShapeKind.Ellipse or HoldToShapeKind.Arc;
                stylusPoints = new StylusPointCollection(shapePoints!.Count);
                foreach (var point in shapePoints)
                {
                    stylusPoints.Add(new StylusPoint(point.X, point.Y, 0.5f));
                }
            }
            else
            {
                // 原始轨迹按顺序复用自身压感，避免逐点最近邻查找（那会是 O(n²)）
                stylusPoints = new StylusPointCollection(_holdToShapeSamples.Count);
                foreach (var sample in _holdToShapeSamples)
                {
                    stylusPoints.Add(new StylusPoint(
                        sample.Position.X,
                        sample.Position.Y,
                        (float)Math.Clamp(sample.Pressure, 0, 1)));
                }
            }

            // A single add uses the same deferred history and bounds notification
            // as native ink. A full history batch would encode the whole page on pen-up.
            var stroke = new Stroke(stylusPoints, attributes);
            if (!commitShape)
            {
                ApplyPenResponse(stroke,RemotePenMode.Enabled);
            }

            strokes.Add(stroke);
            PenSessionTrace.Current?.Collected(started, stroke.StylusPoints);
        }
        _holdToShapeController.CommitCompleted(decision.Token);
        _holdToShapeSamples.Clear();
        _holdToShapeGeometry = null;
        _holdToShapeAdjuster = null;
        _holdToShapeBaselineIsCircle = false;
        if (_holdToShapeController.State == HoldToShapeGestureState.Idle)
        {
            _holdToShapeDevice = null;
        }
        _holdToShapeFinalizing = false;
        ClearHoldToShapePreview();
        InkSurface.ReleaseStylusCapture();
        // 会话期间把原生画布置?None，收尾必须按当前工具恢复，否则笔会“写不出字”
        ApplyInputState();
        return true;
    }

    private HoldToShapeAnchorKind FindNearestAnchor(HoldToShapeGeometry geometry, Point point)
    {
        var anchors = new HoldToShapeAdjuster(geometry).GetAnchors();
        if (_holdToShapeBaselineIsCircle)
        {
            // 正圆只保留两个半径柄，避免继续移动变成“旋转”而看不出尺寸变化
            anchors = anchors
                .Where(anchor => anchor.Kind is HoldToShapeAnchorKind.EllipseRadiusX
                    or HoldToShapeAnchorKind.EllipseRadiusY)
                .ToArray();
        }

        return anchors.OrderBy(anchor => DistanceSquared(anchor.Position, point)).First().Kind;
    }

    private IReadOnlyList<Point> RenderHoldGeometry(HoldToShapeGeometry geometry)
        => geometry switch
        {
            HoldToShapeLineGeometry line => [line.Start, line.End],
            HoldToShapeArrowGeometry arrow => [arrow.Tail, arrow.Tip, arrow.FirstWing, arrow.Tip, arrow.SecondWing],
            HoldToShapeRotatedRectangleGeometry rectangle => rectangle.Corners.Append(rectangle.Corners[0]).ToArray(),
            HoldToShapeTriangleGeometry triangle => [triangle.First, triangle.Second, triangle.Third, triangle.First],
            HoldToShapeEllipseGeometry ellipse => Enumerable.Range(0, 65).Select(i => EllipsePoint(ellipse, i * Math.PI * 2 / 64)).ToArray(),
            HoldToShapeArcGeometry arc => Enumerable.Range(0, 65).Select(i => arc.PointAt(arc.StartAngleRadians + arc.SweepAngleRadians * i / 64)).ToArray(),
            _ => Array.Empty<Point>(),
        };

    private static Point EllipsePoint(HoldToShapeEllipseGeometry ellipse, double angle)
    {
        var local = new Vector(Math.Cos(angle) * ellipse.RadiusX, Math.Sin(angle) * ellipse.RadiusY);
        var cosine = Math.Cos(ellipse.RotationRadians);
        var sine = Math.Sin(ellipse.RotationRadians);
        return new Point(ellipse.Center.X + local.X * cosine - local.Y * sine, ellipse.Center.Y + local.X * sine + local.Y * cosine);
    }

    private void ShowHoldToShapePreview(IEnumerable<Point>? shape = null)
    {
        // 预览跟随当前 Pen 样式（颜色含透明度、线宽），避免预览与最终提交不一致
        var attributes = InkSurface.DefaultDrawingAttributes;
        if (HoldToShapePreview.Stroke is not SolidColorBrush brush || brush.Color != attributes.Color)
        {
            var frozen = new SolidColorBrush(attributes.Color);
            frozen.Freeze();
            HoldToShapePreview.Stroke = frozen;
        }

        var thickness = Math.Max(attributes.Width, attributes.Height);
        if (Math.Abs(HoldToShapePreview.StrokeThickness - thickness) > 0.01)
        {
            HoldToShapePreview.StrokeThickness = thickness;
        }

        var previewPoints = _holdToShapePreviewPoints;
        if (shape is not null)
        {
            previewPoints.Clear();
            foreach (var point in shape)
            {
                previewPoints.Add(point);
            }
        }
        else
        {
            // Only append new samples. Compaction resets the preview once, not once per packet.
            for (var index = previewPoints.Count; index < _holdToShapeSamples.Count; index++)
            {
                previewPoints.Add(_holdToShapeSamples[index].Position);
            }
        }

        if (!ReferenceEquals(HoldToShapePreview.Points, previewPoints))
        {
            HoldToShapePreview.Points = previewPoints;
        }

        HoldToShapePreview.Visibility = Visibility.Visible;
    }

    private void ClearHoldToShapePreview()
    {
        _holdToShapePreviewPoints.Clear();
        if (!ReferenceEquals(HoldToShapePreview.Points, _holdToShapePreviewPoints))
        {
            HoldToShapePreview.Points = _holdToShapePreviewPoints;
        }

        HoldToShapePreview.Visibility = Visibility.Collapsed;
    }

    private void RestoreTipHighlightAfterStylusUp(StylusEventArgs e)
    {
        if (e.StylusDevice is { InRange: false } device)
        {
            _tipTracker.Leave(device.Id);
            return;
        }
        RecordPenTipInput(e, contact: false);
    }

    private void RecordPenTipInput(StylusEventArgs e, bool contact)
    {
        if (!CanShowTipHighlight() || e.StylusDevice is not { } device ||
            device.TabletDevice?.Type == TabletDeviceType.Touch)
        {
            return;
        }

        // The layer sees the packet even when the native InkCanvas handles it.
        // Sample exactly once, directly in the stationary overlay's coordinate system.
        var relativeTo = (IInputElement?)TipHighlightHost ?? InkSurface;
        _tipTracker.RecordPen(device.Id, e.GetPosition(relativeTo), contact, Environment.TickCount64);
        StartTipHighlightWatchdog();
    }

    private void RecordMouseTipInput(MouseEventArgs e)
    {
        if (!IsPenTipHighlightEnabled)
        {
            return;
        }

        _tipTracker.RecordMouse(e.StylusDevice is not null, Environment.TickCount64);
        if (!_tipHighlightFrameSubscribed && CanShowTipHighlight())
        {
            StartTipHighlightWatchdog();
        }
    }

    private void RefreshTipHighlightTracking()
    {
        if (!CanShowTipHighlight())
        {
            StopTipHighlightWatchdog();
            HideTipHighlight();
        }
        else if (InkSurface.IsMouseOver || InkSurface.IsStylusOver ||
                 (RemotePenMode.Enabled && _tipHighlightShown))
        {
            StartTipHighlightWatchdog();
        }
        // A transient leave during re-layout is resolved on the next frame.
    }

    private void StartTipHighlightWatchdog()
    {
        if (_tipHighlightFrameSubscribed)
        {
            return;
        }

        CompositionTarget.Rendering += TipHighlightFrame_Rendering;
        _tipHighlightFrameSubscribed = true;
    }

    private void StopTipHighlightWatchdog()
    {
        if (!_tipHighlightFrameSubscribed)
        {
            return;
        }

        CompositionTarget.Rendering -= TipHighlightFrame_Rendering;
        _tipHighlightFrameSubscribed = false;
    }

    private void TipHighlightFrame_Rendering(object? sender, EventArgs e)
    {
        // A permanent Rendering subscription can keep WPF's Render priority
        // ahead of Input even when the pen has not moved. In remote mode only
        // render on a packet, a viewport change, a leave or sample expiry.
        var beforeResolve = RemotePenMode.Enabled ? Environment.TickCount64 : 0;
        if (RemotePenMode.Enabled) StopTipHighlightWatchdog();
        if (CanShowTipHighlight() && !_tipHighlightMouseEraserSuppressed &&
            TryGetTipHighlightPoint(out var point, out var contact))
        {
            _isStylusInContact = contact;
            ShowTipHighlight(point);
            if (RemotePenMode.Enabled) ScheduleRemoteTipExpiry(beforeResolve);
            return;
        }

        HideTipHighlight();
        if (_tipTracker.SuppressMouseFallback || !CanShowTipHighlight() || (!InkSurface.IsMouseOver && !InkSurface.IsStylusOver))
        {
            StopTipHighlightWatchdog();
        }
    }

    private void RemoteTipChanged(object? sender, EventArgs e)
    {
        // LayoutUpdated can fire for an unrelated element anywhere on the
        // dispatcher. Do not turn that notification into another render loop.
        if (!_tipHighlightShown || _tipHighlightFrameSubscribed) return;
        if (!CanShowTipHighlight() || !TryGetTipHighlightPoint(out var point, out var contact) ||
            contact != _isStylusInContact || DistanceSquared(point, _tipHighlightPoint) > 0.0001)
            StartTipHighlightWatchdog();
    }

    private void ScheduleRemoteTipExpiry(long now)
    {
        var deadline = _tipTracker.Expiry;
        if (deadline <= now)
        {
            _remoteTipExpiry?.Stop();
            return;
        }
        if (_remoteTipExpiry is null)
        {
            _remoteTipExpiry = new DispatcherTimer(DispatcherPriority.Background);
            _remoteTipExpiry.Tick += (_, _) =>
            {
                _remoteTipExpiry.Stop();
                if (!_tipHighlightShown) return;
                var tick = Environment.TickCount64;
                if (_tipTracker.Expiry > tick) ScheduleRemoteTipExpiry(tick);
                else StartTipHighlightWatchdog();
            };
        }
        // Don't remove/reinsert a timer at packet rate. An earlier wake-up
        // rechecks the latest sample. On pen-up the hover timeout is shorter.
        if (_remoteTipExpiry.IsEnabled && _remoteTipDue <= deadline) return;
        _remoteTipDue = deadline;
        _remoteTipExpiry.Interval = TimeSpan.FromMilliseconds(Math.Max(1, deadline - now));
        _remoteTipExpiry.Start();
    }

    private bool TryGetTipHighlightPoint(out Point point, out bool inContact)
    {
        var host = TipHighlightHost;
        point = default;
        inContact = false;
        if (host is not null && (!host.IsVisible || !IsDescendantOfSameRoot(host)))
        {
            return false;
        }

        // An out-of-bounds pen packet must not fall through to an older mouse
        // position on this page. All pages consult the same viewport sample.
        if (_tipTracker.TryGetPen(Environment.TickCount64, out var sample, out var contact))
        {
            if (host is not null && (sample.X < 0 || sample.X >= host.ActualWidth ||
                                     sample.Y < 0 || sample.Y >= host.ActualHeight))
            {
                return false;
            }

            inContact = contact;
            point = sample;
            return IsPointInsideTipHighlightSurface(host is null ? sample : host.TranslatePoint(sample, InkSurface));
        }

        if (_tipTracker.SuppressMouseFallback)
        {
            return false;
        }

        Point local;
        if (InkSurface.IsStylusOver && Stylus.CurrentStylusDevice is { InRange: true } pen &&
            pen.TabletDevice?.Type != TabletDeviceType.Touch)
        {
            try
            {
                local = pen.GetPosition(InkSurface);
                inContact = !pen.InAir;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
        else if (InkSurface.IsMouseOver && !InkSurface.AreAnyTouchesOver)
        {
            local = Mouse.GetPosition(InkSurface);
            // Some tablet drivers expose contact only as a captured left drag.
            inContact = InkSurface.IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Pressed;
        }
        else
        {
            return false;
        }

        if (!IsPointInsideTipHighlightSurface(local))
        {
            return false;
        }

        point = host is null ? local : InkSurface.TranslatePoint(local, host);
        return true;
    }

    private bool IsDescendantOfSameRoot(Canvas host)
        => ReferenceEquals(PresentationSource.FromVisual(this), PresentationSource.FromVisual(host));

    // InkCanvas can arrange to its minimum extent (250 DIP) on a smaller
    // page. The layer clips that overflow, so it must not own the page gap.
    private bool IsPointInsideTipHighlightSurface(Point point)
        => point.X >= 0 && point.X < Math.Min(ActualWidth, InkSurface.ActualWidth) &&
           point.Y >= 0 && point.Y < Math.Min(ActualHeight, InkSurface.ActualHeight);

    /// <summary>
    /// 高亮跟随笔尖：书写、擦除、套索类交互都保留追踪（含临时橡皮擦、停顿成形）
    /// 只有选择/图形/批注这类自带光标语义的工具才隐藏
    /// </summary>
    private bool CanShowTipHighlight()
        => IsLoaded &&
           // 折叠/隐藏的书写层不得绘制：PDF 工作区多个书写层共用同一块屏幕空间
           // 覆盖层（单页层 + 各连续页层），折叠层仍会按过期布局映射指针位置，
           // 在覆盖层上留下不跟随指针的残影环。
           IsVisible &&
           IsPenTipHighlightEnabled &&
           ResolveInputTool() is EditorToolKind.Pen
               or EditorToolKind.Highlighter
               or EditorToolKind.Eraser
               or EditorToolKind.Lasso;

    private bool IsWritingWithPen
        => _isStylusInContact && ResolveInputTool() is EditorToolKind.Pen or EditorToolKind.Highlighter;

    private void ShowTipHighlight(Point point)
    {
        _tipHighlightPoint = point;
        var firstFrame = !_tipHighlightShown;
        _tipHighlightShown = true;
        if (RemotePenMode.Enabled && firstFrame)
        {
            _tipTracker.Changed += StartTipHighlightWatchdog;
            LayoutUpdated += RemoteTipChanged;
            InkSurface.MouseLeave += RemoteTipChanged;
            InkSurface.StylusLeave += RemoteTipChanged;
        }
        var writing = IsWritingWithPen;
        var tip = TipHighlightMode == Editor.Core.TipHighlightMode.Tip;
        var opacity = tip ? (writing ? 0.88 : 0.96) : (writing ? 0.82 : 0.72);
        UpdateTipHighlightBrush();
        UpdateTipHighlightAppearance();
        UpdateTipHighlightGeometry();

        // While a custom writing cursor is visible the native InkCanvas cursor
        // can otherwise appear as a second dot trailing the ring.
        var replaceCursor = ResolveInputTool() is EditorToolKind.Pen or EditorToolKind.Highlighter;
        if (InkSurface.UseCustomCursor != replaceCursor)
        {
            if (replaceCursor)
            {
                InkSurface.Cursor = Cursors.None;
                InkSurface.UseCustomCursor = true;
            }
            else
            {
                RestoreInkCursor();
            }
        }

        if (firstFrame || _appliedTipHighlightOpacity != opacity)
        {
            _appliedTipHighlightOpacity = opacity;
            TipHighlightVisual.BeginAnimation(OpacityProperty, null);
            TipHighlightVisual.Opacity = opacity;
            TipHighlightVisual.Visibility = Visibility.Visible;
            if (firstFrame && !_isStylusInContact && !RemotePenMode.Enabled)
            {
                TipHighlightVisual.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(opacity * 0.6, opacity, TipHighlightFadeDuration)
                    {
                        FillBehavior = FillBehavior.Stop,
                    });
            }
        }
    }

    private void RestoreInkCursor()
    {
        if (InkSurface.UseCustomCursor)
        {
            InkSurface.ClearValue(CursorProperty);
            InkSurface.UseCustomCursor = false;
        }
    }

    private void HideTipHighlight()
    {
        if (!_tipHighlightShown)
        {
            return;
        }

        _tipHighlightShown = false;
        if (RemotePenMode.Enabled)
        {
            _remoteTipExpiry?.Stop();
            _tipTracker.Changed -= StartTipHighlightWatchdog;
            LayoutUpdated -= RemoteTipChanged;
            InkSurface.MouseLeave -= RemoteTipChanged;
            InkSurface.StylusLeave -= RemoteTipChanged;
        }
        _isStylusInContact = false;
        RestoreInkCursor();
        TipHighlightVisual.BeginAnimation(OpacityProperty, null);
        TipHighlightVisual.Visibility = Visibility.Collapsed;
    }

    private void UpdateTipHighlightGeometry()
    {
        var displayScale = (DisplayScale > 0 ? DisplayScale : 1.0) *
                           (TipHighlightExternalScale > 0 ? TipHighlightExternalScale : 1.0);
        var diameter = ResolveTipHighlightDiameter(displayScale);
        var renderScale = TipHighlightHost is null ? 1.0 / Math.Max(0.0001, displayScale) : 1.0;
        if (_tipHighlightGeometryInitialized &&
            _renderedCompact == IsWritingWithPen &&
            Math.Abs(diameter - _tipHighlightRenderedDiameter) < 0.01 &&
            Math.Abs(renderScale - _tipHighlightRenderedScale) < 0.0001 &&
            DistanceSquared(_tipHighlightPoint, _tipHighlightRenderedPoint) < 0.0001)
        {
            return;
        }

        // Keep the overlay's layout footprint fixed. Contact and zoom only change
        // the render transform, never the measure of the page or viewport.
        var scale = diameter / TipHighlightDiameter;
        if (!_tipHighlightGeometryInitialized || Math.Abs(diameter - _tipHighlightRenderedDiameter) >= 0.01 ||
            _renderedCompact != IsWritingWithPen)
        {
            _renderedCompact = IsWritingWithPen;
            TipHighlightRing.StrokeThickness = TipHighlightStrokeThickness / scale;
            TipHighlightRingRim.StrokeThickness = (TipHighlightStrokeThickness + 2) / scale;
            TipHighlightRing.Margin = new Thickness(1 / scale);
            var rim = _renderedCompact ? 0.9 : TipHighlightTipBorderThickness;
            TipHighlightDotInner.Margin = new Thickness(Math.Min(rim, diameter * 0.2) / scale);
        }

        var offset = diameter * renderScale / 2;
        _tipHighlightTransform.Matrix = new Matrix(scale * renderScale, 0, 0, scale * renderScale,
            _tipHighlightPoint.X - offset, _tipHighlightPoint.Y - offset);
        _tipHighlightRenderedPoint = _tipHighlightPoint;
        _tipHighlightRenderedScale = renderScale;
        _tipHighlightRenderedDiameter = diameter;
        _tipHighlightGeometryInitialized = true;
    }

    private double ResolveTipHighlightDiameter(double displayScale)
    {
        var writing = IsWritingWithPen;
        if (TipHighlightMode != Editor.Core.TipHighlightMode.Tip)
        {
            return writing ? 16 : TipHighlightDiameter;
        }

        var attributes = InkSurface.DefaultDrawingAttributes;
        var width = Math.Max(attributes.Width, attributes.Height) * displayScale;
        var minimum = TipHighlightMinimumSize > 0 ? TipHighlightMinimumSize : 10;
        // Wide highlighters and large zoom factors must not obscure the next character.
        return writing
            ? Math.Clamp(Math.Max(width, minimum * 0.65), 5, 12)
            : Math.Clamp(Math.Max(width, minimum), 4, 64);
    }

    private void UpdateTipHighlightAppearance()
    {
        var brush = _tipHighlightBrush;
        var tip = TipHighlightMode == Editor.Core.TipHighlightMode.Tip;
        if (brush is null || (_appliedTipHighlightIsTip == tip && ReferenceEquals(TipHighlightRing.Stroke, brush)))
        {
            return;
        }

        _appliedTipHighlightIsTip = tip;
        TipHighlightRing.Visibility = TipHighlightRingRim.Visibility = tip ? Visibility.Collapsed : Visibility.Visible;
        TipHighlightDotOuter.Visibility = TipHighlightDotInner.Visibility = tip ? Visibility.Visible : Visibility.Collapsed;
        TipHighlightRing.Stroke = TipHighlightDotInner.Fill = brush;
        var color = brush.Color;
        var bright = (299 * color.R + 587 * color.G + 114 * color.B) >= 155000;
        TipHighlightRingRim.Stroke = TipHighlightDotOuter.Fill = bright ? Brushes.Black : Brushes.White;
    }

    private void ApplyTipHighlightHost()
    {
        var target = TipHighlightHost ?? TipHighlightOverlay;
        var tracker = TipTrackers.GetOrCreateValue(target);
        if (RemotePenMode.Enabled && !ReferenceEquals(_tipTracker, tracker)) HideTipHighlight();
        _tipTracker = tracker;
        if (IsLoaded && !ReferenceEquals(TipHighlightVisual.Parent, target))
        {
            HideTipHighlight();
            if (TipHighlightVisual.Parent is Panel current)
            {
                current.Children.Remove(TipHighlightVisual);
            }

            target.Children.Add(TipHighlightVisual);
        }

        _tipHighlightGeometryInitialized = false;
    }

    /// <summary>主题切换：按登记的作者色整体重算笔迹显示色（存储色不变）?/summary>
    private void OnAppThemeChanged(object? sender, EventArgs e)
    {
        ApplyDrawingAttributes(CurrentDrawingAttributes);
        ApplyThemeStrokeMapping();
        if (_tipHighlightShown)
        {
            UpdateTipHighlightBrush();
        }
    }

    private void UpdateTipHighlightBrush()
    {
        var mapped = InkSurface.DefaultDrawingAttributes.Color;
        var highlightColor = Color.FromRgb(mapped.R, mapped.G, mapped.B);
        if (_tipHighlightBrushInitialized && _tipHighlightBrushColor == highlightColor)
        {
            return;
        }

        _tipHighlightBrush = new SolidColorBrush(highlightColor);
        _tipHighlightBrush.Freeze();
        _tipHighlightBrushColor = highlightColor;
        _tipHighlightBrushInitialized = true;
        UpdateTipHighlightAppearance();
    }

    // 保留原有触控路由入口。触控不参与“停顿成形”会话：只有真实数位笔才采样
    // 触控继续由原生 InkCanvas 处理，避免设备间行为差异；诊断仅标记来源，绝不伪造压力。
    private void InkSurface_PreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (!_isStylusInContact)
        {
            PenInputDiagnostics.Shared.RecordPointer("Touch", $"触控设备 ID={e.TouchDevice.Id}");
        }
    }

    /// <summary>
    /// 原生收集防火墙：会话/擦除窗口内（含擦除刚结束、笔尖未抬的残留窗口），
    /// InkCanvas 若仍提交?Stroke，必然是输入仲裁漏掉的幻影笔迹—
    /// 典型表现就是“擦除路径上跟着多出一笔”。立刻撤掉并屏蔽历史
    /// 正常落笔（无会话、无擦除）不受影响，由标志位?Down 时先行清除保证
    /// </summary>
    private static void ApplyPenResponse(Stroke stroke, bool remoteContact)
    {
        if (!remoteContact)
        {
            InkPressureSmoothing.Apply(stroke, RemotePenMode.Enabled);
            return;
        }
        if (RemoteInkPath.Apply(stroke, includePressure:true))
            PenSessionTrace.Current?.FilteredPath(stroke.StylusPoints.Count);
    }

    private void InkSurface_StrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        var started = Stopwatch.GetTimestamp();
        bool remoteContact = InkSurface.TakePenContact();
        PenInputDiagnostics.Shared.RecordCollectedStroke(e.Stroke.StylusPoints);

        if (!_suppressNativeStrokeCommit && !HasActiveHoldToShapeSession && !IsAnyEraserGestureActive)
        {
            // 从原始压力独立计算保存结果，保留首末点，不把动态预览重复滤波。
            ApplyPenResponse(e.Stroke,remoteContact);
            var strokes = InkSurface.Strokes;
            if (CacheWhiteboardTranslations && strokes.Contains(e.Stroke) &&
                !HandwritingStrokeHistorySuppression.IsSuppressed(strokes))
            {
                var prepared = WhiteboardStroke.Prepare(e.Stroke);
                if (!ReferenceEquals(prepared, e.Stroke))
                {
                    // The native collection already committed this stroke. Keep
                    // that single history entry, including its original pen data.
                    using var scope = HandwritingStrokeHistorySuppression.Begin(strokes);
                    strokes.Replace(e.Stroke, new StrokeCollection { prepared });
                }
            }
            PenSessionTrace.Current?.Collected(started, e.Stroke.StylusPoints);
        }

        if (_suppressNativeStrokeCommit || HasActiveHoldToShapeSession || IsAnyEraserGestureActive)
        {
            RemoveGhostNativeStroke(e.Stroke);
        }

        // 提交后环的可见?位置由每帧同步器维持，无需恢复调度
    }

    private void RecordStylusDiagnostic(StylusEventArgs e, long started)
    {
        _lastStylusDiagnosticTick = Stopwatch.GetTimestamp();
        var points = e.GetStylusPoints(InkSurface);
        PenSessionTrace.Current?.Wpf(started, e.Timestamp, points, true, false);
        if (RemotePenMode.Enabled && points.Count > 0 && !HoldToShapeEnabled &&
            ResolveInputTool() == EditorToolKind.Pen && !IsAnyEraserGestureActive &&
            e.StylusDevice is { Inverted: false, TabletDevice.Type: TabletDeviceType.Stylus } pen)
            InkSurface.BeginPen(pen.Id, pen.TabletDevice.Id, points[^1].PressureFactor,
                new Point(points[^1].X, points[^1].Y));
        var device = e.StylusDevice;
        var tablet = device?.TabletDevice;
        var tabletName = string.IsNullOrWhiteSpace(tablet?.Name) ? "未命名设备" : tablet.Name;
        var description = device is null
            ? "未知设备"
            : $"{tabletName}; 类型={tablet?.Type.ToString() ?? "未知"}; ID={device.Id}";
        PenInputDiagnostics.Shared.RecordStylus(description, points);
    }

    private void RemoveGhostNativeStroke(Stroke stroke)
    {
        var strokes = InkSurface.Strokes;
        if (strokes is not null && strokes.Contains(stroke))
        {
            // 本地历史?EditorViewModel 统一历史都监?CollectionChanged
            // 撤掉幽灵笔迹必须整体屏蔽，否则会污染撤销栈
            using (HandwritingStrokeHistorySuppression.Begin(strokes))
            {
                _isRestoringHistory = true;
                try
                {
                    strokes.Remove(stroke);
                }
                finally
                {
                    _isRestoringHistory = false;
                }
            }
        }

        DebugLog.Write("[Ink] ghost native stroke removed during hold-to-shape/eraser gesture");
    }

    /// <summary>
    /// 锁存“本次落笔手势禁止原生提交”。在会话开?擦除开始时调用
    /// 解锁推迟到抬笔后的下一个调度帧——原生提交可能发生在路由 Up 完成之后
    /// 同步解锁会漏掉它。新的抑制会取消待执行的解锁，不会互相踩踏
    /// </summary>
    private void SuppressNativeStrokeCommit()
    {
        _nativeStrokeSuppressionReleaseOperation?.Abort();
        _nativeStrokeSuppressionReleaseOperation = null;
        _suppressNativeStrokeCommit = true;
    }

    private void ReleaseNativeStrokeSuppression()
    {
        if (!_suppressNativeStrokeCommit)
        {
            return;
        }

        _nativeStrokeSuppressionReleaseOperation?.Abort();
        _nativeStrokeSuppressionReleaseOperation = Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                _nativeStrokeSuppressionReleaseOperation = null;
                _suppressNativeStrokeCommit = false;
                // 解锁后按当前工具恢复原生模式，否则会停留?None 写不出字
                ApplyInputState();
            }));
    }

    private void ClearLassoDraft()
    {
        _isSelectingInk = false;
        _lassoPoints.Clear();
        InkSurface.ReleaseMouseCapture();
        LassoDraft.Visibility = Visibility.Collapsed;
        LassoDraft.Points = new PointCollection();
    }

    private void ResetInkSelection()
    {
        ClearLassoDraft();
        SetInkSelection(Array.Empty<Stroke>());
    }

    private void SetInkSelection(IEnumerable<Stroke> selectedStrokes)
    {
        var strokes = InkSurface.Strokes;
        var previousCount = _selectedStrokes.Count;
        _selectedStrokes = strokes is null
            ? new StrokeCollection()
            : new StrokeCollection(selectedStrokes.Where(strokes.Contains));
        if (_selectedStrokes.Count != previousCount)
        {
            // 选区来源定位：选框/句柄一出现，调用链直接点名是谁建立了选区
            //（“成形后看似切到套索”的头号嫌疑）
            DebugLog.Write(
                $"[Selection] strokes {previousCount} -> {_selectedStrokes.Count}; {CaptureCallers()}");
        }

        // Keep the InkCanvas native selection empty so its black dashed adorner
        // and pale-blue resize handles are never rendered.
        // Select(empty) also forces InkCanvas into Select mode. Avoid a needless
        // mode switch, watchdog callback and layout pass on each recycled page.
        if (InkSurface.GetSelectedStrokes().Count > 0 || InkSurface.GetSelectedElements().Count > 0)
        {
            InkSurface.Select(new StrokeCollection());
        }
        if (previousCount > 0 || _selectedStrokes.Count > 0) RequestCommandRequery();
    }

    /// <summary>选区诊断用：取最近若干帧的“类?方法”调用链?/summary>
    private static string CaptureCallers()
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
            if (frames is null || frames.Length == 0)
            {
                return "<unknown>";
            }

            var names = new List<string>(6);
            foreach (var frame in frames)
            {
                var method = frame.GetMethod();
                if (method is null)
                {
                    continue;
                }

                names.Add($"{method.DeclaringType?.Name ?? "?"}.{method.Name}");
                if (names.Count >= 6)
                {
                    break;
                }
            }

            return string.Join(" <- ", names);
        }
        catch (Exception)
        {
            return "<unavailable>";
        }
    }

    /// <summary>复制选中笔迹：返?ISF 字节快照（跨文件/跨图层粘贴用）?/summary>
    public byte[]? GetSelectedStrokesSnapshot()
    {
        if (InkSurface.Strokes is null || _selectedStrokes.Count == 0)
        {
            return null;
        }

        var strokes = InkSurface.Strokes;
        var selected = new StrokeCollection(_selectedStrokes.Where(strokes.Contains));
        return selected.Count == 0 ? null : EncodeStrokesSnapshot(selected);
    }

    /// <summary>粘贴笔迹快照（默认落在目标中心）；成功返?true?/summary>
    public bool TryPasteStrokesSnapshot(byte[] snapshot, Point? displayCenter)
    {
        if (InkSurface.Strokes is null || snapshot is not { Length: > 0 })
        {
            return false;
        }

        StrokeCollection pasted;
        try
        {
            pasted = new StrokeCollection(new MemoryStream(snapshot));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }

        if (pasted.Count == 0)
        {
            return false;
        }

        var bounds = pasted.GetBounds();
        var sourceCenter = new Point(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        var target = displayCenter ?? sourceCenter;
        var offsetX = target.X - sourceCenter.X;
        var offsetY = target.Y - sourceCenter.Y;
        if (Math.Abs(offsetX) > 0.001 || Math.Abs(offsetY) > 0.001)
        {
            pasted.Transform(new Matrix(1, 0, 0, 1, offsetX, offsetY), true);
        }

        BeginHistoryBatch();
        foreach (var stroke in pasted)
        {
            InkSurface.Strokes.Add(stroke);
        }

        EndHistoryBatch(commitIfChanged: true);
        InkChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private Point ClampPoint(Point point)
    {
        var maxX = Math.Max(0, InkSurface.ActualWidth);
        var maxY = Math.Max(0, InkSurface.ActualHeight);

        return new Point(
            Math.Clamp(point.X, 0, maxX),
            Math.Clamp(point.Y, 0, maxY));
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

    private static DrawingAttributes CreateDefaultDrawingAttributes()
    {
        return new DrawingAttributes
        {
            Color = System.Windows.Media.Colors.DarkRed,
            Height = 2.5,
            Width = 2.5,
            FitToCurve = true,
            IgnorePressure = false,
            IsHighlighter = false,
            StylusTip = StylusTip.Ellipse,
        };
    }

    private void BeginEraserBatchIfNeeded()
    {
        if (_isErasingStrokeBatch)
        {
            return;
        }

        BeginHistoryBatch();
        _isErasingStrokeBatch = true;
    }

    private void EndEraserBatchIfNeeded()
    {
        if (!_isErasingStrokeBatch)
        {
            return;
        }

        _isErasingStrokeBatch = false;
        EndHistoryBatch(commitIfChanged: true);
    }
}
