using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    public bool PictureDraft => _editTarget?.Image!=null;
    private sealed record ImageTextState(Rect Frame,TextLine[] Lines,bool Complete);
    private readonly Dictionary<(int Page,int Op,Guid Version),ImageTextState> _pictureText = [];

    internal async Task<bool> ChangePictureAsync(string command,Rect? crop=null,string? path=null)
    {
        if(!IsPdfEditing || IsApplyingEdit || IsSaving || _editSource?.EngineDocument is not { } source ||
            _transformStart!=null || _editTarget is not {Image:{ } image} target || !target.Editable ||
            image.Page!=CurrentPageNumber)return false;
        var before=CaptureDraft();
        var version=_documentVersion;
        var frame=_draftBounds;
        IsApplyingEdit=true;
        try
        {
            var result=await Task.Run(()=>PdfScanTextEditor.PreparePicture(source.Content,image,frame,command,crop,path));
            if(version!=_documentVersion || !ReferenceEquals(target,_editTarget) || frame!=_draftBounds)return false;
            var draft=target with {Image=image with {Replacement=result.Pixels},ConvertOnApply=true};
            RestoreDraft(before with {Target=draft,Bounds=result.Bounds});
            RecordDraftStep(before);
            Notice($"{result.Pixels.Action}预览 · 应用后可重新识别图片内的文字",3200);
            return true;
        }
        catch(Exception error)
        {
            if(version==_documentVersion)
                Notice(error is InvalidDataException?error.Message:"当前图片无法安全处理，已保留原图。",5900);
            return false;
        }
        finally{if(version==_documentVersion)IsApplyingEdit=false;}
    }

    // Forget OCR under replaced pixels. Restore the corresponding corrections
    // on undo, and never transplant the previous words to a different image.
    private static bool ChangePictureText(PdfStudioState previous, PdfStudioState next, NativeImagePlacement item,
        Rect from, Rect to, Dictionary<int, RecognizedPage> pages,
        Dictionary<(int Page, int Op, Guid Version), ImageTextState> pictures)
    {
        Guid Key(PdfStudioState state)=>state.ImagePlacements
            .FirstOrDefault(i=>i.Page==item.Page && i.Operator==item.Operator)?.Replacement?.Identity??Guid.Empty;
        var old=Key(previous);
        var current=Key(next);
        if(old==current || !pages.TryGetValue(item.Page,out var page))return false;
        var inside=page.Lines.Where(l=>from.Contains(Center(l.Bounds))).ToArray();
        pictures[(item.Page,item.Operator,old)]=new(from,inside,page.IsWholePage);
        var lines=page.Lines.Except(inside).ToList();
        bool complete=false;
        if(pictures.TryGetValue((item.Page,item.Operator,current),out var prior))
        {
            lines.AddRange(prior.Lines.Select(l=>prior.Frame==to?l:l.Map(p=>PdfTextAnchors.Map(prior.Frame,to,p))));
            complete=prior.Complete && !next.ImagePlacements.Any(i=>i.Page==item.Page && i.Operator!=item.Operator && i.Replacement!=null);
        }
        pages[item.Page]=page with {Lines=PageTextIndex.Ordered(lines),
            CoveredAreas=page.CoveredAreas.Where(r=>!r.IntersectsWith(from) && !r.IntersectsWith(to)).ToArray(),
            IsWholePage=complete};
        return true;
    }
}
