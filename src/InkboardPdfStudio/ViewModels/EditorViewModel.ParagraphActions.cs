using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private bool AllowSmallerType(PdfTextBox source, PdfTextBox fitted, double minimum)
    {
        minimum=minimum is >=1 and <=72?minimum:8;
        static double Smallest(PdfTextBox box) => Math.Min(box.Style.Size,
            box.Formatting.Select(s=>s.Style.Size).DefaultIfEmpty(box.Style.Size).Min());
        var limit=Math.Min(minimum,Smallest(source));
        if(Smallest(fitted)+.001>=limit)return true;
        Notice($"适应原框后最小仅 {Smallest(fitted):0.##} 磅，已保留当前字号。可加宽、换行，或在「段落」里调整 {limit:0.##} 磅下限。",6600);
        return false;
    }

    internal bool ArrangeParagraph(string action)
    {
        if(IsApplyingEdit || _transformStart!=null || _boxDraft is not { } draft || _editTarget is not { } target)
            return false;
        var before=CaptureDraft();
        var next=draft;
        var style=draft.ParagraphStyle;
        var start=InitialCharacter;
        var length=InitialLength;
        var manual=_manualLineWidth;
        string? message=null;
        try
        {
            switch(action)
            {
                case "Left": case "Center": case "Right": case "Justify":
                    style=style with {Alignment=Enum.Parse<PdfParagraphAlignment>(action)};
                    manual=true;
                    break;
                case "indent": style=style with {FirstLineEm=style.FirstLineEm>=2?0:style.FirstLineEm+1};break;
                case "before": style=style with {Before=style.Before>=12?0:style.Before+3};break;
                case "after": style=style with {After=style.After>=12?0:style.After+3};break;
                case "reset": style=PdfParagraphStyle.Default;manual=false;break;
                case "bullet":case "number":case "unlist":
                    (next,start,length)=ParagraphActions.List(draft,start,length,action);
                    if (next==draft) { Notice("请把光标放在要更改的非空段落内。");return false; }
                    manual=true;
                    break;
                case "wrap":
                    style=style with {Wrap=true};
                    manual=true;
                    if(target.TextBox is { } original && !_manualLineWidth)
                        next=draft.Reframe(new(0,0,original.Width,draft.Height));
                    message="按框宽自动换行。可拖动左右边框调整行宽。";
                    break;
                case "expand":
                    style=style with {Wrap=false};
                    manual=false;
                    if (PageSpace(draft.PageNumber) is not { } page || string.IsNullOrWhiteSpace(draft.Text))return false;
                    var available=draft.Rotation==0?page.Size.Width-draft.X:AvailableLineWidth(draft,page);
                    var natural=PdfTextLayout.Create(draft with {Width=10_000_000,
                        Paragraph=style with { Alignment=PdfParagraphAlignment.Left }},new PdfEditFonts());
                    if (draft.Rotation==0)
                    {
                        foreach(var b in _editBlocks.Where(b=>!target.Includes(b) && b.Page==target.Page && b.Kind!=PdfBlockKind.Scan))
                        foreach(var area in b.Occupied)
                            if(area.Left>=draft.Bounds.Right-.1 && area.Top<draft.Y+Math.Max(draft.Height,natural.Height) &&
                                area.Bottom>draft.Y)available=Math.Min(available,Math.Max(0,area.Left-draft.X-.5));
                    }
                    var width=Math.Max(draft.Width,Math.Min(available,natural.Width+.5));
                    next=draft.Reframe(new(0,0,width,draft.Height));
                    message=width+.05<natural.Width?"已扩至可用宽度，其余文字换行。":"已按文字宽度扩展，字号保持不变。";
                    break;
                case "split":
                    if(draft.SplitAt!=0){next=draft with {SplitAt=0};message="已取消拆分。";break;}
                    if(!ParagraphActions.CanSplit(draft,start) || length!=0 || target.SourceClip!=null)
                    {
                        Notice("请先在水平文本框中单击两段文字的分界处。表格内的文字保持原框。",5800);return false;
                    }
                    next=draft with {SplitAt=start};
                    message="应用后会在光标处拆为上下两个文本框。可先点「对照」查看。";
                    break;
                case "join":
                    if (_draftChanged || ParagraphActions.JoinOwned(target,_editBlocks,_studio) is not {TextBox:{ } merged} joined)
                    {
                        Notice("请先应用当前修改。可合并同栏相邻的两个独立文本框，原生正文请跨行选中后编辑。",6000);
                        return false;
                    }
                    target=joined;
                    next=merged;
                    manual=true;
                    message="已合并到当前框。可继续重排，应用后成为一个文本框。";
                    break;
                default:return false;
            }
            if(!style.IsValid || style.FirstLineEm*draft.Style.Size>Math.Max(0,next.Width-next.Style.Size*.65))
            {
                Notice("当前框太窄，请先加宽或减小缩进。");return false;
            }
            next=next with {Paragraph=style==PdfParagraphStyle.Default?null:style};
            if (next==draft && target==_editTarget && manual==_manualLineWidth) return false;
            if (!string.IsNullOrWhiteSpace(next.Text) && next.Text.Length<=5000 &&
                next.SplitAt==0 && next.Rotation==0 && PageSpace(next.PageNumber) is { } bounds)
            {
                var needed=PdfTextLayout.Create(next,new PdfEditFonts()).Height;
                if (needed>next.Height && needed+next.Y<=bounds.Size.Height)
                    next=next with {Height=Math.Ceiling(needed*100)/100};
            }
            RestoreDraft(before with {Target=target,Box=next,Bounds=next.Bounds,Start=start,Length=length,ManualWidth=manual});
            RecordDraftStep(before);
            if(message!=null) Notice(message,5300);
            return true;
        }
        catch(Exception ex)
        {
            Notice(ex is InvalidDataException?ex.Message:"当前排版无法调整，请检查行宽。");
            return false;
        }
    }
}
