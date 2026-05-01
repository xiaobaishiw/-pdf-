using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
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
    private bool _isErasingStrokeBatch;
    private readonly List<Point> _lassoPoints = new();
    private readonly Dictionary<StrokeCollection, StrokeHistoryState> _strokeHistory = new();
    private bool _isRestoringHistory;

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

    public static readonly DependencyProperty CurrentDrawingAttributesProperty =
        DependencyProperty.Register(
            nameof(CurrentDrawingAttributes),
            typeof(DrawingAttributes),
            typeof(HandwritingLayer),
            new PropertyMetadata(CreateDefaultDrawingAttributes(), OnDrawingAttributesChanged));

    public static readonly DependencyProperty DisplayScaleProperty =
        DependencyProperty.Register(
            nameof(DisplayScale),
            typeof(double),
            typeof(HandwritingLayer),
            new PropertyMetadata(1.0));

    public HandwritingLayer()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyCurrentState();
        Unloaded += (_, _) => EndEraserBatchIfNeeded();
        LostMouseCapture += (_, _) => EndEraserBatchIfNeeded();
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

    public DrawingAttributes CurrentDrawingAttributes
    {
        get => (DrawingAttributes)GetValue(CurrentDrawingAttributesProperty);
        set => SetValue(CurrentDrawingAttributesProperty, value);
    }

    public double DisplayScale
    {
        get => (double)GetValue(DisplayScaleProperty);
        set => SetValue(DisplayScaleProperty, value);
    }

    public bool CanUndo => TryGetCurrentHistoryState(out var state) && state.UndoSnapshots.Count > 0;
    public bool CanRedo => TryGetCurrentHistoryState(out var state) && state.RedoSnapshots.Count > 0;
    public bool HasSelection => InkSurface.GetSelectedStrokes().Count > 0;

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
        InkSurface.Select(selectedStrokes);
        CommandManager.InvalidateRequerySuggested();
        return selectedStrokes.Count;
    }

    public void ClearInkSelection()
    {
        InkSurface.Select(new StrokeCollection());
        CommandManager.InvalidateRequerySuggested();
    }

    public int DeleteSelectedStrokes()
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = InkSurface.GetSelectedStrokes();
        if (strokes is null || selectedStrokes.Count == 0)
        {
            return 0;
        }

        ExecuteHistoryBatch(() =>
        {
            var strokesToRemove = selectedStrokes.ToList();
            InkSurface.Select(new StrokeCollection());
            foreach (var stroke in strokesToRemove)
            {
                strokes.Remove(stroke);
            }
        });

        return selectedStrokes.Count;
    }

    public bool IsPointOverSelectedStrokes(Point displayPoint)
    {
        var selectedStrokes = InkSurface.GetSelectedStrokes();
        if (selectedStrokes.Count == 0)
        {
            return false;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var basePoint = new Point(displayPoint.X / scale, displayPoint.Y / scale);
        var hitDiameter = Math.Max(6, 14 / scale);
        return selectedStrokes.HitTest(basePoint, hitDiameter).Count > 0;
    }

    public int MoveSelectedStrokes(Vector displayDelta)
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = InkSurface.GetSelectedStrokes();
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
        if (state.LastSnapshot is not null)
        {
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        state.RedoSnapshots.Clear();
        selectedStrokes.Transform(transform, false);
        state.LastSnapshot = SnapshotStrokes(strokes);
        InkSurface.Select(selectedStrokes);
        CommandManager.InvalidateRequerySuggested();
        return selectedStrokes.Count;
    }

    public Rect GetSelectedStrokesDisplayBounds()
    {
        var selectedStrokes = InkSurface.GetSelectedStrokes();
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

    public int ScaleSelectedStrokes(double scaleFactor, Point displayCenter)
    {
        var strokes = InkSurface.Strokes;
        var selectedStrokes = InkSurface.GetSelectedStrokes();
        if (strokes is null || selectedStrokes.Count == 0)
        {
            return 0;
        }

        if (double.IsNaN(scaleFactor) || double.IsInfinity(scaleFactor) || Math.Abs(scaleFactor - 1.0) < 0.001)
        {
            return 0;
        }

        var baseBounds = selectedStrokes.GetBounds();
        if (baseBounds.IsEmpty)
        {
            return 0;
        }

        var clampedScaleFactor = Math.Clamp(scaleFactor, 0.2, 5.0);
        if ((baseBounds.Width * clampedScaleFactor) < 2 || (baseBounds.Height * clampedScaleFactor) < 2)
        {
            return 0;
        }

        var scale = DisplayScale > 0 ? DisplayScale : 1.0;
        var baseCenter = new Point(displayCenter.X / scale, displayCenter.Y / scale);
        var transform = Matrix.Identity;
        transform.ScaleAt(clampedScaleFactor, clampedScaleFactor, baseCenter.X, baseCenter.Y);

        var state = GetOrCreateHistoryState(strokes);
        if (state.LastSnapshot is not null)
        {
            state.UndoSnapshots.Push(state.LastSnapshot);
        }

        state.RedoSnapshots.Clear();
        selectedStrokes.Transform(transform, true);
        state.LastSnapshot = SnapshotStrokes(strokes);
        InkSurface.Select(selectedStrokes);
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

    private static void OnDrawingAttributesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (HandwritingLayer)d;
        control.ApplyDrawingAttributes((DrawingAttributes?)e.NewValue);
    }

    private void ApplyCurrentState()
    {
        ApplyStrokes(Strokes);
        ApplyDrawingAttributes(CurrentDrawingAttributes);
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
    }

    private void ApplyInputState()
    {
        if (!IsLoaded)
        {
            return;
        }

        InkSurface.EditingMode = ResolveEditingMode(SelectedTool, IsRecognitionModeEnabled);
        InkSurface.IsHitTestVisible = ShouldAllowInkSelection(SelectedTool, IsRecognitionModeEnabled) ||
                                      InkSurface.EditingMode != InkCanvasEditingMode.None;
        if (InkSurface.EditingMode != InkCanvasEditingMode.EraseByStroke)
        {
            EndEraserBatchIfNeeded();
        }

        if (!ShouldAllowInkSelection(SelectedTool, IsRecognitionModeEnabled))
        {
            ClearLassoDraft();
        }
    }

    private static InkCanvasEditingMode ResolveEditingMode(EditorToolKind tool, bool recognitionModeEnabled)
    {
        return tool switch
        {
            EditorToolKind.Pen => InkCanvasEditingMode.Ink,
            EditorToolKind.Highlighter => InkCanvasEditingMode.Ink,
            EditorToolKind.Signature => InkCanvasEditingMode.Ink,
            EditorToolKind.Eraser => InkCanvasEditingMode.EraseByStroke,
            EditorToolKind.Lasso => InkCanvasEditingMode.None,
            EditorToolKind.Select when recognitionModeEnabled => InkCanvasEditingMode.None,
            EditorToolKind.Select => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.None,
        };
    }

    private static bool ShouldAllowInkSelection(EditorToolKind tool, bool recognitionModeEnabled)
        => false;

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
        using var stream = new MemoryStream();
        strokes.Save(stream);
        return stream.ToArray();
    }

    private void RestoreStrokeCollection(StrokeCollection target, byte[] snapshot)
    {
        _isRestoringHistory = true;
        try
        {
            var restored = new StrokeCollection(new MemoryStream(snapshot));
            target.Clear();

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
        if (InkSurface.EditingMode == InkCanvasEditingMode.EraseByStroke)
        {
            BeginEraserBatchIfNeeded();
            return;
        }

        if (!ShouldAllowInkSelection(SelectedTool, IsRecognitionModeEnabled) || InkSurface.Strokes is null)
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
        if (InkSurface.EditingMode == InkCanvasEditingMode.EraseByStroke)
        {
            EndEraserBatchIfNeeded();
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
        InkSurface.Select(selectedStrokes);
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
        InkSurface.Select(new StrokeCollection());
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
