using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private PdfTextBox? _obliqueStart;

    private TextQuad? SlantedFrame(PageCoordinates space)
    {
        if (_editor?.BoxDraft is not { IsOblique: true } box || ActualWidth < 1 || ActualHeight < 1) return null;
        var local = box.LocalBounds;
        local.Inflate(6 * space.Size.Width / ActualWidth, 4 * space.Size.Height / ActualHeight);
        return TextQuad.FromRect(local).Map(p => space.ToView(box.PagePoint(p), RenderSize));
    }

    private static void DrawFrame(DrawingContext dc, TextQuad q, Brush? fill, Pen border)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(q.TopLeft, fill != null, true);
            path.LineTo(q.TopRight, true, true);
            path.LineTo(q.BottomRight, true, true);
            path.LineTo(q.BottomLeft, true, true);
        }
        shape.Freeze();
        dc.DrawGeometry(fill,border,shape);
    }

    private static Point[] FramePoints(Rect bounds, TextQuad? tilted)
    {
        if (tilted is not { } q) return Handles(bounds);
        static Point Mid(Point p, Point end) => p + .5 * (end-p);
        return [q.TopLeft, Mid(q.TopLeft,q.TopRight), q.TopRight, Mid(q.TopRight,q.BottomRight),
            q.BottomRight, Mid(q.BottomRight,q.BottomLeft), q.BottomLeft, Mid(q.BottomLeft,q.TopLeft)];
    }

    private static Cursor ResizeCursor(int index, double turn) =>
        ((index + (int)Math.Round(turn / 45) + 8) % 4) switch
        {
            0 => Cursors.SizeNWSE, 1 => Cursors.SizeNS, 2 => Cursors.SizeNESW, _ => Cursors.SizeWE
        };

    private void ResizeOblique(EditorViewModel vm, PageCoordinates space, PdfTextBox box, Vector delta)
    {
        var shift = box.Axes.Align(delta);
        var minW = Math.Min(box.Width, Math.Max(10, box.Style.Size));
        var minH = Math.Min(box.Height, Math.Max(6, box.Style.Size));
        var left = _grip is 0 or 6 or 7 ? Math.Min(shift.X, box.Width - minW) : 0;
        var top = _grip is 0 or 1 or 2 ? Math.Min(shift.Y, box.Height - minH) : 0;
        var right = _grip is 2 or 3 or 4 ? Math.Max(minW, box.Width + shift.X) : box.Width;
        var bottom = _grip is 4 or 5 or 6 ? Math.Max(minH, box.Height + shift.Y) : box.Height;
        Rect Frame(double t) => new(new Point(left*t, top*t),
            new Point(box.Width + (right-box.Width)*t, box.Height + (bottom-box.Height)*t));
        // Move the handle up to the page boundary without changing the
        // opposite corner. Clamping the envelope would shear the text.
        var t = 1d;
        if (!space.Bounds.Contains(box.PageArea(Frame(1))))
        {
            double high = 1;
            t = 0;
            for (int k = 0; k < 20; k++)
            {
                var mid = (t + high) / 2;
                if (space.Bounds.Contains(box.PageArea(Frame(mid)))) t = mid;
                else high = mid;
            }
        }
        vm.SetObliqueFrame(box, Frame(t));
    }
}
