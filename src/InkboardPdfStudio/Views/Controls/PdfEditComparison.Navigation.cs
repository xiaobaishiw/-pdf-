using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfEditComparison
{
    private enum View { Region, Page, Original, Destination, Manual }
    private View _view;
    private double _scale;
    private Point _center;
    private Canvas? _drag;
    private Point _last;

    private static void Select(Button b, bool selected)
    {
        if (!selected)
        {
            b.ClearValue(BackgroundProperty);
            b.ClearValue(ForegroundProperty);
            b.ClearValue(FontWeightProperty);
            return;
        }
        b.SetResourceReference(BackgroundProperty, "AppSoftBlueBrush");
        b.SetResourceReference(ForegroundProperty, "AppLinkBrush");
        b.FontWeight = FontWeights.SemiBold;
    }

    private Size Viewport => new(Math.Min(LeftPane.ActualWidth, RightPane.ActualWidth), Math.Min(LeftPane.ActualHeight, RightPane.ActualHeight));

    private double FitScale(Rect rect) => Math.Min((Viewport.Width - 20) / rect.Width, (Viewport.Height - 20) / rect.Height);

    private void Fit(View view)
    {
        _view = view;
        if (_pair == null || Viewport.Width <= 20 || Viewport.Height <= 20) return;
        var area = view switch
        {
            View.Region => _pair.Region,
            View.Original => _pair.Original,
            View.Destination => _pair.Destination,
            _ => _pair.Space.Bounds
        };
        if (area.IsEmpty) area = _pair.Space.Bounds;
        if (view != View.Page)
        {
            var margin = Math.Clamp(Math.Max(area.Width, area.Height) * .1, 14, 56);
            area.Inflate(margin, margin);
            area.Intersect(_pair.Space.Bounds);
        }
        _center = new(area.Left + area.Width * .5, area.Top + area.Height * .5);
        _scale = Math.Min(6, FitScale(area));
        DrawView();
    }

    private void DrawView()
    {
        if (_pair == null || Viewport.Width <= 20 || Viewport.Height <= 20) return;
        var page = _pair.Space.Bounds;
        var min = Math.Min(16, FitScale(page));
        _scale = Math.Clamp(_scale, min, 16);
        var size = Viewport;
        double Limit(double coordinate, double length, double available)
        {
            var half = (available * .5 - 10) / _scale;
            return length <= 2 * half ? length / 2 : Math.Clamp(coordinate, half, length - half);
        }
        _center = new(Limit(_center.X, page.Width, size.Width), Limit(_center.Y, page.Height, size.Height));
        var matrix = new MatrixTransform(_scale, 0, 0, _scale,
            size.Width * .5 - _center.X * _scale, size.Height * .5 - _center.Y * _scale);
        matrix.Freeze();
        Before.RenderTransform = After.RenderTransform = BeforeDifference.RenderTransform = AfterDifference.RenderTransform = matrix;
        Zoom.Text = $"{Math.Max(1, Math.Round(_scale * 75))}%";
        Select(Whole, _view == View.Page);
        Select(Region, _view == View.Region);
        Select(OriginalPlace, _view == View.Original);
        Select(DestinationPlace, _view == View.Destination);
    }

    private void PaneResized(object sender, SizeChangedEventArgs e)
    {
        if (_pair == null) return;
        if (_view == View.Manual) DrawView();
        else Fit(_view);
    }

    private void JumpOriginal(object sender, RoutedEventArgs e) => Fit(View.Original);
    private void JumpDestination(object sender, RoutedEventArgs e) => Fit(View.Destination);
    private void ShowPage(object sender, RoutedEventArgs e) => Fit(View.Page);
    private void ShowRegion(object sender, RoutedEventArgs e) => Fit(View.Region);
    private void Bigger(object sender, RoutedEventArgs e) => ScaleBy(1.25);
    private void Smaller(object sender, RoutedEventArgs e) => ScaleBy(.8);

    private void ScaleBy(double factor, Point? focus = null)
    {
        if (_pair == null || _scale <= 0 || Viewport.Width <= 20 || Viewport.Height <= 20) return;
        var next = Math.Clamp(_scale * factor, Math.Min(16, FitScale(_pair.Space.Bounds)), 16);
        if (Math.Abs(next - _scale) < .00001) return;
        if (focus is { } p)
            _center += (p - new Point(Viewport.Width*.5, Viewport.Height*.5)) * (1/_scale - 1/next);
        _view = View.Manual;
        _scale = next;
        DrawView();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        ScaleBy(Math.Pow(1.2, Math.Clamp(e.Delta / 120d,-3,3)), e.GetPosition((Canvas)sender));
        e.Handled = true;
    }

    private void Pan(Vector pixels)
    {
        if (_pair == null || _scale <= 0 || pixels.LengthSquared == 0) return;
        _view = View.Manual;
        _center -= pixels / _scale;
        DrawView();
    }

    private void PanBegin(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Canvas pane || !pane.CaptureMouse()) return;
        _drag = pane;
        _last = e.GetPosition(pane);
        pane.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void PanMove(object sender, MouseEventArgs e)
    {
        if (_drag != sender) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndPan(); return; }
        var here = e.GetPosition(_drag);
        Pan(here - _last);
        _last = here;
        e.Handled = true;
    }

    private void PanEnd(object sender, MouseButtonEventArgs e) => EndPan();
    private void PanCancel(object sender, MouseEventArgs e) => EndPan();
    private void EndPan()
    {
        if (_drag is not { } pane) return;
        _drag = null;
        pane.ClearValue(CursorProperty);
        if (pane.IsMouseCaptured) pane.ReleaseMouseCapture();
    }
}
