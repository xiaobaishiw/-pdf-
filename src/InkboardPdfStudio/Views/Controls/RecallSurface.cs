using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>A visual on the paper, above marks and ink. No input handling,
/// document objects, snapshot pixels, undo entries or export hooks.</summary>
public sealed class RecallSurface : FrameworkElement
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor),
        typeof(EditorViewModel), typeof(RecallSurface), new FrameworkPropertyMetadata(null, EditorChanged));
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page),
        typeof(int), typeof(RecallSurface), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public EditorViewModel? Editor { get => (EditorViewModel?)GetValue(EditorProperty); set => SetValue(EditorProperty, value); }
    public int Page { get => (int)GetValue(PageProperty); set => SetValue(PageProperty, value); }
    private EditorViewModel? _attached;

    private static readonly Brush Active = Ink(31, 90, 192);
    private static readonly Brush Other = Ink(224, 233, 248);
    private static readonly Brush Dot = Ink(102, 128, 171);
    private static readonly Pen Edge = Outline();
    private static Brush Ink(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen Outline()
    {
        var pen = new Pen(Ink(146, 169, 204), 1);
        pen.Freeze();
        return pen;
    }

    public RecallSurface()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Loaded += (_, _) => Attach(Editor);
        Unloaded += (_, _) => Attach(null);
    }

    private static void EditorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RecallSurface { IsLoaded: true } surface) surface.Attach((EditorViewModel?)e.NewValue);
    }

    private void Attach(EditorViewModel? next)
    {
        if (_attached != null) _attached.RecallChanged -= Refresh;
        _attached = next;
        if (next != null) next.RecallChanged += Refresh;
        InvalidateVisual();
    }

    private void Refresh(object? sender, EventArgs args) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        if (Editor is not { IsPdfEditing: false, Recall: { } frame } || Page <= 0 ||
            RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        var items = frame.Set.OnPage(Page);
        if (items.Count == 0) return;
        var active = frame.Active.PageNumber == Page ? frame.Active.Mask : null;
        TextQuad AtSize(TextQuad band) => band.Map(point => new Point(point.X * RenderSize.Width, point.Y * RenderSize.Height));

        // Two distinct annotations may cover the same characters. On reveal,
        // cut the answer out of all other covers without touching the PDF.
        var clip = frame.Revealed && active != null && items.Count > 1;
        if (clip)
        {
            var answer = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var path = answer.Open())
                foreach (var band in active!.Bands)
                {
                    var q = AtSize(band);
                    path.BeginFigure(q.TopLeft, true, true);
                    path.LineTo(q.TopRight, true, false);
                    path.LineTo(q.BottomRight, true, false);
                    path.LineTo(q.BottomLeft, true, false);
                }
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(RenderSize)), answer));
        }
        foreach (var item in items)
            if (!ReferenceEquals(frame.Active, item))
                foreach (var band in item.Mask!.Bands) DrawBand(dc, AtSize(band), false, item.IsArea);
        if (clip) dc.Pop();
        if (!frame.Revealed && active != null)
            foreach (var band in active.Bands) DrawBand(dc, AtSize(band), true, active.IsArea);
    }

    private static void DrawBand(DrawingContext dc, TextQuad quad, bool active, bool area)
    {
        var width = quad.Width;
        var height = quad.Height;
        if (width <= 0 || height <= 0) return;
        var x = quad.Direction / width;
        var y = (quad.BottomLeft - quad.TopLeft) / height;
        dc.PushTransform(new MatrixTransform(x.X, x.Y, y.X, y.Y, quad.TopLeft.X, quad.TopLeft.Y));
        var corner = area ? 0 : Math.Min(Math.Min(width, height) * .14, 4);
        dc.DrawRoundedRectangle(active ? Active : Other, active ? null : Edge,
            new Rect(0, 0, width, height), corner, corner);
        var radius = Math.Min(2.25, Math.Min(width / 16, height / 9));
        if (radius >= .75)
            for (var i = -1; i <= 1; i++)
                dc.DrawEllipse(active ? Brushes.White : Dot, null,
                    new Point(width / 2 + i * radius * 3.8, height / 2), radius, radius);
        dc.Pop();
    }
}
