using System.IO;
using System.Windows;

namespace InkboardPdfStudio.Services.Text;

internal readonly record struct ObjectSnap(Vector Offset, double? X=null, double? Y=null);

internal static class ObjectArrangement
{
    internal static Rect Frame(IEnumerable<PdfEditBlock> items) =>
        items.Aggregate(Rect.Empty,(r,b)=>Rect.Union(r,b.Bounds));

    // OCR can return a word-sized box for a dash or the edge of a diagram.
    // Keep those ranges available for proofreading, but don't use them to
    // steer a free-moving object. Both selection modes share this rule.
    private static bool CanGuide(PdfEditBlock block)
    {
        if (!block.IsRecognition) return block.Kind != PdfBlockKind.Scan;
        if (!block.Editable) return false;
        var hasText = false;
        for (var i = 0; i < block.SourceLines.Count; i++)
        {
            var atoms = block.SourceLines[i].Atoms;
            for (var j = 0; j < atoms.Count; j++)
            {
                var atom = atoms[j];
                if (atom.IsSpace) continue;
                if (atom.IsUncertain && !atom.Corrected) return false;
                hasText = true;
            }
        }
        return hasText;
    }

    internal static ObjectSnap Snap(IReadOnlyList<PdfEditBlock> items, IReadOnlyList<PdfEditBlock> all,
        Rect page,Vector delta,double radius)
    {
        var frame=Frame(items);
        if(frame.IsEmpty || !page.Contains(frame))return default;
        double dx=Math.Clamp(delta.X,page.Left-frame.Left,page.Right-frame.Right);
        double dy=Math.Clamp(delta.Y,page.Top-frame.Top,page.Bottom-frame.Bottom);
        if(radius<=0)return new(new(dx,dy));
        var ids=items.Select(b=>b.Id).ToHashSet();
        var other=all.Where(b=>!ids.Contains(b.Id) && b.Bounds.Width>=1 && CanGuide(b))
            .Select(b=>b.Bounds).Prepend(page).ToArray();
        (double Shift,double? Line) Find(double pos,double length,double low,double high,double step,bool horizontal)
        {
            var target=step;
            var best=radius+.0001;
            double? line=null;
            foreach(var area in other)
            {
                double start=horizontal ? area.Left:area.Top;
                double size=horizontal ? area.Width:area.Height;
                // Match similar edges/centres first, then adjacent edges.
                for(int i=0;i<5;i++)
                {
                    double guide=start+size*(i switch { 0 or 3=>0,1=>.5,_=>1 });
                    double move=guide-pos-length*(i switch { 0 or 4=>0,1=>.5,_=>1 });
                    double error=Math.Abs(move-step);
                    if(error>=best || move+pos<low || move+pos+length>high)continue;
                    target=move;
                    best=error;
                    line=guide;
                }
            }
            return (target,line);
        }
        var x=Find(frame.X,frame.Width,page.Left,page.Right,dx,true);
        var y=Find(frame.Y,frame.Height,page.Top,page.Bottom,dy,false);
        return new(new(x.Shift,y.Shift),x.Line,y.Line);
    }

    internal static Rect[] Positions(IReadOnlyList<PdfEditBlock> items, string command, Vector delta)
    {
        var frame=Frame(items);
        var result=items.Select(b=>b.Bounds).ToArray();
        if (command is "distributeX" or "distributeY")
        {
            if(items.Count<3)throw new InvalidDataException("等距分布至少需要三个对象。");
            bool horizontal=command=="distributeX";
            var order=Enumerable.Range(0,items.Count).OrderBy(i=>horizontal?result[i].Left:result[i].Top).ToArray();
            double length=horizontal?frame.Width:frame.Height;
            double gap=(length-result.Sum(b=>horizontal?b.Width:b.Height))/(items.Count-1);
            if(gap<-.01)throw new InvalidDataException("空间不足，请先将两端的对象拉开。");
            double cursor=horizontal?frame.Left:frame.Top;
            foreach(var index in order)
            {
                if(horizontal) result[index].X=cursor;
                else result[index].Y=cursor;
                cursor+=(horizontal ? result[index].Width:result[index].Height)+gap;
            }
            return result;
        }
        for(int i=0;i<result.Length;i++)
        {
            ref var r=ref result[i];
            switch(command)
            {
                case "left":r.X=frame.Left; break;
                case "middleX":r.X=frame.Left+(frame.Width-r.Width)/2;break;
                case "right":r.X=frame.Right-r.Width;break;
                case "top":r.Y=frame.Top;break;
                case "middleY":r.Y=frame.Top+(frame.Height-r.Height)/2;break;
                case "bottom":r.Y=frame.Bottom-r.Height;break;
                case "move": r.Offset(delta); break;
                default:throw new InvalidDataException("当前操作不可用。");
            }
        }
        return result;
    }

    internal static Vector FreeSpace(IReadOnlyList<PdfEditBlock> items,IReadOnlyList<PdfEditBlock> others,Rect page,
        Point? at)
    {
        var frame=Frame(items);
        if(frame.IsEmpty || frame.Width>page.Width || frame.Height>page.Height)
            throw new InvalidDataException("文本框超出页面，请在更宽的页面粘贴。");
        var initial=at??frame.TopLeft;
        // Search for room without guessing that a PDF object or an OCR label is expendable.
        var used=others.Where(o=>o.Kind!=PdfBlockKind.Scan && !(o.Kind==PdfBlockKind.Picture && !o.Editable &&
            o.Bounds.Contains(frame))).SelectMany(b=>b.Occupied).ToArray();
        bool Free(Vector offset)
        {
            var moved=Rect.Offset(frame,offset);
            if(!page.Contains(moved))return false;
            foreach(var b in items)
            {
                var region=Rect.Offset(b.Bounds,offset);
                region.Inflate(2,2);
                if(used.Any(u=>u.IntersectsWith(region)))return false;
            }
            return true;
        }
        var basis=new Point(Math.Clamp(initial.X,0,page.Width-frame.Width),
            Math.Clamp(initial.Y,0,page.Height-frame.Height))-frame.TopLeft;
        if(Free(basis))return basis;
        foreach(var shift in new[]{new Vector(0,frame.Height+12),new Vector(frame.Width+12,0),
            new Vector(0,-frame.Height-12),new Vector(-frame.Width-12,0)})
            if(Free(basis+shift))return basis+shift;
        var step=Math.Max(12,Math.Max(page.Width,page.Height)/60);
        for(double y=8;y+frame.Height<=page.Bottom;y+=step)
        for(double x=8;x+frame.Width<=page.Right;x+=step)
        {
            var move=new Point(x,y)-frame.TopLeft;
            if(Free(move))return move;
        }
        throw new InvalidDataException("附近没有足够的空位，已保留原版。可在空白页粘贴。");
    }
}
