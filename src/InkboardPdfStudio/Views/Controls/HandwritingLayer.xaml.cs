using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Views.Controls;

public partial class HandwritingLayer : UserControl
{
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
        InkSurface.IsHitTestVisible = InkSurface.EditingMode != InkCanvasEditingMode.None;
    }

    private static InkCanvasEditingMode ResolveEditingMode(EditorToolKind tool, bool recognitionModeEnabled)
    {
        if (recognitionModeEnabled && tool == EditorToolKind.Select)
        {
            return InkCanvasEditingMode.None;
        }

        return tool switch
        {
            EditorToolKind.Pen => InkCanvasEditingMode.Ink,
            EditorToolKind.Highlighter => InkCanvasEditingMode.Ink,
            EditorToolKind.Signature => InkCanvasEditingMode.Ink,
            EditorToolKind.Eraser => InkCanvasEditingMode.EraseByPoint,
            EditorToolKind.Lasso => InkCanvasEditingMode.None,
            EditorToolKind.Select => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.None,
        };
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
}
