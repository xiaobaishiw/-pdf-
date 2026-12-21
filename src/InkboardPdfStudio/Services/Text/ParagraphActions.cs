using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static class ParagraphActions
{
    internal static (PdfTextBox Box, int Start, int Length) List(PdfTextBox box,int start,int length,string marker)
    {
        var value=box.Text;
        if(value.Length==0 || value.Length>100000) return (box,start,length);
        int end=Math.Clamp(start+length,0,value.Length);
        int left=start==0 ? 0 : value.LastIndexOf('\n',Math.Min(value.Length,start)-1)+1;
        int right=value.IndexOf('\n',Math.Min(value.Length,Math.Max(start,end-1)));
        if(right<0)right=value.Length;
        var output=new StringBuilder();
        var spans=new List<TextStyleSpan>();
        int serial=1;
        void Append(string text,PdfTextStyle style)
        {
            if (text.Length==0) return;
            if (style!=box.Style)
            {
                if(spans.LastOrDefault() is { } prior && prior.Start+prior.Length==output.Length && prior.Style==style)
                    spans[^1]=prior with {Length=prior.Length+text.Length};
                else spans.Add(new(output.Length,text.Length,style));
            }
            output.Append(text);
        }
        // Track offsets in UTF-16 units just like TextStyleSpan and RichTextBox.
        // Don't rebuild the text style for every character of a long paragraph.
        var input=box.Formatting.OrderBy(s=>s.Start).ToArray();
        int span=0;
        void Copy(int a,int b)
        {
            while(a<b)
            {
                while(span<input.Length && input[span].Start+input[span].Length<=a) span++;
                var run=span<input.Length?input[span]:null;
                bool inside=run!=null && a>=run.Start;
                int limit=run==null?b:Math.Min(b,inside?run.Start+run.Length:run.Start);
                if(limit<=a) throw new InvalidDataException("文字格式范围无效。");
                Append(value[a..limit],inside?run!.Style:box.Style);
                a=limit;
            }
        }
        Copy(0,left);
        int firstContent=left,originalContent=left;
        for(int pos=left;pos<=right;)
        {
            var stop=value.IndexOf('\n',pos);
            if(stop<0 || stop>right)stop=right;
            int head=pos;
            while(head<stop && char.IsWhiteSpace(value[head]))head++;
            Copy(pos,head);
            int content=head;
            if(head<stop)
            {
                var row=value.AsSpan(head,stop-head);
                if(PdfParagraphs.ListStart(row))
                {
                    if("•▪●◦◆▶‣◇○-*–—+".Contains(value[head]))content++;
                    else
                    {
                        int split=row.IndexOfAny("、)）.");
                        if(split>=0)content+=split+1;
                    }
                    while(content<stop && value[content]==' ')content++;
                }
                var prefix=marker switch {"bullet"=>"• ","number"=>$"{serial++}. ",_=>""};
                Append(prefix,box.Style);
            }
            if(pos==left){firstContent=output.Length;originalContent=content;}
            Copy(content,stop);
            if(stop>=right)break;
            Copy(stop,stop+1);
            pos=stop+1;
        }
        var newEnd=output.Length;
        Copy(right,value.Length);
        if(output.Length>100000)throw new InvalidDataException("列表太长，请分段处理。");
        if(value==output.ToString())return (box,start,length);
        return (box with {Text=output.ToString(),Formatting=spans,SplitAt=0},
            length==0?Math.Clamp(start+firstContent-originalContent,firstContent,newEnd):left,length==0?0:newEnd-left);
    }

    internal static bool CanSplit(PdfTextBox box,int split) => box.Rotation==0 && split>0 && split<box.Text.Length &&
        !box.Text.AsSpan(0,split).Trim().IsEmpty && !box.Text.AsSpan(split).Trim().IsEmpty &&
        Array.BinarySearch(StringInfo.ParseCombiningCharacters(box.Text),split)>=0;

    internal static (PdfTextBox First,PdfTextBox Second) Split(PdfTextBox box, PdfEditFonts fonts)
    {
        int cut=box.SplitAt;
        if(!CanSplit(box,cut)) throw new InvalidDataException("请把光标放在两段文字之间。");
        PdfTextBox Piece(int start,int end)
        {
            var runs = box.Formatting.Where(s=>s.Start<end&&s.Start+s.Length>start).Select(s=>s with
            {
                Start=Math.Max(0,s.Start-start),Length=Math.Min(s.Start+s.Length,end)-Math.Max(s.Start,start)
            }).ToArray();
            return box with {Text=box.Text[start..end],Formatting=runs,SplitAt=0,Modified=true};
        }
        var first=Piece(0,box.Text[cut-1]=='\n'?cut-1:cut);
        var next=Piece(box.Text[cut-1]!='\n' && box.Text[cut]=='\n'?cut+1:cut,box.Text.Length);
        var layout=PdfTextLayout.Create(first,fonts);
        var height=Math.Max(first.Style.Size*1.16,layout.Height);
        first=first with {Height=Math.Ceiling(height*100)/100};
        var second=next with
        {
            Id=Guid.NewGuid().ToString("N"),Y=box.Y+first.Height+first.Style.Size*.15,
            Replaces=[],SourceFingerprint=null
        };
        var lower=PdfTextLayout.Create(second,fonts);
        second=second with {Height=Math.Max(second.Style.Size*1.16,Math.Ceiling(lower.Height*100)/100)};
        return (first,second);
    }

    internal static PdfEditBlock? JoinOwned(PdfEditBlock anchor, IReadOnlyList<PdfEditBlock> blocks, PdfStudioState studio)
    {
        if (anchor.TextBox is not {Rotation:0} box || !studio.Boxes.Any(b=>b.Id==box.Id) || anchor.JoinedIds!=null)
            return null;
        double em=box.Style.Size;
        var choices=blocks.Where(b=>b.Page==anchor.Page && b.Editable && b.TextBox is {Rotation:0} &&
            b.Id!=anchor.Id && b.TextBox.Locked==false && b.TextBox.GroupId==box.GroupId && studio.Boxes.Any(x=>x.Id==b.Id) &&
            Math.Abs(b.Bounds.Left-anchor.Bounds.Left)<=Math.Max(em,.06*box.Width) &&
            b.Bounds.Top>=anchor.Bounds.Bottom-em*.25 && b.Bounds.Top<=anchor.Bounds.Bottom+em*2)
            .OrderBy(b=>b.Bounds.Top).ToArray();
        if(choices.Length==0 || choices.Length>1 && choices[1].Bounds.Top<choices[0].Bounds.Bottom) return null;
        var other=choices[0];
        var tail=other.TextBox!;
        var frame=Rect.Union(anchor.Bounds,other.Bounds);
        if(box.Text.Length+tail.Text.Length>=100000 ||
            box.SourceFingerprint!=null && tail.SourceFingerprint!=null && box.SourceFingerprint!=tail.SourceFingerprint ||
            blocks.Any(b=>b.Page==anchor.Page && b.Id!=anchor.Id && b.Id!=other.Id &&
                b.Kind!=PdfBlockKind.Scan && !(b.Kind==PdfBlockKind.Picture && b.Bounds.Contains(frame)) &&
                b.Occupied.Any(a=>Rect.Intersect(a,frame) is {Width:>1,Height:>1})))return null;
        var spans=box.Formatting.ToList();
        var offset=box.Text.Length+1;
        int start=0;
        foreach(var span in tail.Formatting.OrderBy(s=>s.Start))
        {
            if(span.Start>start && tail.Style!=box.Style)
                spans.Add(new(offset+start,span.Start-start,tail.Style));
            if(span.Style!=box.Style)spans.Add(span with {Start=offset+span.Start});
            start=span.Start+span.Length;
        }
        if(start<tail.Text.Length && tail.Style!=box.Style)
            spans.Add(new(offset+start,tail.Text.Length-start,tail.Style));
        var combined=box with
        {
            Text=box.Text+"\n"+tail.Text,X=frame.Left,Y=frame.Top,Width=frame.Width,Height=frame.Height,
            Formatting=spans,Replaces=box.Replaces.Concat(tail.Replaces).Distinct().ToArray(),
            SourceFingerprint=box.SourceFingerprint??tail.SourceFingerprint
        };
        return anchor with
        {
            Bounds=frame,TextBox=combined,JoinedIds=new HashSet<string>{anchor.Id,other.Id},
            TextAreas=anchor.Occupied.Concat(other.Occupied).ToArray(),ConvertOnApply=true
        };
    }
}
