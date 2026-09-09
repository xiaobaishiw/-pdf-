using System.Collections.Specialized;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Views.Controls;

public partial class HandwritingLayer : UserControl
{
    private sealed class StrokeHistoryState
    {
        public Stack<byte[]> UndoSnapshots { get; } = new();
        public Stack<byte[]> RedoSnapshots { get; } = new();
        public byte[]? LastSnapshot { get; set; }
        public bool IsHooked { get; set; }
        public int DeferredChangeDepth { get; set; }
        public bool HasDeferredChanges { get; set; }
        public byte[]? DeferredSnapshotBeforeChange { get; set; }
    }

    private bool _isSelectingInk;
    private bool _isMouseEraserGesture;
    private bool _isErasingStrokeBatch;
    private bool _isStylusEraserGesture;
    private bool _isExternalStylusEraserGesture;
    private StylusDevice? _stylusEraserDevice;
    private double? _externalStylusEraserHitDiameter;
    private readonly List<Point> _lassoPoints = new();
    private StrokeCollection _selectedStrokes = new();
    private readonly Dictionary<StrokeCollection, StrokeHistoryState> _strokeHistory = new();
    private bool _isRestoringHistory;
    private readonly DispatcherTimer _predictionPauseTimer;
    private bool _predictionPointerActive;
    private bool _predictionStrokePending;
    private bool _predictionPauseDetected;
    private bool _predictionCustomStrokeActive;
    private Point _lastPredictionPointerPoint;
    private Point _predictionAnchorPoint;
    private Point _predictionAdjustmentStartPoint;
    private TouchDevice? _predictionTouchDevice;
    private DateTime _lastPredictionPointerActivityUtc;
    private readonly List<StylusPoint> _predictionStrokePoints = new();
    private DrawingAttributes? _predictionDrawingAttributes;
    private StrokePredictionResult? _activePrediction;
    private StrokePredictionResult? _lastValidPrediction;
    private IReadOnlyList<Point> _predictionAdjustmentBasePoints = Array.Empty<Point>();
    private bool _tipHighlightShown;
    private Point _tipHighlightPoint;
    private StylusDevice? _tipHighlightDevice;
    private bool _tipHighlightStrokeActive;
    private int _tipHighlightAnimationVersion;

    private const double TipHighlightDiameter = 20.0;
    private const double TipHighlightStrokeThickness = 1.5;
    private const double TipHighlightOpacity = 0.30;
    private static readonly TimeSpan TipHighlightFadeDuration = TimeSpan.FromMilliseconds(200);

    private const double PredictionAdjustmentSensitivity = 1.0;
    private const double MinimumAdjustableShapeSize = 1.0;

    public event EventHandler? InkChanged;

    private static readonly TimeSpan PredictionPauseDuration = TimeSpan.FromMilliseconds(520);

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

    public static readonly DependencyProperty IsLinePredictionEnabledProperty =
        DependencyProperty.Register(
            nameof(IsLinePredictionEnabled),
            typeof(bool),
            typeof(HandwritingLayer),
            new PropertyMetadata(false, OnInputStateChanged));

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
            new PropertyMetadata(false, OnTipHighlightPropertyChanged));

    public static readonly DependencyProperty IsTemporarySelectionActiveProperty =
        DependencyProperty.Register(
            nameof(IsTemporarySelectionActive),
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

    public HandwritingLayer()
    {
        InitializeComponent();
        InkSurface.AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(PredictionMouseLeftButtonDown),
            handledEventsToo: true);
        InkSurface.AddHandler(
            UIElement.PreviewMouseMoveEvent,
            new MouseEventHandler(PredictionMouseMove),
            handledEventsToo: true);
        InkSurface.AddHandler(
            UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler(PredictionMouseLeftButtonUp),
            handledEventsToo: true);
        InkSurface.AddHandler(
            Stylus.PreviewStylusDownEvent,
            new StylusDownEventHandler(PredictionStylusDown),
            handledEventsToo: true);
        InkSurface.AddHandler(
            Stylus.PreviewStylusMoveEvent,
            new StylusEventHandler(PredictionStylusMove),
            handledEventsToo: true);
        InkSurface.AddHandler(
            Stylus.PreviewStylusUpEvent,
            new StylusEventHandler(PredictionStylusUp),
            handledEventsToo: true);
        // InkCanvas may handle stylus packets internally. Listen at the layer
        // as well (including handled events) so the hover ring keeps receiving
        // every in-air packet and can follow the pen continuously.
        AddHandler(
            Stylus.PreviewStylusMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusInAirMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.StylusMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.StylusInAirMoveEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusMove),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusDownEvent,
            new StylusDownEventHandler(HandwritingLayer_PreviewStylusDown),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusUpEvent,
            new StylusEventHandler(HandwritingLayer_PreviewStylusUp),
            handledEventsToo: true);
        InkSurface.AddHandler(
            UIElement.PreviewTouchDownEvent,
            new EventHandler<TouchEventArgs>(PredictionTouchDown),
            handledEventsToo: true);
        InkSurface.AddHandler(
            UIElement.PreviewTouchMoveEvent,
            new EventHandler<TouchEventArgs>(PredictionTouchMove),
            handledEventsToo: true);
        InkSurface.AddHandler(
            UIElement.PreviewTouchUpEvent,
            new EventHandler<TouchEventArgs>(PredictionTouchUp),
            handledEventsToo: true);
        InkSurface.StylusEnter += InkSurface_StylusEnter;
        InkSurface.StylusLeave += InkSurface_StylusLeave;
        _predictionPauseTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(80),
        };
        _predictionPauseTimer.Tick += PredictionPauseTimer_Tick;
        Loaded += (_, _) => ApplyCurrentState();
        Unloaded += (_, _) =>
        {
            EndEraserBatchIfNeeded();
            _isStylusEraserGesture = false;
            _isExternalStylusEraserGesture = false;
            _stylusEraserDevice = null;
            _tipHighlightDevice = null;
            _tipHighlightStrokeActive = false;
            HideTipHighlight(immediate: true);
            ResetPredictionTracking();
        };
        LostMouseCapture += (_, _) =>
        {
            _isMouseEraserGesture = false;
            EndEraserBatchIfNeeded();
            if (CanShowTipHighlight() && InkSurface.IsMouseOver)
            {
                ShowTipHighlight(Mouse.GetPosition(InkSurface));
            }
            else
            {
                HideTipHighlight();
            }
        };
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

    public bool IsLinePredictionEnabled
    {
        get => (bool)GetValue(IsLinePredictionEnabledProperty);
        set => SetValue(IsLinePredictionEnabledProperty, value);
    }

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

    public bool CanUndo => TryGetCurrentHistoryState(out var state) && state.UndoSnapshots.Count > 0;
    public bool CanRedo => TryGetCurrentHistoryState(out var state) && state.RedoSnapshots.Count > 0;
    public bool HasSelection => _selectedStrokes.Count > 0;

    public void BeginEraserGesture()
        => BeginEraserBatchIfNeeded();

    public void EndEraserGesture()
        => EndEraserBatchIfNeeded();

    // EditorLayout owns the stylus barrel-button gesture. This explicit state
    // keeps that temporary mode active even when the pen was hovering when the
    // button was pressed and the tip packets arrive later.
    public void BeginStylusEraserGesture(Point point, double? hitDiameter = null)
    {
        _isExternalStylusEraserGesture = true;
        _externalStylusEraserHitDiameter = hitDiameter is > 0 ? hitDiameter : null;
        _tipHighlightStrokeActive = false;
        _tipHighlightDevice = null;
        HideTipHighlight();
        BeginEraserBatchIfNeeded();
        EraseStrokesAtPoint(point);
    }

    public void EndStylusEraserGesture()
    {
        _isExternalStylusEraserGesture = false;
        _externalStylusEraserHitDiameter = null;
        EndEraserBatchIfNeeded();
    }

    public bool EraseStrokesAtPoint(Point displayPoint)
    {
        var strokes = InkSurface.Strokes;
        if (strokes is null || strokes.Count == 0)
        {
            return false;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var basePoint = new Point(displayPoint.X / scale, displayPoint.Y / scale);
        var hitDiameter = _isExternalStylusEraserGesture && _externalStylusEraserHitDiameter is { } externalDiameter
            ? Math.Max(0.5, externalDiameter)
            : GetEraserHitDiameter();
        var hits = strokes.HitTest(basePoint, hitDiameter)
            .Distinct()
            .ToArray();
        if (hits.Length == 0)
        {
            return false;
        }

        BeginEraserBatchIfNeeded();
        foreach (var stroke in hits)
        {
            strokes.Remove(stroke);
        }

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

        var currentSnapshot = SnapshotStrokes(InkSurface.Strokes);
        var previousSnapshot = state.UndoSnapshots.Pop();
        state.RedoSnapshots.Push(currentSnapshot);
        RestoreStrokeCollection(InkSurface.Strokes, previousSnapshot);
        state.LastSnapshot = previousSnapshot;
        InkChanged?.Invoke(this, EventArgs.Empty);
        CommandManager.InvalidateRequerySuggested();
    }

    public void Redo()
    {
        if (!TryGetCurrentHistoryState(out var state) || InkSurface.Strokes is null || state.RedoSnapshots.Count == 0)
        {
            return;
        }

        var currentSnapshot = SnapshotStrokes(InkSurface.Strokes);
        var nextSnapshot = state.RedoSnapshots.Pop();
        state.UndoSnapshots.Push(currentSnapshot);
        RestoreStrokeCollection(InkSurface.Strokes, nextSnapshot);
        state.LastSnapshot = nextSnapshot;
        InkChanged?.Invoke(this, EventArgs.Empty);
        CommandManager.InvalidateRequerySuggested();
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
                var attributes = stroke.DrawingAttributes.Clone();
                attributes.Color = color;
                stroke.DrawingAttributes = attributes;
            }
        });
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
            state.LastSnapshot = SnapshotStrokes(strokes);
        }
        CommandManager.InvalidateRequerySuggested();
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
            state.LastSnapshot = SnapshotStrokes(strokes);
        }
        CommandManager.InvalidateRequerySuggested();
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
        control.ApplyInputState();
    }

    private static void OnTipHighlightPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HandwritingLayer control)
        {
            return;
        }

        if (!control.CanShowTipHighlight())
        {
            control.HideTipHighlight();
        }
        else if (control._tipHighlightShown)
        {
            control.UpdateTipHighlightGeometry();
            control.UpdateTipHighlightBrush();
        }
    }

    private static void OnDrawingAttributesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyDrawingAttributes((DrawingAttributes?)e.NewValue);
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

    private void ApplyStrokes(StrokeCollection? strokes)
    {
        if (!IsLoaded)
        {
            return;
        }

        InkSurface.Strokes = strokes ?? new StrokeCollection();
        AttachHistoryTracking(InkSurface.Strokes);
        ResetInkSelection();
    }

    private void ApplyDrawingAttributes(DrawingAttributes? attributes)
    {
        if (!IsLoaded)
        {
            return;
        }

        InkSurface.DefaultDrawingAttributes = attributes ?? CreateDefaultDrawingAttributes();
        ApplyEraserHitDiameter();
        if (_tipHighlightShown)
        {
            UpdateTipHighlightBrush();
        }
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
        var useCustomPredictionInput = IsCustomPredictionInput();
        InkSurface.EditingMode = useCustomPredictionInput
            ? InkCanvasEditingMode.None
            : ResolveEditingMode(inputTool, IsRecognitionModeEnabled);
        InkSurface.IsHitTestVisible = useCustomPredictionInput ||
                                      ShouldAllowInkSelection(inputTool, IsRecognitionModeEnabled) ||
                                      InkSurface.EditingMode != InkCanvasEditingMode.None;
        if (InkSurface.EditingMode != InkCanvasEditingMode.EraseByStroke)
        {
            EndEraserBatchIfNeeded();
        }

        if (!ShouldAllowInkSelection(inputTool, IsRecognitionModeEnabled))
        {
            ClearLassoDraft();
        }

        if (!useCustomPredictionInput && !IsPredictionEligible())
        {
            ResetPredictionTracking();
        }

        if (!CanShowTipHighlight())
        {
            HideTipHighlight();
        }
        else if (InkSurface.IsMouseOver)
        {
            ShowTipHighlight(Mouse.GetPosition(InkSurface));
        }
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
                : SelectedTool;

    private double GetEraserHitDiameter()
    {
        return double.IsFinite(EraserHitDiameter) && EraserHitDiameter > 0
            ? EraserHitDiameter
            : 0.5;
    }

    private void AttachHistoryTracking(StrokeCollection strokes)
    {
        var state = GetOrCreateHistoryState(strokes);

        if (!state.IsHooked)
        {
            ((INotifyCollectionChanged)strokes).CollectionChanged += Strokes_CollectionChanged;
            state.IsHooked = true;
        }

        state.LastSnapshot ??= SnapshotStrokes(strokes);
    }

    private void Strokes_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isRestoringHistory || sender is not StrokeCollection strokes)
        {
            return;
        }

        var state = GetOrCreateHistoryState(strokes);
        if (state.DeferredChangeDepth > 0)
        {
            state.HasDeferredChanges = true;
            state.LastSnapshot = SnapshotStrokes(strokes);
            state.RedoSnapshots.Clear();
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        if (state.LastSnapshot is not null)
        {
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        state.RedoSnapshots.Clear();
        state.LastSnapshot = SnapshotStrokes(strokes);
        InkChanged?.Invoke(this, EventArgs.Empty);
        CommandManager.InvalidateRequerySuggested();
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
            LastSnapshot = SnapshotStrokes(strokes),
        };
        _strokeHistory[strokes] = state;
        return state;
    }

    private void BeginHistoryBatch()
    {
        if (!TryGetCurrentHistoryState(out var state))
        {
            return;
        }

        state.DeferredChangeDepth++;
        if (state.DeferredChangeDepth == 1)
        {
            state.HasDeferredChanges = false;
            state.DeferredSnapshotBeforeChange = state.LastSnapshot is null ? null : (byte[])state.LastSnapshot.Clone();
        }
    }

    private void EndHistoryBatch(bool commitIfChanged)
    {
        if (!TryGetCurrentHistoryState(out var state) || state.DeferredChangeDepth == 0)
        {
            return;
        }

        state.DeferredChangeDepth--;
        if (state.DeferredChangeDepth > 0)
        {
            return;
        }

        if (commitIfChanged && state.HasDeferredChanges && state.DeferredSnapshotBeforeChange is not null)
        {
            state.UndoSnapshots.Push(state.DeferredSnapshotBeforeChange);
            state.RedoSnapshots.Clear();
        }

        state.HasDeferredChanges = false;
        state.DeferredSnapshotBeforeChange = null;
        CommandManager.InvalidateRequerySuggested();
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

    private static byte[] SnapshotStrokes(StrokeCollection strokes)
    {
        if (strokes.Count == 0)
        {
            return Array.Empty<byte>();
        }

        using var stream = new MemoryStream();
        strokes.Save(stream);
        return stream.ToArray();
    }

    private void RestoreStrokeCollection(StrokeCollection target, byte[] snapshot)
    {
        _isRestoringHistory = true;
        try
        {
            target.Clear();
            if (snapshot.Length == 0)
            {
                return;
            }

            var restored = new StrokeCollection(new MemoryStream(snapshot));
            foreach (var stroke in restored)
            {
                target.Add(stroke);
            }
        }
        finally
        {
            _isRestoringHistory = false;
        }
    }

    private void InkSurface_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ResolveInputTool() == EditorToolKind.Eraser)
        {
            HideTipHighlight();
            _isMouseEraserGesture = true;
            BeginEraserBatchIfNeeded();
            EraseStrokesAtPoint(e.GetPosition(InkSurface));
            InkSurface.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (CanShowTipHighlight())
        {
            ShowTipHighlight(e.GetPosition(InkSurface));
        }

        BeginPredictionPointer(e.GetPosition(InkSurface));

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
        if (_isMouseEraserGesture && InkSurface.IsMouseCaptured)
        {
            EraseStrokesAtPoint(e.GetPosition(InkSurface));
            e.Handled = true;
            return;
        }

        if (CanShowTipHighlight())
        {
            ShowTipHighlight(e.GetPosition(InkSurface));
        }
        else
        {
            HideTipHighlight();
        }

        TrackPredictionPointer(e.GetPosition(InkSurface));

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
        if (!_predictionCustomStrokeActive)
        {
            EndPredictionPointer(e.GetPosition(InkSurface));
        }

        if (_isMouseEraserGesture)
        {
            _isMouseEraserGesture = false;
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

    private void InkSurface_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!CanShowTipHighlight())
        {
            return;
        }

        ShowTipHighlight(e.GetPosition(InkSurface));
    }

    private void InkSurface_MouseLeave(object sender, MouseEventArgs e)
    {
        HideTipHighlight();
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

    private void InkSurface_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (_isExternalStylusEraserGesture)
        {
            // The outer workspace consumes this packet and erases through its
            // translated coordinate path. Do not start a second gesture here.
            e.Handled = true;
            return;
        }

        if (ResolveInputTool() == EditorToolKind.Eraser)
        {
            _tipHighlightStrokeActive = false;
            _tipHighlightDevice = null;
            HideTipHighlight();
            _isStylusEraserGesture = true;
            _stylusEraserDevice = e.StylusDevice;
            BeginEraserBatchIfNeeded();
            EraseStrokesAtPoint(e.GetPosition(InkSurface));
            InkSurface.CaptureStylus();
            e.Handled = true;
            return;
        }

        _tipHighlightStrokeActive = true;
        _tipHighlightDevice = e.StylusDevice;
        ShowTipHighlight(e.GetPosition(InkSurface), e.StylusDevice);
        BeginPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e));
    }

    private void InkSurface_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_isExternalStylusEraserGesture)
        {
            HideTipHighlight();
            return;
        }

        if (e.StylusDevice is not { } device)
        {
            HideTipHighlight();
            return;
        }

        if (device.InAir ||
            (_tipHighlightStrokeActive &&
             (_tipHighlightDevice is null || ReferenceEquals(_tipHighlightDevice, device))))
        {
            ShowTipHighlight(e.GetPosition(InkSurface), device);
        }
        else
        {
            HideTipHighlight();
        }

        if (_isStylusEraserGesture &&
            (_stylusEraserDevice is null || ReferenceEquals(_stylusEraserDevice, e.StylusDevice)))
        {
            EraseStrokesAtPoint(e.GetPosition(InkSurface));
            e.Handled = true;
            return;
        }

        TrackPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e));
    }

    private void InkSurface_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (_isExternalStylusEraserGesture)
        {
            _tipHighlightStrokeActive = false;
            _tipHighlightDevice = null;
            HideTipHighlight();
            e.Handled = true;
            return;
        }

        if (_isStylusEraserGesture &&
            (_stylusEraserDevice is null || ReferenceEquals(_stylusEraserDevice, e.StylusDevice)))
        {
            _isStylusEraserGesture = false;
            _stylusEraserDevice = null;
            _tipHighlightStrokeActive = false;
            _tipHighlightDevice = null;
            HideTipHighlight();
            EndEraserBatchIfNeeded();
            InkSurface.ReleaseStylusCapture();
            e.Handled = true;
            return;
        }

        if (!_predictionCustomStrokeActive)
        {
            EndPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e));
        }

        _tipHighlightStrokeActive = false;
        _tipHighlightDevice = null;
        HideTipHighlight();
    }

    private void InkSurface_StylusEnter(object sender, StylusEventArgs e)
    {
        if (e.StylusDevice?.InAir == true)
        {
            _tipHighlightDevice = e.StylusDevice;
            ShowTipHighlight(e.GetPosition(InkSurface), e.StylusDevice);
        }
    }

    private void InkSurface_StylusLeave(object sender, StylusEventArgs e)
    {
        if (!_tipHighlightStrokeActive)
        {
            HideTipHighlight();
        }
    }

    private void HandwritingLayer_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        if (_isExternalStylusEraserGesture)
        {
            HideTipHighlight();
            return;
        }

        if (e.StylusDevice is not { } device)
        {
            HideTipHighlight();
            return;
        }

        if (device.InAir ||
            (_tipHighlightStrokeActive &&
             (_tipHighlightDevice is null || ReferenceEquals(_tipHighlightDevice, device))))
        {
            ShowTipHighlight(e.GetPosition(InkSurface), device);
        }
        else
        {
            HideTipHighlight();
        }
    }

    private void HandwritingLayer_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        if (_isExternalStylusEraserGesture || ResolveInputTool() == EditorToolKind.Eraser)
        {
            _tipHighlightStrokeActive = false;
            _tipHighlightDevice = null;
            HideTipHighlight();
            return;
        }

        _tipHighlightStrokeActive = true;
        _tipHighlightDevice = e.StylusDevice;
        ShowTipHighlight(e.GetPosition(InkSurface), e.StylusDevice);
    }

    private void HandwritingLayer_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        _tipHighlightStrokeActive = false;
        _tipHighlightDevice = null;
        HideTipHighlight();
    }

    private bool CanShowTipHighlight()
        => IsLoaded &&
           IsPenTipHighlightEnabled &&
           !IsTemporaryEraserActive &&
           ResolveInputTool() == EditorToolKind.Pen;

    private void ShowTipHighlight(Point point)
        => ShowTipHighlight(point, null);

    private void ShowTipHighlight(Point point, StylusDevice? device)
    {
        if (!CanShowTipHighlight())
        {
            HideTipHighlight();
            return;
        }

        _tipHighlightPoint = point;
        _tipHighlightDevice = device;
        _tipHighlightShown = true;
        UpdateTipHighlightGeometry();
        UpdateTipHighlightBrush();

        _tipHighlightAnimationVersion++;
        TipHighlightRing.BeginAnimation(UIElement.OpacityProperty, null);
        if (TipHighlightRing.Visibility != Visibility.Visible)
        {
            TipHighlightRing.Visibility = Visibility.Visible;
            TipHighlightRing.Opacity = 0;
            TipHighlightRing.BeginAnimation(
                UIElement.OpacityProperty,
                new DoubleAnimation(0, TipHighlightOpacity, TipHighlightFadeDuration)
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                });
        }
        else
        {
            TipHighlightRing.Opacity = TipHighlightOpacity;
        }
    }

    private void HideTipHighlight(bool immediate = false)
    {
        if (!_tipHighlightShown && TipHighlightRing.Visibility == Visibility.Collapsed)
        {
            return;
        }

        _tipHighlightShown = false;
        var animationVersion = ++_tipHighlightAnimationVersion;
        TipHighlightRing.BeginAnimation(UIElement.OpacityProperty, null);

        if (immediate || !IsLoaded)
        {
            TipHighlightRing.Opacity = 0;
            TipHighlightRing.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(TipHighlightRing.Opacity, 0, TipHighlightFadeDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        fade.Completed += (_, _) =>
        {
            if (animationVersion == _tipHighlightAnimationVersion && !_tipHighlightShown)
            {
                TipHighlightRing.Visibility = Visibility.Collapsed;
            }
        };
        TipHighlightRing.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void UpdateTipHighlightGeometry()
    {
        var scale = (DisplayScale > 0 ? DisplayScale : 1.0) *
                    (TipHighlightExternalScale > 0 ? TipHighlightExternalScale : 1.0);
        var diameter = TipHighlightDiameter / scale;
        TipHighlightRing.Width = diameter;
        TipHighlightRing.Height = diameter;
        TipHighlightRing.StrokeThickness = TipHighlightStrokeThickness / scale;
        Canvas.SetLeft(TipHighlightRing, _tipHighlightPoint.X - diameter / 2);
        Canvas.SetTop(TipHighlightRing, _tipHighlightPoint.Y - diameter / 2);
    }

    private void UpdateTipHighlightBrush()
    {
        var color = (CurrentDrawingAttributes ?? CreateDefaultDrawingAttributes()).Color;
        TipHighlightRing.Stroke = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        TipHighlightRing.Opacity = TipHighlightRing.Visibility == Visibility.Visible ? TipHighlightOpacity : 0;
    }

    private void InkSurface_PreviewTouchDown(object sender, TouchEventArgs e)
        => BeginPredictionPointer(e.GetTouchPoint(InkSurface).Position);

    private void InkSurface_PreviewTouchMove(object sender, TouchEventArgs e)
        => TrackPredictionPointer(e.GetTouchPoint(InkSurface).Position);

    private void InkSurface_PreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            EndPredictionPointer(e.GetTouchPoint(InkSurface).Position);
        }
    }

    private void PredictionMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsCustomPredictionInput())
        {
            return;
        }

        BeginPredictionPointer(e.GetPosition(InkSurface));
        InkSurface.CaptureMouse();
        e.Handled = true;
    }

    private void PredictionMouseMove(object sender, MouseEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        TrackPredictionPointer(e.GetPosition(InkSurface));
        e.Handled = true;
    }

    private void PredictionMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        CommitCustomPredictionStroke(e.GetPosition(InkSurface));
        e.Handled = true;
    }

    private void PredictionStylusDown(object sender, StylusDownEventArgs e)
    {
        if (!IsCustomPredictionInput())
        {
            return;
        }

        BeginPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e));
        InkSurface.CaptureStylus();
        e.Handled = true;
    }

    private void PredictionStylusMove(object sender, StylusEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        TrackPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e));
        e.Handled = true;
    }

    private void PredictionStylusUp(object sender, StylusEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        CommitCustomPredictionStroke(e.GetPosition(InkSurface), GetStylusPressure(e));
        e.Handled = true;
    }

    private void PredictionTouchDown(object? sender, TouchEventArgs e)
    {
        if (!IsCustomPredictionInput())
        {
            return;
        }

        BeginPredictionPointer(e.GetTouchPoint(InkSurface).Position, 0.5);
        _predictionTouchDevice = e.TouchDevice;
        InkSurface.CaptureTouch(e.TouchDevice);
        e.Handled = true;
    }

    private void PredictionTouchMove(object? sender, TouchEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        TrackPredictionPointer(e.GetTouchPoint(InkSurface).Position, 0.5);
        e.Handled = true;
    }

    private void PredictionTouchUp(object? sender, TouchEventArgs e)
    {
        if (!_predictionCustomStrokeActive)
        {
            return;
        }

        CommitCustomPredictionStroke(e.GetTouchPoint(InkSurface).Position, 0.5);
        e.Handled = true;
    }

    private void BeginPredictionPointer(Point point, double pressure = 0.5)
    {
        if (!IsPredictionEligible())
        {
            ResetPredictionTracking();
            return;
        }

        if (_predictionPointerActive)
        {
            return;
        }

        _predictionPointerActive = true;
        _predictionStrokePending = true;
        _predictionPauseDetected = false;
        _lastPredictionPointerPoint = point;
        _predictionAnchorPoint = point;
        _predictionAdjustmentStartPoint = point;
        _lastPredictionPointerActivityUtc = DateTime.UtcNow;
        // Let InkCanvas render the real packet stream immediately. Prediction
        // is an optional post-stroke correction, not a replacement input path;
        // holding the tip in a custom preview caused visible lag and drift.
        _predictionCustomStrokeActive = IsCustomPredictionInput();
        _predictionDrawingAttributes = (CurrentDrawingAttributes ?? CreateDefaultDrawingAttributes()).Clone();
        _predictionStrokePoints.Clear();
        _activePrediction = null;
        _lastValidPrediction = null;
        AppendPredictionPoint(point, pressure);
        UpdatePredictionVisual();
        _predictionPauseTimer.Start();
    }

    private void TrackPredictionPointer(Point point, double pressure = 0.5)
    {
        if (!_predictionPointerActive)
        {
            return;
        }

        if (DistanceSquared(_lastPredictionPointerPoint, point) >= 4)
        {
            _predictionPauseDetected = false;
            _lastPredictionPointerPoint = point;
            _lastPredictionPointerActivityUtc = DateTime.UtcNow;

            if (_activePrediction is null)
            {
                AppendPredictionPoint(point, pressure);
                _predictionPauseTimer.Start();
            }
            else
            {
                // Keep the first accepted prediction stable. Re-scaling a shape
                // from every later packet made normal handwriting drift away
                // from the actual pen path.
                _predictionPauseTimer.Stop();
            }

            UpdatePredictionVisual();
        }
    }

    private void EndPredictionPointer(Point point, double pressure = 0.5)
    {
        if (!_predictionPointerActive)
        {
            return;
        }

        _predictionPointerActive = false;
        _predictionPauseTimer.Stop();
    }

    private void PredictionPauseTimer_Tick(object? sender, EventArgs e)
    {
        if (!_predictionPointerActive ||
            DateTime.UtcNow - _lastPredictionPointerActivityUtc < PredictionPauseDuration)
        {
            return;
        }

        _predictionPauseDetected = true;
        _predictionPauseTimer.Stop();
        var prediction = StrokePrediction.TryPredict(GetPredictionPoints());
        if (prediction is not null)
        {
            ActivatePrediction(prediction);
        }
        UpdatePredictionVisual();
    }

    private bool IsPredictionEligible()
        => IsLinePredictionEnabled && (SelectedTool is EditorToolKind.Pen
            or EditorToolKind.Highlighter);

    private bool IsCustomPredictionInput()
    {
        // Keep the helper as the single switch for the preview path. Native
        // InkCanvas input is intentionally used for pen/tablet writing so the
        // committed stroke cannot diverge from what the user sees.
        return false;
    }

    private void ResetPredictionTracking()
    {
        _predictionPauseTimer.Stop();
        _predictionPointerActive = false;
        _predictionStrokePending = false;
        _predictionPauseDetected = false;
        _predictionCustomStrokeActive = false;
        _lastPredictionPointerPoint = default;
        _predictionAnchorPoint = default;
        _predictionAdjustmentStartPoint = default;
        _predictionTouchDevice = null;
        _lastPredictionPointerActivityUtc = default;
        _predictionStrokePoints.Clear();
        _predictionDrawingAttributes = null;
        _activePrediction = null;
        _lastValidPrediction = null;
        _predictionAdjustmentBasePoints = Array.Empty<Point>();
        PredictionOverlay.Strokes.Clear();
    }

    private void AppendPredictionPoint(Point point, double pressure = 0.5)
    {
        if (_predictionStrokePoints.Count > 0)
        {
            var last = _predictionStrokePoints[^1];
            if (DistanceSquared(new Point(last.X, last.Y), point) < 4)
            {
                return;
            }
        }

        _predictionStrokePoints.Add(new StylusPoint(
            point.X,
            point.Y,
            (float)Math.Clamp(pressure, 0.0, 1.0)));
    }

    private IReadOnlyList<Point> GetPredictionPoints()
        => _predictionStrokePoints
            .Select(point => new Point(point.X, point.Y))
            .ToArray();

    private void ActivatePrediction(StrokePredictionResult prediction)
    {
        _activePrediction = prediction;
        _lastValidPrediction = prediction;
        _predictionAnchorPoint = _predictionStrokePoints.Count == 0
            ? prediction.Points[0]
            : new Point(_predictionStrokePoints[0].X, _predictionStrokePoints[0].Y);
        _predictionAdjustmentStartPoint = _lastPredictionPointerPoint;
        var closestPoint = prediction.Points
            .OrderBy(point => DistanceSquared(point, _predictionAnchorPoint))
            .FirstOrDefault(_predictionAnchorPoint);
        var anchorOffset = _predictionAnchorPoint - closestPoint;
        _predictionAdjustmentBasePoints = prediction.Points
            .Select(point => new Point(point.X + anchorOffset.X, point.Y + anchorOffset.Y))
            .ToArray();
    }

    private StrokePredictionResult? BuildAdjustedPrediction(Point currentPoint)
    {
        if (_lastValidPrediction is null || _predictionAdjustmentBasePoints.Count == 0)
        {
            return null;
        }

        if (_lastValidPrediction.Kind == StrokePredictionKind.Line)
        {
            return new StrokePredictionResult(
                StrokePredictionKind.Line,
                new[]
                {
                    _predictionAnchorPoint,
                    currentPoint,
                });
        }

        if (_lastValidPrediction.Kind == StrokePredictionKind.Arrow)
        {
            return AdjustArrowToPointer(currentPoint);
        }

        return ScaleShapeFromHorizontalAdjustment(_lastValidPrediction.Kind, currentPoint);
    }

    private StrokePredictionResult AdjustArrowToPointer(Point currentPoint)
    {
        var basePoints = _predictionAdjustmentBasePoints;
        if (basePoints.Count < 5)
        {
            return new StrokePredictionResult(
                StrokePredictionKind.Arrow,
                new[] { _predictionAnchorPoint, currentPoint });
        }

        var baseTip = basePoints[1];
        var baseLength = Math.Max(1.0, Math.Sqrt(DistanceSquared(_predictionAnchorPoint, baseTip)));
        var currentLength = Math.Sqrt(DistanceSquared(_predictionAnchorPoint, currentPoint));
        if (currentLength < MinimumAdjustableShapeSize)
        {
            var baseDirectionX = (baseTip.X - _predictionAnchorPoint.X) / baseLength;
            var baseDirectionY = (baseTip.Y - _predictionAnchorPoint.Y) / baseLength;
            currentPoint = new Point(
                _predictionAnchorPoint.X + (baseDirectionX * MinimumAdjustableShapeSize),
                _predictionAnchorPoint.Y + (baseDirectionY * MinimumAdjustableShapeSize));
            currentLength = MinimumAdjustableShapeSize;
        }

        var directionX = (currentPoint.X - _predictionAnchorPoint.X) / currentLength;
        var directionY = (currentPoint.Y - _predictionAnchorPoint.Y) / currentLength;
        var normalX = -directionY;
        var normalY = directionX;
        var baseDirectionXForHead = (baseTip.X - _predictionAnchorPoint.X) / baseLength;
        var baseDirectionYForHead = (baseTip.Y - _predictionAnchorPoint.Y) / baseLength;
        var baseNormalX = -baseDirectionYForHead;
        var baseNormalY = baseDirectionXForHead;
        var firstWing = basePoints[2];
        var baseHeadLength = Math.Abs(
            ((firstWing.X - baseTip.X) * -baseDirectionXForHead) +
            ((firstWing.Y - baseTip.Y) * -baseDirectionYForHead));
        var baseHeadHalfWidth = Math.Abs(
            ((firstWing.X - baseTip.X) * baseNormalX) +
            ((firstWing.Y - baseTip.Y) * baseNormalY));
        var scale = currentLength / baseLength;
        var headLength = Math.Clamp(baseHeadLength * scale, 1.0, currentLength * 0.62);
        var headHalfWidth = Math.Clamp(baseHeadHalfWidth * scale, 0.5, currentLength * 0.5);
        var backX = -directionX;
        var backY = -directionY;
        var adjustedFirstWing = new Point(
            currentPoint.X + (backX * headLength) + (normalX * headHalfWidth),
            currentPoint.Y + (backY * headLength) + (normalY * headHalfWidth));
        var adjustedSecondWing = new Point(
            currentPoint.X + (backX * headLength) - (normalX * headHalfWidth),
            currentPoint.Y + (backY * headLength) - (normalY * headHalfWidth));

        return new StrokePredictionResult(
            StrokePredictionKind.Arrow,
            new[]
            {
                _predictionAnchorPoint,
                currentPoint,
                adjustedFirstWing,
                currentPoint,
                adjustedSecondWing,
            });
    }

    private StrokePredictionResult ScaleShapeFromHorizontalAdjustment(
        StrokePredictionKind kind,
        Point currentPoint)
    {
        var baseBounds = GetBounds(_predictionAdjustmentBasePoints);
        var referenceSize = Math.Max(1.0, Math.Max(baseBounds.Width, baseBounds.Height));
        var horizontalDelta = currentPoint.X - _predictionAdjustmentStartPoint.X;

        // The adjustment direction is intentionally inverted: dragging left grows
        // the shape, while dragging right shrinks it.
        var scale = 1.0 - ((horizontalDelta / referenceSize) * PredictionAdjustmentSensitivity);
        var minimumScale = Math.Max(
            MinimumAdjustableShapeSize / Math.Max(1.0, baseBounds.Width),
            MinimumAdjustableShapeSize / Math.Max(1.0, baseBounds.Height));
        scale = Math.Clamp(scale, minimumScale, 8.0);

        var points = _predictionAdjustmentBasePoints
            .Select(point => new Point(
                _predictionAnchorPoint.X + ((point.X - _predictionAnchorPoint.X) * scale),
                _predictionAnchorPoint.Y + ((point.Y - _predictionAnchorPoint.Y) * scale)))
            .ToArray();
        return new StrokePredictionResult(kind, points);
    }

    private static Rect CreateAnchoredBounds(Point anchor, Point current)
    {
        var width = Math.Max(MinimumAdjustableShapeSize, Math.Abs(current.X - anchor.X));
        var height = Math.Max(MinimumAdjustableShapeSize, Math.Abs(current.Y - anchor.Y));
        var directionX = current.X < anchor.X ? -1 : 1;
        var directionY = current.Y < anchor.Y ? -1 : 1;
        var opposite = new Point(
            anchor.X + (width * directionX),
            anchor.Y + (height * directionY));
        return new Rect(
            Math.Min(anchor.X, opposite.X),
            Math.Min(anchor.Y, opposite.Y),
            width,
            height);
    }

    private static IReadOnlyList<Point> CreateRectanglePoints(Rect bounds)
        => new[]
        {
            new Point(bounds.Left, bounds.Top),
            new Point(bounds.Right, bounds.Top),
            new Point(bounds.Right, bounds.Bottom),
            new Point(bounds.Left, bounds.Bottom),
            new Point(bounds.Left, bounds.Top),
        };

    private static Rect GetBounds(IReadOnlyList<Point> points)
    {
        if (points.Count == 0)
        {
            return Rect.Empty;
        }

        var minX = points.Min(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxX = points.Max(point => point.X);
        var maxY = points.Max(point => point.Y);
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private void UpdatePredictionVisual()
    {
        if (!_predictionCustomStrokeActive || _predictionStrokePoints.Count == 0)
        {
            PredictionOverlay.Strokes.Clear();
            return;
        }

        var attributes = _predictionDrawingAttributes ?? CurrentDrawingAttributes ?? CreateDefaultDrawingAttributes();
        var points = _activePrediction?.Points ?? GetPredictionPoints();
        PredictionOverlay.Strokes.Clear();
        if (points.Count < 2)
        {
            return;
        }

        // Use the exact same WPF Ink renderer and drawing attributes as the
        // committed stroke. A Polyline preview applies alpha, pressure, and the
        // highlighter nib differently, which made the stroke change darkness on
        // pointer-up.
        var previewStrokes = CreatePredictedStrokes(
            _predictionStrokePoints,
            points,
            attributes,
            _activePrediction?.Kind);
        foreach (var previewStroke in previewStrokes)
        {
            PredictionOverlay.Strokes.Add(previewStroke);
        }
    }

    public bool CommitPendingPredictionStroke()
    {
        if (!_predictionCustomStrokeActive)
        {
            return false;
        }

        var finalPoint = _lastPredictionPointerPoint;
        if (_predictionStrokePoints.Count > 0 &&
            (double.IsNaN(finalPoint.X) || double.IsNaN(finalPoint.Y)))
        {
            var lastPoint = _predictionStrokePoints[^1];
            finalPoint = new Point(lastPoint.X, lastPoint.Y);
        }

        return CommitCustomPredictionStroke(finalPoint);
    }

    private bool CommitCustomPredictionStroke(Point releasePoint, double releasePressure = 0.5)
    {
        if (!_predictionCustomStrokeActive || InkSurface.Strokes is null)
        {
            return false;
        }

        IReadOnlyList<Point> finalPoints;
        StrokePredictionKind? finalPredictionKind = null;
        if (_activePrediction is not null)
        {
            // Commit exactly the geometry that was last painted in PredictionOverlay.
            // Pointer-up can carry tiny coordinate jitter without a preceding move event;
            // recomputing here would make the committed shape jump to an unseen state.
            var displayedPrediction = _activePrediction ?? _lastValidPrediction;
            finalPredictionKind = displayedPrediction?.Kind;
            finalPoints = displayedPrediction?.Points ?? GetPredictionPoints();
        }
        else
        {
            AppendPredictionPoint(releasePoint, releasePressure);
            var hasPausedAtEndpoint = _predictionPauseDetected ||
                                       DateTime.UtcNow - _lastPredictionPointerActivityUtc >= PredictionPauseDuration;
            var finalPrediction = hasPausedAtEndpoint
                ? StrokePrediction.TryPredict(GetPredictionPoints())
                : null;
            finalPredictionKind = finalPrediction?.Kind;
            finalPoints = finalPrediction?.Points ?? GetPredictionPoints();
        }
        if (finalPoints.Count == 0)
        {
            ResetPredictionTracking();
            return false;
        }

        var attributes = _predictionDrawingAttributes ?? CurrentDrawingAttributes ?? CreateDefaultDrawingAttributes();
        var predictedStrokes = CreatePredictedStrokes(
            _predictionStrokePoints,
            finalPoints,
            attributes,
            finalPredictionKind);
        ExecuteHistoryBatch(() =>
        {
            foreach (var predictedStroke in predictedStrokes)
            {
                InkSurface.Strokes.Add(predictedStroke);
            }
        });
        InkChanged?.Invoke(this, EventArgs.Empty);
        InkSurface.ReleaseMouseCapture();
        InkSurface.ReleaseStylusCapture();
        if (_predictionTouchDevice is not null)
        {
            InkSurface.ReleaseTouchCapture(_predictionTouchDevice);
        }
        ResetPredictionTracking();
        CommandManager.InvalidateRequerySuggested();
        return true;
    }

    private void InkSurface_StrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        var shouldPredict = _predictionStrokePending &&
                            (_predictionPauseDetected ||
                             DateTime.UtcNow - _lastPredictionPointerActivityUtc >= PredictionPauseDuration) &&
                            IsPredictionEligible();
        ResetPredictionTracking();

        if (!shouldPredict || InkSurface.Strokes is null)
        {
            return;
        }

        var sourcePoints = e.Stroke.StylusPoints
            .Select(point => new Point(point.X, point.Y))
            .ToArray();
        var prediction = StrokePrediction.TryPredict(sourcePoints);
        if (prediction is null)
        {
            return;
        }

        var predictedStrokes = CreatePredictedStrokes(
            e.Stroke.StylusPoints,
            prediction.Points,
            e.Stroke.DrawingAttributes,
            prediction.Kind);
        ReplaceCollectedStroke(e.Stroke, predictedStrokes);
    }

    private double GetStylusPressure(StylusEventArgs e)
    {
        try
        {
            var points = e.GetStylusPoints(InkSurface);
            return points.Count == 0 ? 0.5 : Math.Clamp(points[^1].PressureFactor, 0.0, 1.0);
        }
        catch
        {
            // Some legacy tablet drivers expose a stylus device without packet
            // pressure. Keep mouse/touch-compatible pressure in that case.
            return 0.5;
        }
    }

    private static IReadOnlyList<Stroke> CreatePredictedStrokes(
        IEnumerable<StylusPoint> sourcePoints,
        IReadOnlyList<Point> points,
        DrawingAttributes attributes,
        StrokePredictionKind? predictionKind = null)
    {
        var sourcePointList = sourcePoints.ToArray();
        if (predictionKind is null || !StrokePrediction.ShouldPreserveCorners(predictionKind.Value))
        {
            return new[]
            {
                CreatePredictedStroke(sourcePointList, points, attributes, predictionKind),
            };
        }

        var segments = CreateCorneredPredictionSegments(points, predictionKind.Value);
        return segments
            .Select(segment => CreatePredictedStroke(
                sourcePointList,
                segment,
                attributes,
                predictionKind))
            .ToArray();
    }

    private static IReadOnlyList<IReadOnlyList<Point>> CreateCorneredPredictionSegments(
        IReadOnlyList<Point> points,
        StrokePredictionKind kind)
    {
        if (kind == StrokePredictionKind.Arrow && points.Count >= 5)
        {
            // Arrow geometry is stored as tail, tip, wing 1, tip, wing 2 for
            // preview continuity. Commit only the three visible line segments;
            // the return trip from wing 1 to tip would otherwise double that wing.
            return new IReadOnlyList<Point>[]
            {
                new[] { points[0], points[1] },
                new[] { points[1], points[2] },
                new[] { points[3], points[4] },
            };
        }

        var segments = new List<IReadOnlyList<Point>>(Math.Max(0, points.Count - 1));
        for (var index = 1; index < points.Count; index++)
        {
            if (DistanceSquared(points[index - 1], points[index]) <= double.Epsilon)
            {
                continue;
            }

            segments.Add(new[] { points[index - 1], points[index] });
        }

        return segments;
    }

    private static Stroke CreatePredictedStroke(
        Stroke sourceStroke,
        IReadOnlyList<Point> points,
        StrokePredictionKind? predictionKind = null)
        => CreatePredictedStroke(
            sourceStroke.StylusPoints,
            points,
            sourceStroke.DrawingAttributes,
            predictionKind);

    private static Stroke CreatePredictedStroke(
        IEnumerable<StylusPoint> sourcePoints,
        IReadOnlyList<Point> points,
        DrawingAttributes attributes,
        StrokePredictionKind? predictionKind = null)
    {
        var stylusPoints = new StylusPointCollection();
        foreach (var point in points)
        {
            var pressure = FindNearestPressure(sourcePoints, point);
            stylusPoints.Add(new StylusPoint(point.X, point.Y, (float)pressure));
        }

        var committedAttributes = attributes.Clone();
        if (predictionKind is not null && StrokePrediction.ShouldPreserveCorners(predictionKind.Value))
        {
            // WPF spline fitting rounds and overshoots polygon corners and can fold
            // repeated arrow-tip points. Exact predicted vertices must stay linear.
            committedAttributes.FitToCurve = false;
        }

        return new Stroke(stylusPoints)
        {
            DrawingAttributes = committedAttributes,
        };
    }

    private static double FindNearestPressure(IEnumerable<StylusPoint> sourcePoints, Point point)
    {
        var nearestDistance = double.MaxValue;
        var nearestPressure = 0.5;
        foreach (var sourcePoint in sourcePoints)
        {
            var dx = sourcePoint.X - point.X;
            var dy = sourcePoint.Y - point.Y;
            var distance = (dx * dx) + (dy * dy);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestPressure = sourcePoint.PressureFactor;
            }
        }

        return Math.Clamp(nearestPressure, 0.0, 1.0);
    }

    private void ReplaceCollectedStroke(
        Stroke sourceStroke,
        IReadOnlyList<Stroke> predictedStrokes)
    {
        var strokes = InkSurface.Strokes;
        if (strokes is null || !strokes.Contains(sourceStroke) || predictedStrokes.Count == 0)
        {
            return;
        }

        _isRestoringHistory = true;
        try
        {
            strokes.Remove(sourceStroke);
            foreach (var predictedStroke in predictedStrokes)
            {
                strokes.Add(predictedStroke);
            }
        }
        finally
        {
            _isRestoringHistory = false;
        }

        var state = GetOrCreateHistoryState(strokes);
        state.LastSnapshot = SnapshotStrokes(strokes);
        state.RedoSnapshots.Clear();
        CommandManager.InvalidateRequerySuggested();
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
        _selectedStrokes = strokes is null
            ? new StrokeCollection()
            : new StrokeCollection(selectedStrokes.Where(strokes.Contains));

        // Keep the InkCanvas native selection empty so its black dashed adorner
        // and pale-blue resize handles are never rendered.
        InkSurface.Select(new StrokeCollection());
        CommandManager.InvalidateRequerySuggested();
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
            IsHighlighter = false,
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
