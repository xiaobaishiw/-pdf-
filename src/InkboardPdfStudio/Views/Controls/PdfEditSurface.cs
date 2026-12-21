using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>One live input control. All other block outlines are lightweight vector drawing commands.</summary>
public sealed partial class PdfEditSurface : Canvas
{
    private EditorViewModel? _editor;
    private Rect? _cropArea;
    internal void PreviewCrop(Rect? area)
    {
        _cropArea=area;InvalidateVisual();
    }
    private PdfEditBlock? _hover;
    private string? _active;
    private Point _dragOrigin;
    private Rect _dragBox;
    private int _grip = -1;
    private const int Move = 8;
    private static readonly Brush Blue = MakeBrush(255, 35, 112, 220);
    private static readonly Brush Fill = MakeBrush(18, 35, 112, 220);
    private static readonly Pen Outline = MakePen(MakeBrush(176, 45, 122, 226), 1, false);
    private static readonly Pen Locked = MakePen(MakeBrush(166, 107, 119, 135), 1, true);
    private static readonly Pen Active = MakePen(Blue, 1.5, false);

    public PdfEditSurface()
    {
        Background = Brushes.Transparent;
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        DataContextChanged += (_, _) => Attach(IsLoaded ? DataContext as EditorViewModel : null);
        Loaded += (_, _) => { WatchViewport(); Attach(DataContext as EditorViewModel); };
        Unloaded += (_, _) => { WatchViewport(); Attach(null); };
        BuildHandles();
        SizeChanged += (_, _) => { PositionEditor(); PositionHandles(); };
        LostMouseCapture += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, this) || IsMouseCaptured) return;
            if (_objectGesture!=null)CancelObjects();
            if (_press is { End: null }) _press = null;
            CompleteDrag();
        };
        MouseLeave += (_, _) => Hover(null);
    }

    private static Brush MakeBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen MakePen(Brush b, double size, bool dashed)
    {
        var pen = new Pen(b, size);
        if (dashed) pen.DashStyle = new DashStyle([4, 3], 0);
        pen.Freeze();
        return pen;
    }

    private void Attach(EditorViewModel? editor)
    {
        if (_editor == editor) return;
        if (_editor != null)
        {
            CancelBlockDrag();
            _editor.DraftTextRestored -= RestoreDraftText;
            _editor.EditSurfaceChanged -= Rebuild;
            _editor.DraftGeometryChanged -= GeometryChanged;
            _editor.PropertyChanged -= PropertyChanged;
        }
        _editor = editor;
        if (_editor != null)
        {
            _editor.DraftTextRestored += RestoreDraftText;
            _editor.EditSurfaceChanged += Rebuild;
            _editor.DraftGeometryChanged += GeometryChanged;
            _editor.PropertyChanged += PropertyChanged;
        }
        _active = null;
        Rebuild(null, EventArgs.Empty);
    }

    private void PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EditorViewModel.IsApplyingEdit)) return;
        if (_input != null) _input.IsReadOnly = _editor?.IsApplyingEdit == true;
        PositionHandles();
    }

    private PageCoordinates? Space => _editor?.PageSpace(_editor.CurrentPageNumber);

    private void GeometryChanged(object? sender, EventArgs e)
    {
        PositionEditor();
        PositionHandles();
        InvalidateVisual();
    }

    private void Rebuild(object? sender, EventArgs e)
    {
        if (_editor is { IsPdfEditing: true, EditTarget: { } target, BoxDraft: { } box })
        {
            if (_active != target.Id || _input is null)
            {
                RemoveInput();
                _active = target.Id;
                CreateInput(box, _editor.InitialCharacter, _editor.InitialLength);
            }
            PositionEditor();
        }
        else
        {
            _active = null;
            RemoveInput();
        }
        if(_objectGesture!=null && (_editor?.ObjectMode!=true || _editor.CurrentPageNumber!=_objectGesture.Page))CancelObjects();
        UpdateEditBackground();
        PositionHandles();
        Hover(null);
        Cursor = _editor?.IsPlacingText == true ? Cursors.Cross : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_editor is not { IsPdfEditing: true } vm || Space is not { } space || RenderSize.Width < 1) return;
        // Keep the page unobstructed. Only the text or picture currently
        // under the pointer gets a cue. A tiled scan is never a grid of boxes.
        if (_hover is { } hovered && vm.EditTarget?.Includes(hovered) != true && !vm.IsPlacingText && _grip < 0)
        {
            var bounds = space.ToView(hovered.Bounds, RenderSize);
            if (bounds.Width > 1 && bounds.Height > 1)
            {
                bounds.Inflate(2.5, 2);
                if (hovered.Orientation is { } shape)
                    DrawFrame(dc, shape.Map(p => space.ToView(p, RenderSize)), hovered.Editable ? Fill : null, hovered.Editable ? Outline : Locked);
                else dc.DrawRoundedRectangle(hovered.Editable ? Fill : null, hovered.Editable ? Outline : Locked, bounds, 3, 3);
            }
        }
        DrawPick(dc,vm,space);
        if (!vm.HasEditTarget) return;
        var original = space.ToView(vm.EditTarget!.Bounds, RenderSize);
        if (vm.EditTarget.TextBox is not null || vm.EditTarget.ScanChange is not null)
        {
            // The underlying raster remains visible while the WPF editor is active.
            // Cover antialiased edge pixels only in the interactive preview.
            if (_backgroundPage == null && _scanPreview.Count > 0)
            {
                foreach (var (area, image) in _scanPreview)
                    dc.DrawImage(image, space.ToView(area, RenderSize));
            }
            else
            {
                foreach (var area in vm.EditTarget.Occupied)
                {
                    var painted = space.ToView(area, RenderSize);
                    painted.Inflate(1.25, 1.25);
                    RevealPaper(dc, painted);
                }
            }
        }
        if(vm.EditTarget is {ConvertOnApply:true,Image.Replacement: { } replacement})
        {
            RevealPaper(dc,Rect.Inflate(original,2,2));
            dc.DrawImage(replacement.Preview,PreviewBounds(space,vm.DraftBounds));
        }
        else if (vm.EditTarget.Kind == PdfBlockKind.Picture && vm.DraftBounds != vm.EditTarget.Bounds &&
            vm.CurrentPageImage is { } source)
        {
            RevealPaper(dc, Rect.Inflate(original,2,2));
            var zoomed = new ImageBrush(source)
            {
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Stretch = Stretch.Fill,
                Opacity = 1,
                Viewbox = new Rect(original.X / ActualWidth, original.Y / ActualHeight, original.Width / ActualWidth, original.Height / ActualHeight)
            };
            dc.DrawRectangle(zoomed, null, PreviewBounds(space, vm.DraftBounds));
        }
        if(vm.PictureDraft && _cropArea is { } crop)
        {
            var full=PreviewBounds(space,vm.DraftBounds);
            var keep=new Rect(full.X+crop.X*full.Width,full.Y+crop.Y*full.Height,crop.Width*full.Width,crop.Height*full.Height);
            dc.DrawGeometry(MakeBrush(132,8,18,36),null,new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(full),new RectangleGeometry(keep)));
            dc.DrawRectangle(null,MakePen(Brushes.White,2,true),keep);
            dc.DrawRectangle(null,Outline,keep);
        }
        if (SlantedFrame(space) is { } tilted) DrawFrame(dc, tilted, null, Active);
        else dc.DrawRoundedRectangle(null, Active, FrameBounds(space, vm.DraftBounds), 2, 2);
    }

    private static Point[] Handles(Rect r) =>
    [
        r.TopLeft,new(r.X+r.Width/2,r.Top), r.TopRight, new(r.Right,r.Y+r.Height/2),
        r.BottomRight,new(r.X+r.Width/2,r.Bottom),r.BottomLeft,new(r.Left,r.Y+r.Height/2)
    ];

    private Rect PreviewBounds(PageCoordinates space, Rect box)
    {
        var view = space.ToView(box, RenderSize);
        if (_input is not null && _editor?.BoxDraft?.Rotation == 0)
        {
            var top = GetTop(_input);
            if (double.IsFinite(top))
                view.Union(new Rect(view.Left, top, view.Width, _input.ActualHeight * ActualHeight / space.Size.Height));
        }
        return view;
    }

    private int FindGrip(Point p)
    {
        if (_editor is not { HasEditTarget: true } vm || Space is not { } space) return -1;
        var r = FrameBounds(space, vm.DraftBounds);
        var tilted = SlantedFrame(space);
        var grips = FramePoints(r, tilted);
        for (var i = 0; i < grips.Length; i++)
            if (_handles[i].Visibility == Visibility.Visible && (grips[i] - p).Length <= 6.5) return i;
        if (vm.EditTarget?.ScanChange?.Fragment is { } fragment &&
            fragment.ProtectedInk.Any(a => a.Contains(space.FromView(p, RenderSize)))) return -1;
        if (tilted is { } quad) return quad.Contains(p, 3) && !quad.Contains(p, -3) ? Move : -1;
        var border = r;
        border.Inflate(3, 3);
        var inner = r;
        inner.Inflate(-3, -3);
        return border.Contains(p) && (!inner.Contains(p) || vm.EditTarget?.Kind == PdfBlockKind.Picture) ? Move : -1;
    }

    private PdfEditBlock? BlockAt(Point p)
    {
        if (Space is not { } space || _editor is null) return null;
        var spot = space.FromView(p, RenderSize);
        return _editor.EditBlocks.Where(b => b.Contains(spot) && b.Kind != PdfBlockKind.Scan &&
                (b.Kind != PdfBlockKind.Picture || b.Editable))
            .OrderBy(b => b.Kind == PdfBlockKind.Picture).ThenByDescending(b => b.Covers(spot))
            .ThenByDescending(b => b.Editable).ThenBy(b => b.Bounds.Width * b.Bounds.Height).FirstOrDefault();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        // At high zoom the rich editor's scaled caret gutter can extend over a resize handle.
        if (e.Handled || FromHandle(e.OriginalSource as DependencyObject) || _input == null || _editor is not { IsPdfEditing: true, IsApplyingEdit: false } vm ||
            Space is not { } space) return;
        var point = e.GetPosition(this);
        var grip = Keyboard.Modifiers == ModifierKeys.Alt &&
            (SlantedFrame(space)?.Contains(point) ?? FrameBounds(space, vm.DraftBounds).Contains(point))
            ? Move : FindGrip(point);
        if (grip < 0) return;
        e.Handled = true;
        Focus();
        StartDrag(space, point, vm.DraftBounds, grip);
    }

    private void StartDrag(PageCoordinates space, Point point, Rect bounds, int grip)
    {
        SetDragOrigin(space, point, bounds, grip);
        if (!CaptureMouse()) CompleteDrag(cancel: true);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled || !ReferenceEquals(e.Source, this) || _editor is not { IsPdfEditing: true, IsApplyingEdit: false } vm ||
            Space is not { } space) return;
        e.Handled = true;
        Focus();
        if (StartObjectGesture(e.GetPosition(this),Keyboard.Modifiers))
        {
            if(_objectGesture!=null && !CaptureMouse())CancelObjects();
            return;
        }
        ActivateAt(e.GetPosition(this), space, vm);
    }

    private async void ActivateAt(Point p, PageCoordinates space, EditorViewModel vm)
    {
        if (_press != null) CancelBlockDrag();
        var hit = BlockAt(p);
        if (vm.IsPlacingText)
        {
            vm.PlaceText(space.FromView(p, RenderSize));
            return;
        }
        var grip = FindGrip(p);
        if (grip < 0 && hit is { Editable: true, Kind: PdfBlockKind.Picture } && vm.SelectEditBlock(hit)) grip = Move;
        if (grip >= 0)
        {
            StartDrag(space, p, vm.DraftBounds, grip);
            return;
        }
        if (hit != null)
            await ActivateTextAsync(p, space, vm, hit, Mouse.LeftButton == MouseButtonState.Pressed);
        else if (vm.HasDraftChanges) vm.Notice("请先应用当前更改，或按 Esc 放弃");
        else if (vm.HasEditTarget) vm.CancelEditStep();
    }

    // Inspecting the original pixels can outlast a quick press-drag-release.
    // Capture at press time so a release over a different control is not lost.
    private sealed class TextPress { public Point? End { get; set; } }
    private TextPress? _press;

    private async Task ActivateTextAsync(Point p, PageCoordinates space, EditorViewModel vm, PdfEditBlock hit, bool pressed)
    {
        if (!vm.SelectEditBlock(hit)) return;
        var press = pressed && CaptureMouse() ? _press = new TextPress() : null;
        try
        {
            if (hit.IsRecognition) await vm.ActiveEditLoad;
            if (_editor != vm || vm.EditTarget?.Id != hit.Id || _input is not { } input) return;
            // Once the block is active ordinary pointer gestures within the
            // editor select characters. Dragging its frame still moves it.
            await Dispatcher.InvokeAsync(() =>
            {
                if (_input != input || vm.HasDraftChanges) return;
                if (input.GetPositionFromPoint(TranslatePoint(p, input), true) is { } caret)
                    input.CaretPosition = caret;
            }, System.Windows.Threading.DispatcherPriority.Input);
            if (press == null || _press != press || _input != input || vm.HasDraftChanges ||
                vm.EditTarget?.Id != hit.Id || vm.IsApplyingEdit) return;
            SetDragOrigin(space, p, vm.DraftBounds, Move);
            _isPressedBlock = true;
            if (press.End is { } end)
            {
                DragTo(end);
                CompleteDrag();
            }
            else if (IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                DragTo(Mouse.GetPosition(this));
            }
            else CompleteDrag(cancel: true);
        }
        finally
        {
            if (press != null && _press == press)
            {
                _press = null;
                if (_grip < 0 && IsMouseCaptured) ReleaseMouseCapture();
            }
        }
    }

    private void Hover(PdfEditBlock? hit)
    {
        if (_hover == hit) return;
        _hover = hit;
        ToolTip = hit?.Tooltip;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_editor is not { IsPdfEditing: true } vm || Space is not { } space) return;
        var p = e.GetPosition(this);
        if(vm.ObjectMode)
        {
            if(IsMouseCaptured && _objectGesture!=null)
            {
                MoveObjects(p,Keyboard.Modifiers);
                e.Handled=true;
            }
            else
            {
                var obj=BlockAt(p);
                Hover(obj);
                Cursor=obj==null?Cursors.Cross:!EditorViewModel.CanPickObject(obj) || obj.TextBox?.Locked==true?Cursors.Arrow:
                    vm.Picked.Contains(obj)?Cursors.SizeAll:Cursors.Hand;
            }
            return;
        }
        if (IsMouseCaptured && _press != null)
        {
            e.Handled = true;
            return;
        }
        if (IsMouseCaptured && _grip >= 0 && e.LeftButton == MouseButtonState.Pressed)
        {
            DragTo(p);
            e.Handled = true;
            return;
        }
        if (_grip >= 0 || FromHandle(e.OriginalSource as DependencyObject)) { Hover(null); return; }
        if (vm.IsPlacingText) { Cursor = Cursors.Cross; return; }
        var current = FindGrip(p);
        var hit = current < 0 ? BlockAt(p) : null;
        Hover(hit);
        Cursor = current switch
        {
            Move => Cursors.SizeAll,
            >= 0 and < Move => _handles[current].Cursor,
            _ => hit is { Editable: true, Kind: PdfBlockKind.Picture } ? Cursors.SizeAll :
                hit is { Editable: true } ? Cursors.IBeam : Cursors.Arrow
        };
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        if(_objectGesture!=null)_=EndObjectsAsync(e.GetPosition(this),Keyboard.Modifiers);
        else EndPointer(e.GetPosition(this));
        e.Handled = true;
    }

    private void EndPointer(Point release)
    {
        if (_press != null) _press.End = release;
        else if (_grip >= 0)
        {
            DragTo(release);
            CompleteDrag();
        }
        if (IsMouseCaptured) ReleaseMouseCapture();
    }
}
