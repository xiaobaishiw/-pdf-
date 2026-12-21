using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>Lightweight page-local vector layer. Native PDFium renders without annotations.</summary>
public sealed class PdfMarkSurface : FrameworkElement
{
    public bool PicturesOnly { get; set; }
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor),
        typeof(EditorViewModel), typeof(PdfMarkSurface), new FrameworkPropertyMetadata(null, Changed));
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page),
        typeof(int), typeof(PdfMarkSurface), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public EditorViewModel? Editor { get => (EditorViewModel?)GetValue(EditorProperty); set => SetValue(EditorProperty, value); }
    public int Page { get => (int)GetValue(PageProperty); set => SetValue(PageProperty, value); }
    private EditorViewModel? _attached;

    public PdfMarkSurface()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Loaded += (_, _) => Attach(Editor);
        Unloaded += (_, _) => Attach(null);
    }

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var surface = (PdfMarkSurface)d;
        if (surface.IsLoaded) surface.Attach((EditorViewModel?)e.NewValue);
    }

    private void Attach(EditorViewModel? vm)
    {
        if (_attached is not null) _attached.TextSurfaceChanged -= OnChanged;
        _attached = vm;
        if (_attached is not null) _attached.TextSurfaceChanged += OnChanged;
        InvalidateVisual();
    }

    private void OnChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        if (Editor is not { } vm || vm.PageSpace(Page) is not { } space || RenderSize.Width <= 0) return;
        DrawMarks(dc, vm.Studio.Marks, Page, space, RenderSize, PicturesOnly, vm.ActiveMark?.Id);
        if (vm.ActiveTextRange is { } range && range.PageNumber == Page && range.OnInsertedImage == PicturesOnly)
        {
            var blue = new SolidColorBrush(Color.FromArgb(108, 58, 123, 226));
            foreach (var quad in range.Quads.Where(q => Math.Abs(q.Direction.Y) > .01))
                dc.DrawGeometry(blue, null, Polygon(quad.Map(p => space.ToView(p, RenderSize))));
        }
    }

    internal static void DrawMarks(DrawingContext dc, IReadOnlyList<PdfTextMark> marks, int page,
        PageCoordinates space, Size size, bool picturesOnly, string? active = null)
    {
        foreach (var mark in marks)
        {
            if (mark.PageNumber != page || (mark.PictureId is not null) != picturesOnly) continue;
            var brush = new SolidColorBrush(mark.Color);
            foreach (var quad in mark.Quads(space))
            {
                var q = quad.Map(p => space.ToView(p, size));
                if (mark.Kind == PdfTextMarkKind.Highlight)
                    dc.DrawGeometry(brush, null, Polygon(q));
                else
                {
                    var fraction = mark.Kind == PdfTextMarkKind.Underline ? .94 : .52;
                    dc.DrawLine(new Pen(brush, Math.Max(.8, q.Height * .065)),
                        q.TopLeft + (q.BottomLeft - q.TopLeft) * fraction, q.TopRight + (q.BottomRight - q.TopRight) * fraction);
                }
                if (active == mark.Id)
                    dc.DrawGeometry(null, new Pen(Brushes.DodgerBlue, 1) { DashStyle = DashStyles.Dash }, Polygon(q));
            }
        }
    }

    internal static Geometry Polygon(TextQuad q)
    {
        var shape = new StreamGeometry();
        using (var ctx = shape.Open())
        {
            ctx.BeginFigure(q.TopLeft, true, true);
            ctx.LineTo(q.TopRight, true, false);
            ctx.LineTo(q.BottomRight, true, false);
            ctx.LineTo(q.BottomLeft, true, false);
        }
        shape.Freeze();
        return shape;
    }
}
