using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>Share the same selection drag on a single page and in the continuous viewport.
/// The moving preview is a crop of the already rendered page. Defer OCR inspection, PDF
/// changes and switching to edit mode until release, with one undo step for the gesture.</summary>
internal sealed class ScanSelectionDrag : Adorner
{
    private readonly AdornerLayer _layer;
    private readonly EditorViewModel _editor;
    private readonly PageTextRange _selection;
    private readonly PageCoordinates _space;
    private readonly Size _view;
    private readonly Point _start;
    private readonly Rect _bounds;
    private readonly ImageBrush? _image;
    private readonly GeometryGroup _regions = new() { FillRule = FillRule.Nonzero };
    private readonly Pen _border = new(new SolidColorBrush(Color.FromRgb(26, 103, 218)), 1.5);
    private Vector _delta;
    private bool _closed;
    internal bool Moving { get; private set; }

    private ScanSelectionDrag(FrameworkElement page, AdornerLayer layer, EditorViewModel editor,
        PageTextRange selection, PageCoordinates space, Point start, ImageSource? image) : base(page)
    {
        _layer = layer;
        _editor = editor;
        _selection = selection;
        _space = space;
        _view = page.RenderSize;
        _start = start;
        Cursor = Cursors.SizeAll;
        _bounds = space.ToView(selection.Quads.Aggregate(Rect.Empty, (b, q) => Rect.Union(b, q.Bounds)), _view);
        // Draw each selected run separately. A two-line title can have a
        // neighbouring picture in the whitespace to the right of its short row.
        foreach (var quad in selection.Quads)
        {
            var region = new StreamGeometry();
            using (var shape = region.Open())
            {
                shape.BeginFigure(space.ToView(quad.TopLeft, _view), true, true);
                shape.LineTo(space.ToView(quad.TopRight, _view), false, false);
                shape.LineTo(space.ToView(quad.BottomRight, _view), false, false);
                shape.LineTo(space.ToView(quad.BottomLeft, _view), false, false);
            }
            _regions.Children.Add(region);
        }
        _regions.Freeze();
        if (image is not null)
            _image = new ImageBrush(image)
            {
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(_bounds.X / _view.Width, _bounds.Y / _view.Height,
                    _bounds.Width / _view.Width, _bounds.Height / _view.Height),
                Stretch = Stretch.Fill,
                Opacity = .88
            };
        _border.Freeze();
    }

    internal static bool Hit(EditorViewModel editor, int page, Point point, Size view)
    {
        if (!editor.CanRequestScanEdit || editor.IsChoosingOcrArea || view.Width < 1 || view.Height < 1 ||
            editor.ActiveTextRange is not { Quads.Count: > 0 } selection || selection.PageNumber != page ||
            editor.PageSpace(page) is not { } space) return false;
        var p = space.FromView(point, view);
        if (!selection.Quads.Any(q => q.Contains(p))) return false;
        return selection.Quads.All(q => q.Direction.X > 0 && Math.Abs(q.Direction.Y) < q.Width * .13);
    }

    internal static bool TryBegin(FrameworkElement surface, ImageSource? source, EditorViewModel editor,
        int page, Point start, InputEventArgs e)
    {
        if (e is not MouseButtonEventArgs { ChangedButton: MouseButton.Left, StylusDevice: null } ||
            Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift) || !Hit(editor, page, start, surface.RenderSize) ||
            editor.PageSpace(page) is not { } space || AdornerLayer.GetAdornerLayer(surface) is not { } layer)
            return false;
        var drag = new ScanSelectionDrag(surface, layer, editor, editor.ActiveTextRange!, space, start, source);
        layer.Add(drag);
        if (!drag.CaptureMouse()) { drag.Cancel(); return false; }
        drag.Unloaded += drag.OnUnloaded;
        e.Handled = true;
        return true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Cancel();

    private bool Valid => !_closed && AdornedElement.IsVisible && AdornedElement.RenderSize == _view &&
        _editor.CanRequestScanEdit && ReferenceEquals(_selection, _editor.ActiveTextRange);

    internal void Preview(Point current)
    {
        if (!Valid) { Cancel(); return; }
        var shift = current - _start;
        if (!Moving && Math.Abs(shift.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(shift.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        Moving = true;
        _delta = Constrain(shift, _bounds, _view, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        InvalidateVisual();
    }

    internal static Vector Constrain(Vector shift, Rect bounds, Size view, bool lockAxis)
    {
        if (lockAxis)
        {
            if (Math.Abs(shift.X) > Math.Abs(shift.Y)) shift.Y = 0;
            else shift.X = 0;
        }
        return new Vector(
            Math.Clamp(shift.X, -bounds.Left, Math.Max(-bounds.Left, view.Width - bounds.Right)),
            Math.Clamp(shift.Y, -bounds.Top, Math.Max(-bounds.Top, view.Height - bounds.Bottom)));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!Moving || _closed) return;
        var target = _bounds;
        dc.PushTransform(new TranslateTransform(_delta.X, _delta.Y));
        dc.DrawGeometry(_image, null, _regions);
        target.Inflate(2, 2);
        dc.DrawRoundedRectangle(null, _border, target, 2, 2);
        dc.Pop();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        // Capture can dispatch a synthetic move before the first physical
        // movement. A release is handled by MouseLeftButtonUp or LostCapture.
        if (e.LeftButton == MouseButtonState.Pressed) Preview(e.GetPosition(AdornedElement));
        e.Handled = true;
    }

    protected override async void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        try { await DropAsync(e.GetPosition(AdornedElement)); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DebugLog.WriteException("Failed to preview a scan selection move", ex);
            _editor.Notice("无法移动所选文字，已保留原图。");
        }
    }

    internal async Task DropAsync(Point end)
    {
        Preview(end);
        if (!Valid) return;
        Cancel();
        if (!Moving)
        {
            await _editor.SelectTextAsync(_selection.PageNumber, _start, _start, _view);
            return;
        }
        if (_delta.Length < 1) return;
        var offset = _space.FromView(_start + _delta, _view) - _space.FromView(_start, _view);
        await _editor.MoveSelectedScanTextAsync(_selection, offset);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => Cancel();

    internal void Cancel()
    {
        if (_closed) return;
        _closed = true;
        Unloaded -= OnUnloaded;
        if (IsMouseCaptured) ReleaseMouseCapture();
        _layer.Remove(this);
    }
}
