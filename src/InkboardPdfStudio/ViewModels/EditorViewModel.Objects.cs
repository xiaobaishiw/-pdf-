using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Services;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private bool _arranging;
    private IReadOnlyList<PdfEditBlock> _picked = [];
    private PdfTextBox[] _copiedBoxes = [];
    public bool ObjectMode => _arranging && IsPdfEditing;
    public bool ShowObjects => IsPdfEditing && !HasEditTarget && !IsPlacingText;
    public bool CanPlaceCopies => ObjectMode && _copiedBoxes.Length>0 && !IsApplyingEdit;
    public bool HasPickedObjects => _picked.Count>0 && ObjectMode && !IsApplyingEdit;
    public bool CanAlignObjects => _picked.Count>=2 && HasPickedObjects;
    public bool CanDistributeObjects => _picked.Count>=3 && HasPickedObjects;
    public bool CanEditObjects => HasPickedObjects && !_picked.Any(b=>b.TextBox?.Locked==true);
    public bool PickedTextOnly => CanEditObjects && _picked.All(b=>b.TextBox!=null);
    private bool AllOwned => _picked.All(b=>_studio.Boxes.Any(x=>x.Id==b.Id && x.PageNumber==b.Page));
    public bool CanGroupObjects => PickedTextOnly && _picked.Count>1 && AllOwned && (_picked[0].TextBox!.GroupId==null ||
        _picked.Any(b=>b.TextBox?.GroupId!=_picked[0].TextBox!.GroupId));
    public bool CanSplitGroup => PickedTextOnly && _picked.Any(b=>b.TextBox?.GroupId!=null);
    public bool CanLockObjects => HasPickedObjects && AllOwned && _picked.All(b=>b.TextBox!=null);
    public string ObjectToggleTitle => ObjectMode?"退出多选":"多选";
    public string ObjectLockTitle => _picked.Any(b=>b.TextBox?.Locked==true)?"解锁":"锁定";
    public string PickedLabel => _picked.Count==0?"框选或点选":$"已选 {_picked.Count} 项";
    internal IReadOnlyList<PdfEditBlock> Picked => _picked;

    private void RefreshObjectUI()
    {
        foreach (var name in new[]{nameof(ObjectMode),nameof(ShowObjects),nameof(ObjectToggleTitle),
            nameof(ObjectLockTitle),nameof(PickedLabel),nameof(CanLockObjects),nameof(CanPlaceCopies),
            nameof(HasPickedObjects),nameof(CanEditObjects),nameof(PickedTextOnly),nameof(CanGroupObjects),
            nameof(CanSplitGroup),nameof(CanAlignObjects),nameof(CanDistributeObjects),
            nameof(CanReadEditPage),nameof(EditInstruction)}) RaisePropertyChanged(name);
    }

    private void ClearPicked(bool exit=false)
    {
        if(exit) _arranging=false;
        _picked=[];
        RefreshObjectUI();
        EditSurfaceChanged?.Invoke(this,EventArgs.Empty);
    }

    internal bool ToggleObjects()
    {
        if(!IsPdfEditing || IsApplyingEdit || HasDraftChanges || _transformStart!=null) return false;
        if(ObjectMode) {ClearPicked(true);return true;}
        if(HasEditTarget || IsPlacingText)ResetDraft();
        _arranging=true;
        ClearPicked();
        return true;
    }

    internal static bool CanPickObject(PdfEditBlock block)=> block.Editable &&
        (block.Kind==PdfBlockKind.Text && block.TextBox!=null || block.Kind==PdfBlockKind.Picture && block.Image!=null);

    internal void PickObjects(IEnumerable<PdfEditBlock> hit,bool toggle=false)
    {
        if(!ObjectMode || IsApplyingEdit || HasEditTarget || IsPlacingText)return;
        var membership=_editBlocks.ToDictionary(b=>b.Id);
        var chosen=hit.Where(b=>membership.TryGetValue(b.Id,out var actual) && ReferenceEquals(b,actual)).ToArray();
        var selected=chosen.Where(CanPickObject).ToArray();
        if(selected.Length==0 && chosen.Length>0)
        {
            Notice(chosen.Any(b=>b.IsRecognition)?"扫描文字需先单独原位编辑或转为文本框，确认后可多选。":
                "此处不是可以单独移动的对象。",4600);return;
        }
        var groups=selected.Select(b=>b.TextBox?.GroupId).OfType<string>().ToHashSet();
        var ids=selected.Select(b=>b.Id).ToHashSet();
        var keep=toggle?_picked.Select(b=>b.Id).ToHashSet():[];
        foreach (var b in _editBlocks)
        {
            if(!CanPickObject(b) || !ids.Contains(b.Id) &&
                !(b.TextBox?.GroupId is { } group && groups.Contains(group)))continue;
            if(!keep.Add(b.Id))keep.Remove(b.Id);
        }
        if(keep.Count>100){Notice("一次最多调整 100 个对象，请分批选择。");return;}
        _picked=_editBlocks.Where(b=>keep.Contains(b.Id)).ToArray();
        RefreshObjectUI();
        EditSurfaceChanged?.Invoke(this,EventArgs.Empty);
    }

    internal bool CopyObjects()
    {
        if(!PickedTextOnly)return false;
        // This clipboard stays inside this editor. Never carry source operator
        // IDs, locks or group IDs to a different page.
        _copiedBoxes=_picked.Select(b=>b.TextBox! with
        {
            Replaces=[], SourceFingerprint=null, Modified=true, Locked=false, GroupId=null, SplitAt=0
        }).ToArray();
        Notice($"已复制 {_copiedBoxes.Length} 个文本框，可在本文档其他页粘贴。",2700);
        RefreshObjectUI();
        return true;
    }

    internal async Task<bool> ArrangeObjectsAsync(string command,Vector move=default,Point? at=null)
    {
        if(!ObjectMode || IsApplyingEdit || IsSaving || IsPageOperationInProgress || IsOcrBusy ||
            HasEditTarget || !_blocksReady.IsCompletedSuccessfully || _editSource?.EngineDocument is not { } document)
            return false;
        if(command=="copy")return CopyObjects();
        if(command=="paste" ? !CanPlaceCopies : !HasPickedObjects)return false;
        if(command=="lock" && !CanLockObjects || command=="group" && !CanGroupObjects ||
            command=="ungroup" && !CanSplitGroup || command is "delete" or "duplicate" && !PickedTextOnly ||
            command=="unlock" && !CanLockObjects)return false;
        if(command=="lock" && !CanEditObjects)command="unlock";
        if(command is not ("unlock" or "paste") && !CanEditObjects)
        {
            Notice("已锁定，请在多选工具栏点「解锁」。");return false;
        }
        var state=_studio;
        var selection=_picked;
        var page=CurrentPageNumber;
        var blocks=_editBlocks;
        var request=_blockRequest;
        var version=_documentVersion;
        var copies=_copiedBoxes;
        var verb=command switch
        {
            "lock"=>"锁定文本框","unlock"=>"解锁文本框","move"=>"移动对象","group"=>"组合文本框",
            "ungroup"=>"取消组合","paste"=>"粘贴文本框","duplicate"=>"创建副本","delete"=>"删除文本框",
            "distributeX" or "distributeY"=>"等距分布",_=>"对齐对象"
        };
        IsApplyingEdit=true;
        try
        {
            var work=await Task.Run(()=>PrepareArrangement(document,state,page,selection,blocks,copies,command,move,at));
            if(work==null || version!=_documentVersion || request!=_blockRequest || CurrentPageNumber!=page ||
                !ObjectMode || !ReferenceEquals(_studio,state) || !ReferenceEquals(selection,_picked))return false;
            _preparedContent=work.Edit;
            CommitStudio(work.Edit.State,$"{verb} · {work.Count} 项");
            await _blocksReady;
            if(version!=_documentVersion || !ReferenceEquals(_studio,work.Edit.State))return true;
            if(ObjectMode && CurrentPageNumber==page)
            {
                _picked=_editBlocks.Where(b=>CanPickObject(b) && (b.Image is { } image
                    ? work.Images.Contains(image.Operator):work.Text.Contains(b.Id))).ToArray();
                RefreshObjectUI();
                EditSurfaceChanged?.Invoke(this,EventArgs.Empty);
            }
            Notice($"已{verb} · Ctrl+Z 整组撤销",2400);
            return true;
        }
        catch(Exception ex){ if(version==_documentVersion)ReportEditError(ex);return false; }
        finally{if(version==_documentVersion)IsApplyingEdit=false;}
    }

    private sealed record Arrangement(PreparedEdit Edit, HashSet<string> Text,HashSet<int> Images,int Count);

    private static Arrangement? PrepareArrangement(PdfEngineDocument document,PdfStudioState state,int page,
        IReadOnlyList<PdfEditBlock> selected,IReadOnlyList<PdfEditBlock> blocks,PdfTextBox[] copies,string command,
        Vector offset,Point? at)
    {
        bool copying=command is "duplicate" or "paste", deleting=command=="delete";
        bool metadata=command is "group" or "ungroup" or "lock" or "unlock";
        var space=document.PageLayouts[page-1].Coordinates;
        var items=command=="paste"?copies.Select((b,i)=>new PdfEditBlock("temporary-"+i,page,b.Bounds,
            PdfBlockKind.Text,b with {PageNumber=page})).ToArray():selected.ToArray();
        if(items.Length is <1 or >100 || items.Any(b=>b.Page!=page || !CanPickObject(b) ||
            b.TextBox?.Locked==true && command!="unlock"))throw PdfContentProgram.Unsafe();
        if(copying) offset=ObjectArrangement.FreeSpace(items,blocks,space.Bounds,at);
        if(!double.IsFinite(offset.X+offset.Y))throw PdfContentProgram.Unsafe();
        var dest=metadata||deleting?items.Select(i=>i.Bounds).ToArray():
            ObjectArrangement.Positions(items,copying?"move":command,offset);
        if(!metadata && !deleting && !copying && !items.Where((b,i)=>b.Bounds!=dest[i]).Any())return null;
        var ids=items.Select(b=>b.Id).ToHashSet();
        var selectedIds=new HashSet<string>();
        var imageIds=new HashSet<int>();
        var boxes=state.Boxes.ToList();
        var images=state.ImagePlacements.ToList();
        var removed=state.RemovedText.ToList();
        var deleted=state.DeletedBoxes.ToList();
        var occupied=blocks.Where(b=>copying || !ids.Contains(b.Id)).ToList();
        if(!copying && !metadata && !deleting)
            occupied.AddRange(items.Where((b,i)=>b.Bounds==dest[i]));
        var owned=state.Boxes.Where(b=>b.PageNumber==page).Select(b=>b.Id).ToHashSet();
        var fonts=new PdfEditFonts();
        var group=Guid.NewGuid().ToString("N");
        var marks=state.Marks.Where(m=>m.PageNumber==page).SelectMany(m=>m.Quads(space)).Select(q=>q.Bounds).ToArray();
        IReadOnlyList<Rect> guarded=[];
        if(!metadata && !deleting)
        {
            using var pdf=new PdfDocument(PdfReaders.Open(document.Content));
            guarded=PdfPageAnalysis.Read(pdf.GetPage(page),default).ProtectedAreas.ToArray();
        }
        for(int i=0;i<items.Length;i++)
        {
            var item=items[i];
            var frame=dest[i];
            if(!metadata && marks.Any(m=>m.IntersectsWith(frame) || !copying && m.IntersectsWith(item.Bounds)))
                throw new InvalidDataException("选中区域有关联批注，请单独调整此对象。");
            if(!copying && !deleting && !metadata && item.Bounds==frame)
            {
                if(item.Image is { } still)imageIds.Add(still.Operator);
                else selectedIds.Add(item.Id);
                continue;
            }
            if(!deleting && !space.Bounds.Contains(frame))throw new InvalidDataException("有对象超出页面，请缩短移动距离。");
            if(item.Image is { } picture)
            {
                if(copying || deleting || metadata)throw PdfContentProgram.Unsafe();
                images.RemoveAll(a=>a.Page==page && a.Operator==picture.Operator);
                images.Add(picture with {Destination=frame});
                imageIds.Add(picture.Operator);
                Check([frame]);
                occupied.Add(item with {Bounds=frame});
                continue;
            }
            var box=item.TextBox!;
            bool existing=owned.Contains(box.Id) && !copying;
            if(existing)boxes.RemoveAll(b=>b.Id==box.Id);
            if(deleting)
            {
                if(existing)deleted.Add((page,box.Id));
                if(box.Replaces.Count>0)
                    removed.Add(new(page,box.SourceFingerprint!,box.Replaces));
                continue;
            }
            if(metadata && !existing)
                throw new InvalidDataException("先将原生文字转为独立文本框并应用，再组合或锁定。");
            if(!copying && !metadata && item.SourceClip is { } clip && !clip.Contains(frame))
                throw new InvalidDataException("所选内容位于表格或裁剪区内，请单独调整。");
            var changed=box with
            {
                Id=existing?box.Id:Guid.NewGuid().ToString("N"), X=frame.Left,Y=frame.Top,
                GroupId=copying || command=="ungroup" ? null : command=="group"?group:box.GroupId,
                Locked=command=="lock", Modified=!metadata || box.Modified,
                SourceFingerprint=copying?null:box.SourceFingerprint, Replaces=copying?[]:box.Replaces
            };
            selectedIds.Add(changed.Id);
            boxes.Add(changed);
            if(metadata)continue;
            var layout=PdfTextLayout.Create(changed,fonts);
            layout.CheckPage(space,changed);
            Check(layout.PaintedAreas);
            occupied.Add(new(changed.Id,page,changed.Bounds,PdfBlockKind.Text,changed){TextAreas=layout.PaintedAreas});

            void Check(IReadOnlyList<Rect> ink)
            {
                var target=copying ? new PdfEditBlock("new",page,frame,PdfBlockKind.Text,null):item;
                CheckEditOverlap(target,ink,state,occupied,page,strict:true);
                if(guarded.Any(area=>ink.Any(r=>Rect.Intersect(area,r) is {Width:>.6, Height:>.6})))
                    throw new InvalidDataException("新位置与受保护的图形重叠，请移到留白处。");
            }
        }
        var next=state with {Boxes=boxes,ImagePlacements=images,RemovedText=removed,DeletedBoxes=deleted};
        return new(new(next,PdfContentEditor.Apply(document.Content,next)),selectedIds,imageIds,items.Length);
    }
}
