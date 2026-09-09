using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Views.Controls;

public partial class AnnotationToolGlyph : UserControl
{
    public static readonly DependencyProperty ToolProperty =
        DependencyProperty.Register(
            nameof(Tool),
            typeof(EditorToolKind),
            typeof(AnnotationToolGlyph),
            new PropertyMetadata(EditorToolKind.Select, OnVisualPropertyChanged));

    public static readonly DependencyProperty GlyphBrushProperty =
        DependencyProperty.Register(
            nameof(GlyphBrush),
            typeof(Brush),
            typeof(AnnotationToolGlyph),
            new PropertyMetadata(Brushes.Black));

    public static readonly DependencyProperty ToolIconBrushProperty =
        DependencyProperty.Register(
            nameof(ToolIconBrush),
            typeof(Brush),
            typeof(AnnotationToolGlyph),
            new PropertyMetadata(Brushes.Transparent));

    public static readonly DependencyProperty GlyphSizeProperty =
        DependencyProperty.Register(
            nameof(GlyphSize),
            typeof(double),
            typeof(AnnotationToolGlyph),
            new PropertyMetadata(22d, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowMoreGlyphProperty =
        DependencyProperty.Register(
            nameof(ShowMoreGlyph),
            typeof(bool),
            typeof(AnnotationToolGlyph),
            new PropertyMetadata(false, OnVisualPropertyChanged));

    public AnnotationToolGlyph()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyVisualState();
    }

    public EditorToolKind Tool
    {
        get => (EditorToolKind)GetValue(ToolProperty);
        set => SetValue(ToolProperty, value);
    }

    public Brush GlyphBrush
    {
        get => (Brush)GetValue(GlyphBrushProperty);
        set => SetValue(GlyphBrushProperty, value);
    }

    public Brush ToolIconBrush
    {
        get => (Brush)GetValue(ToolIconBrushProperty);
        set => SetValue(ToolIconBrushProperty, value);
    }

    public double GlyphSize
    {
        get => (double)GetValue(GlyphSizeProperty);
        set => SetValue(GlyphSizeProperty, value);
    }

    public bool ShowMoreGlyph
    {
        get => (bool)GetValue(ShowMoreGlyphProperty);
        set => SetValue(ShowMoreGlyphProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AnnotationToolGlyph glyph)
        {
            glyph.ApplyVisualState();
        }
    }

    private void ApplyVisualState()
    {
        Width = GlyphSize;
        Height = GlyphSize;

        var useMore = ShowMoreGlyph;
        SelectGlyph.Visibility = !useMore && Tool == EditorToolKind.Select ? Visibility.Visible : Visibility.Collapsed;
        PenGlyph.Visibility = !useMore && Tool == EditorToolKind.Pen ? Visibility.Visible : Visibility.Collapsed;
        HighlighterGlyph.Visibility = !useMore && Tool == EditorToolKind.Highlighter ? Visibility.Visible : Visibility.Collapsed;
        EraserGlyph.Visibility = !useMore && Tool == EditorToolKind.Eraser ? Visibility.Visible : Visibility.Collapsed;
        ShapeGlyph.Visibility = !useMore && Tool == EditorToolKind.Shape ? Visibility.Visible : Visibility.Collapsed;
        LassoGlyph.Visibility = !useMore && Tool == EditorToolKind.Lasso ? Visibility.Visible : Visibility.Collapsed;
        CommentGlyph.Visibility = !useMore && Tool == EditorToolKind.Comment ? Visibility.Visible : Visibility.Collapsed;
        MoreGlyph.Visibility = useMore ? Visibility.Visible : Visibility.Collapsed;
    }
}
