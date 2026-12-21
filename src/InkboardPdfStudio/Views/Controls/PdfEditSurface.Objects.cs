using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private sealed record ObjectGesture(Point Origin, Point Start, bool Marquee, bool Toggle, int Page);
    private ObjectGesture? _objectGesture;
    private Rect _marquee=Rect.Empty;
    private ObjectSnap _snap;
    private static readonly Pen Guide = MakePen(MakeBrush(215,191,78,157),1,true);

    private void DrawPick(DrawingContext dc, EditorViewModel vm, PageCoordinates space)
    {
        if(vm.ObjectMode)
        {
            foreach(var item in vm.Picked)
            {
                var pen=item.TextBox?.Locked==true?Locked:Active;
                var region=space.ToView(item.Bounds,RenderSize);
                dc.DrawRoundedRectangle(Fill,pen,region,2,2);
                if(_snap.Offset!=default)
                {
                    var moved=space.ToView(Rect.Offset(item.Bounds,_snap.Offset),RenderSize);
                    if (vm.CurrentPageImage is { } image && ActualWidth>0 && ActualHeight>0)
                    {
                        var ghost=new ImageBrush(image)
                        {
                            ViewboxUnits=BrushMappingMode.RelativeToBoundingBox,Stretch=Stretch.Fill,Opacity=.65,
                            Viewbox=new Rect(region.X/ActualWidth,region.Y/ActualHeight,region.Width/ActualWidth,region.Height/ActualHeight)
                        };
                        dc.DrawRectangle(ghost,null,moved);
                    }
                    dc.DrawRoundedRectangle(Fill,Outline,moved,2,2);
                }
            }
            if(!_marquee.IsEmpty)dc.DrawRectangle(Fill,Outline,space.ToView(_marquee,RenderSize));
            if(vm.Picked.Count>1)
            {
                var union=Rect.Offset(ObjectArrangement.Frame(vm.Picked),_snap.Offset);
                var view=space.ToView(union,RenderSize);
                view.Inflate(3,3);
                dc.DrawRoundedRectangle(null,Outline,view,2,2);
            }
        }
        if(_snap.X is double x)
        {
            double guide=x*ActualWidth/space.Size.Width;
            dc.DrawLine(Guide,new(guide,0),new(guide,ActualHeight));
        }
        if(_snap.Y is double y)
        {
            double guide=y*ActualHeight/space.Size.Height;
            dc.DrawLine(Guide,new(0,guide),new(ActualWidth,guide));
        }
    }

    internal bool StartObjectGesture(Point point, ModifierKeys modifiers)
    {
        if(_editor is not {IsPdfEditing:true,IsApplyingEdit:false,HasEditTarget:false,IsPlacingText:false} vm ||
            Space is not { } space)return false;
        bool toggle=modifiers.HasFlag(ModifierKeys.Control);
        if(!vm.ObjectMode && !(toggle && vm.ToggleObjects()))return false;
        var hit=BlockAt(point);
        var origin=space.FromView(point,RenderSize);
        if(hit!=null)
        {
            if(toggle || !vm.Picked.Contains(hit))vm.PickObjects([hit],toggle);
            if(toggle || !vm.Picked.Contains(hit) || !vm.CanEditObjects)return true;
        }
        _objectGesture=new(point,origin,hit==null,toggle,vm.CurrentPageNumber);
        return true;
    }

    internal void MoveObjects(Point point, ModifierKeys modifiers)
    {
        if(_objectGesture is not { } start || _editor is not {ObjectMode:true} vm || Space is not { } space ||
            vm.CurrentPageNumber!=start.Page)return;
        var current=space.FromView(point,RenderSize);
        if(start.Marquee)_marquee=new(start.Start,current);
        else if((point-start.Origin).Length>=3)
            _snap=ObjectArrangement.Snap(vm.Picked,vm.EditBlocks,space.Bounds,current-start.Start,
                modifiers.HasFlag(ModifierKeys.Alt)?0:4*space.Size.Width/Math.Max(1,ActualWidth));
        else _snap=default;
        InvalidateVisual();
    }

    private void CancelObjects()
    {
        _objectGesture=null;_marquee=Rect.Empty;_snap=default;
        InvalidateVisual();
    }

    internal async Task EndObjectsAsync(Point point,ModifierKeys modifiers)
    {
        if(_objectGesture is not { } start || _editor is not {ObjectMode:true} vm || vm.CurrentPageNumber!=start.Page)
        { CancelObjects();return; }
        MoveObjects(point,modifiers);
        var area=_marquee;
        var offset=_snap.Offset;
        CancelObjects();
        if(IsMouseCaptured)ReleaseMouseCapture();
        if(start.Marquee)
        {
            vm.PickObjects(vm.EditBlocks.Where(b=>EditorViewModel.CanPickObject(b) && area.Contains(b.Bounds)),start.Toggle);
        }
        else if(offset.Length>.01)await vm.ArrangeObjectsAsync("move",offset);
    }

    internal bool ObjectShortcut(Key key,ModifierKeys modifiers)
    {
        if(_editor is not {ObjectMode:true} vm || _input!=null)return false;
        if(key==Key.Escape)
        {
            if(!CancelBlockDrag())vm.CancelEditStep();
            return true;
        }
        if(_objectGesture!=null)return false;
        string? action=null;
        Vector delta=default;
        if(modifiers==ModifierKeys.Control)
        {
            if(key==Key.A){vm.PickObjects(vm.EditBlocks.Where(EditorViewModel.CanPickObject));return true;}
            action=key switch {Key.C=>"copy",Key.V=>"paste",Key.D=>"duplicate",Key.G=>"group",_=>null};
        }
        else if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && key==Key.G)action="ungroup";
        else if(modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            var step=modifiers==ModifierKeys.None?1:10;
            delta=key switch
            {
                Key.Left=>new(-step,0),Key.Right=>new(step,0),Key.Up=>new(0,-step),Key.Down=>new(0,step),_=>default
            };
            if(delta!=default)action="move";
            else if(key==Key.Delete && modifiers==ModifierKeys.None)action="delete";
        }
        if(action==null)return false;
        _=vm.ArrangeObjectsAsync(action,delta);
        return true;
    }
}
