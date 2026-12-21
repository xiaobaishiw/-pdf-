using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private readonly Thumb[] _handles = new Thumb[9];
    private Vector _thumbDelta;
    private Point _thumbStart;
    private bool _didMove;
    private bool _isPressedBlock;
    private Point _moveGripOrigin;

    private void BuildHandles()
    {
        Cursor[] cursors = [Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE,
            Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE, Cursors.SizeAll];
        string[] labels = ["左上角", "上边", "右上角", "右边", "右下角", "下边", "左下角", "左边", "移动区块"];
        for (var i = 0; i < _handles.Length; i++)
        {
            var grip = i;
            var thumb = _handles[i] = new Thumb
            {
                Name = grip == Move ? "MoveBlock" : "ResizeBlock" + grip,
                Cursor = cursors[i], Focusable = true, IsTabStop = i == Move,
                Visibility = Visibility.Collapsed, SnapsToDevicePixels = true,
                ToolTip = i == Move ? "拖动移动 · 方向键微调 · 按住 Shift 加速" : "拖动" + labels[i] + "调整大小"
            };
            AutomationProperties.SetName(thumb, labels[i]);
            thumb.SetResourceReference(StyleProperty, grip == Move ? "EditMoveGrip" : "EditResizeGrip");
            SetZIndex(thumb, 10);
            thumb.DragStarted += (_, e) =>
            {
                if (_editor is not { HasEditTarget: true, IsApplyingEdit: false } vm || Space is not { } space) return;
                _thumbStart = Mouse.GetPosition(this);
                _thumbDelta = default;
                SetDragOrigin(space, _thumbStart, vm.DraftBounds, grip);
                thumb.Focus();
                e.Handled = true;
            };
            thumb.DragDelta += (_, e) =>
            {
                if (_grip != grip) return;
                // Page coordinates are absolute even if the handle moves to the
                // other side of the box near the top or bottom of the viewport.
                _thumbDelta += new Vector(e.HorizontalChange, e.VerticalChange);
                DragTo(thumb.IsDragging ? Mouse.GetPosition(this) : _thumbStart + _thumbDelta);
                e.Handled = true;
            };
            thumb.DragCompleted += (_, e) =>
            {
                if (_grip != grip) return;
                CompleteDrag(e.Canceled);
                e.Handled = true;
            };
            Children.Add(thumb);
        }
    }

    private bool FromHandle(DependencyObject? source)
    {
        for (var node = source; node != null && node != this; node = InputTree.GetParent(node))
            if (node is Thumb thumb && _handles.Contains(thumb)) return true;
        return false;
    }

    private ScrollViewer? _viewport;
    private void WatchViewport()
    {
        if (_viewport != null) _viewport.ScrollChanged -= ViewportChanged;
        _viewport = null;
        if (!IsLoaded) return;
        for (var parent = InputTree.GetParent(this); parent != null; parent = InputTree.GetParent(parent))
            if (parent is ScrollViewer host)
            {
                _viewport = host;
                host.ScrollChanged += ViewportChanged;
                break;
            }
    }

    private void ViewportChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource == _viewport && _editor?.HasEditTarget == true) PositionHandles();
    }

    private Point MoveAnchor(PageCoordinates space, Rect r, double width, double height)
    {
        var visible = new Rect(RenderSize);
        if (_viewport is { IsVisible: true, ViewportWidth: > 0, ViewportHeight: > 0 } host &&
            host.IsAncestorOf(this))
        {
            var area = Rect.Intersect(visible, new Rect(host.TranslatePoint(new Point(), this),
                new Size(host.ViewportWidth, host.ViewportHeight)));
            if (area.Width >= width && area.Height >= height && area.IntersectsWith(r)) visible = area;
        }
        var x = Math.Clamp(r.Left + 1, visible.Left, Math.Max(visible.Left, visible.Right - width));
        var right = Math.Min(r.Right - width - 1, visible.Right - width);
        var y = Math.Clamp(r.Top, visible.Top, Math.Max(visible.Top, visible.Bottom - height));
        Point[] options = [new(x, r.Top-height-6), new(right, r.Top-height-6),
            new(r.Right+10, y), new(r.Left-width-10, y), new(x, r.Bottom+9), new(right, r.Bottom+9)];
        if (SlantedFrame(space) is { } slanted)
        {
            var corners = new[] { slanted.TopLeft, slanted.TopRight, slanted.BottomLeft, slanted.BottomRight };
            var apex = corners.MinBy(p => p.Y);
            var low = corners.MaxBy(p => p.Y);
            double Anchor(double center) => Math.Clamp(center - width / 2, visible.Left, Math.Max(visible.Left, visible.Right - width));
            options = [new(Anchor(apex.X), apex.Y-height-8), new(Anchor(low.X), low.Y+8), .. options];
        }
        Point? first = null;
        foreach (var p in options)
        {
            var frame = new Rect(p, new Size(width, height));
            if (!visible.Contains(frame)) continue;
            var part = space.FromView(frame, RenderSize);
            if (_editor?.EditTarget?.ScanChange?.Fragment is { } fragment &&
                fragment.ProtectedInk.Any(a => a.IntersectsWith(part))) continue;
            first ??= p;
            if (!_editor!.EditBlocks.Any(b => b.Kind != PdfBlockKind.Scan && _editor.EditTarget?.Includes(b) != true &&
                b.Bounds.IntersectsWith(part) && b.Occupied.Any(other => other.IntersectsWith(part)))) return p;
        }
        return first ?? new Point(x, y);
    }

    private void PositionHandles()
    {
        if (_editor is not { IsPdfEditing: true, HasEditTarget: true } vm || Space is not { } space ||
            ActualWidth < 1 || ActualHeight < 1)
        {
            foreach (var handle in _handles) handle.Visibility = Visibility.Collapsed;
            return;
        }
        var r = FrameBounds(space, vm.DraftBounds);
        var tilted = SlantedFrame(space);
        var points = FramePoints(r,tilted);
        for (var i = 0; i < _handles.Length; i++)
        {
            var handle = _handles[i];
            var move = i == Move;
            var width = move ? 65d : 16;
            var height = move ? 26d : 16;
            double x, y;
            if (move)
            {
                var anchor = handle.IsDragging && _grip == Move
                    ? _moveGripOrigin + (space.ToView(vm.DraftBounds.TopLeft, RenderSize) - space.ToView(_dragBox.TopLeft, RenderSize))
                    : MoveAnchor(space, r, width, height);
                x = anchor.X;
                y = anchor.Y;
            }
            else
            {
                handle.Cursor = ResizeCursor(i, tilted != null ? vm.BoxDraft!.Rotation : 0);
                x = points[i].X - width * .5;
                y = points[i].Y - height * .5;
            }
            handle.IsEnabled = !vm.IsApplyingEdit;
            var nearText = i is 3 or 7 && vm.EditTarget?.ScanChange?.Fragment is { } fragment &&
                fragment.ProtectedInk.Any(a => space.ToView(a, RenderSize).IntersectsWith(new Rect(x, y, width, height)));
            handle.Visibility = !move && !handle.IsDragging &&
                ((i is 1 or 5 && (tilted?.Width ?? r.Width) < 32) ||
                 (i is 3 or 7 && (tilted?.Height ?? r.Height) < 25) || nearText)
                ? Visibility.Collapsed : Visibility.Visible;
            SetLeft(handle, Math.Clamp(x, 0, Math.Max(0, ActualWidth - width)));
            SetTop(handle, Math.Clamp(y, 0, Math.Max(0, ActualHeight - height)));
        }
    }

    private Rect FrameBounds(PageCoordinates space, Rect bounds)
    {
        var box = PreviewBounds(space, bounds);
        var left = box.Left - 6;
        var right = box.Right + 6;
        // Keep the outline in the inter-character gap when editing a short phrase.
        // Corners stay available for resizing even when a side grip would cover ink.
        if (_editor?.EditTarget?.ScanChange?.Fragment is { } fragment)
        {
            foreach (var ink in fragment.ProtectedInk)
            {
                var neighbour = space.ToView(ink, RenderSize);
                if (neighbour.Bottom <= box.Top || neighbour.Top >= box.Bottom) continue;
                if (neighbour.Left >= box.Right - 2)
                    right = Math.Min(right, Math.Max(box.Right, neighbour.Left - 1));
                if (neighbour.Right <= box.Left + 2)
                    left = Math.Max(left, Math.Min(box.Left, neighbour.Right + 1));
            }
        }
        return new Rect(left, box.Top - 4, right - left, box.Height + 8);
    }

    private void SetDragOrigin(PageCoordinates space, Point point, Rect bounds, int grip)
    {
        _editor?.BeginDraftTransform();
        _moveGripOrigin = new Point(GetLeft(_handles[Move]), GetTop(_handles[Move]));
        _dragBox = bounds;
        _obliqueStart = _editor?.BoxDraft is { IsOblique: true } box ? box : null;
        _dragOrigin = space.FromView(point, RenderSize);
        _grip = grip;
        _didMove = false;
        _isPressedBlock = false;
        Hover(null);
    }

    private void DragTo(Point point)
    {
        if (_editor is not { HasEditTarget: true, IsApplyingEdit: false } vm || Space is not { } space || _grip < 0) return;
        if (!_didMove && _isPressedBlock)
        {
            var delta = point - space.ToView(_dragOrigin, RenderSize);
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        }
        _didMove = true;
        var d = space.FromView(point, RenderSize) - _dragOrigin;

        if (_grip != Move && _obliqueStart is { } frame)
        {
            ResizeOblique(vm, space, frame, d);
            return;
        }
        var r = _dragBox;
        var width = space.Size.Width;
        var height = space.Size.Height;
        var minimumW = Math.Min(r.Width, Math.Max(10, vm.BoxDraft?.Style.Size ?? 12));
        var minimumH = Math.Min(r.Height, Math.Max(6, vm.BoxDraft?.Style.Size ?? 8));
        if (_grip == Move)
        {
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && vm.EditTarget!=null)
            {
                var moving=vm.EditTarget with { Bounds=r };
                _snap=ObjectArrangement.Snap([moving],vm.EditBlocks.Where(b=>!moving.Includes(b)).ToArray(),
                    space.Bounds,d,4*space.Size.Width/Math.Max(1,ActualWidth));
                d=_snap.Offset;
            }
            else _snap=default;
            InvalidateVisual();
            r.Location = new Point(Math.Clamp(r.X + d.X, 0, Math.Max(0, width - r.Width)), Math.Clamp(r.Y + d.Y, 0, Math.Max(0, height - r.Height)));
        }
        else
        {
            var l = _grip is 0 or 6 or 7 ? Math.Clamp(r.X + d.X, 0, Math.Max(0, r.Right - minimumW)) : r.Left;
            var t = _grip is 0 or 1 or 2 ? Math.Clamp(r.Y + d.Y, 0, Math.Max(0, r.Bottom - minimumH)) : r.Top;
            var right = _grip is 2 or 3 or 4 ? Math.Clamp(r.Right + d.X, Math.Min(width, r.Left + minimumW), width) : r.Right;
            var bottom = _grip is 4 or 5 or 6 ? Math.Clamp(r.Bottom + d.Y, Math.Min(height, r.Top + minimumH), height) : r.Bottom;
            r = new Rect(new Point(l, t), new Point(right, bottom));
            if (vm.EditTarget?.Kind == PdfBlockKind.Picture && _grip % 2 == 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                var ratio = Math.Min(r.Width / _dragBox.Width, r.Height / _dragBox.Height);
                var w = _dragBox.Width * ratio;
                var h = _dragBox.Height * ratio;
                r = new Rect(_grip is 0 or 6 ? right - w : l, _grip is 0 or 2 ? bottom - h : t, w, h);
            }
        }
        vm.SetDraftPosition(r);
    }

    private void CompleteDrag(bool cancel = false)
    {
        if (_grip < 0) return;
        _grip = -1;
        _snap=default;
        InvalidateVisual();
        _obliqueStart = null;
        _isPressedBlock = false;
        _editor?.EndDraftTransform(cancel);
        PositionHandles();
    }

    internal bool CancelBlockDrag()
    {
        if(_objectGesture!=null)
        {
            CancelObjects();
            if(IsMouseCaptured)ReleaseMouseCapture();
            return true;
        }
        if (_press != null)
        {
            _press = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            _editor?.CancelPendingInspection();
            return true;
        }
        if (_grip < 0) return false;
        if (_handles[_grip].IsDragging) _handles[_grip].CancelDrag();
        else
        {
            CompleteDrag(cancel: true);
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
        return true;
    }

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || _input?.IsKeyboardFocusWithin == true ||
            _editor is not { HasEditTarget: true, IsApplyingEdit: false } vm || Space is not { } space) return;
        if (e.Key == Key.Escape && CancelBlockDrag()) { e.Handled = true; return; }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await vm.ApplyEditAsync();
            return;
        }
        if (_grip >= 0 || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        if (e.Key == Key.Enter && _input != null) { e.Handled = true; _input.Focus(); return; }
        var step = Keyboard.Modifiers == ModifierKeys.Shift ? 10d : 1d;
        var delta = e.Key switch
        {
            Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0),
            Key.Up => new Vector(0, -step), Key.Down => new Vector(0, step),
            _ => default
        };
        if (delta == default) return;
        e.Handled = true;
        var box = vm.DraftBounds;
        box.Location = new Point(Math.Clamp(box.X + delta.X, 0, Math.Max(0, space.Size.Width - box.Width)),
            Math.Clamp(box.Y + delta.Y, 0, Math.Max(0, space.Size.Height - box.Height)));
        vm.SetDraftPosition(box);
    }
}
