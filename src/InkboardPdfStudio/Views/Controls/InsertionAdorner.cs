using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>
/// Draws a vertical insertion line between page thumbnails during drag-and-drop.
/// </summary>
public class InsertionAdorner : Adorner
{
    private static readonly Pen InsertionPen = new(new SolidColorBrush(Color.FromRgb(74, 124, 219)), 3);
    private readonly bool _insertBefore;

    public InsertionAdorner(UIElement adornedElement, bool insertBefore) : base(adornedElement)
    {
        _insertBefore = insertBefore;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var rect = new Rect(AdornedElement.RenderSize);
        var x = _insertBefore ? rect.Left : rect.Right;
        var top = rect.Top - 4;
        var bottom = rect.Bottom + 4;

        dc.DrawLine(InsertionPen, new Point(x, top), new Point(x, bottom));

        // Small arrow caps at top and bottom
        var a = 5;
        dc.DrawLine(InsertionPen, new Point(x - a, top + a), new Point(x, top));
        dc.DrawLine(InsertionPen, new Point(x + a, top + a), new Point(x, top));
        dc.DrawLine(InsertionPen, new Point(x - a, bottom - a), new Point(x, bottom));
        dc.DrawLine(InsertionPen, new Point(x + a, bottom - a), new Point(x, bottom));
    }

    public static void ShowAdorner(ContentPresenter container, bool insertBefore)
    {
        RemoveAdorner(container);
        var layer = AdornerLayer.GetAdornerLayer(container);
        if (layer != null)
        {
            var adorner = new InsertionAdorner(container, insertBefore);
            layer.Add(adorner);
        }
    }

    public static void RemoveAdorner(UIElement element)
    {
        var layer = AdornerLayer.GetAdornerLayer(element);
        if (layer == null) return;
        var adorners = layer.GetAdorners(element);
        if (adorners == null) return;
        foreach (var a in adorners)
        {
            if (a is InsertionAdorner)
                layer.Remove(a);
        }
    }
}
