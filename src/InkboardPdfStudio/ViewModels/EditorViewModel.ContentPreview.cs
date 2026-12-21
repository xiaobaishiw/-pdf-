using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private sealed record PendingEdit(int Version, long Request, long Action, Models.PdfDocumentInfo Source,
        PdfStudioState State, Task<byte[]>? Previous, PdfEditBlock Target, PdfTextBox? Draft, Rect Bounds);
    private sealed record PreparedEdit(PdfStudioState State, byte[] Content);
    private PreparedEdit? _preparedContent;
    private string? _editWarning;

    internal async Task<System.Windows.Media.ImageSource?> RenderEditBackgroundAsync(PdfEditBlock target, CancellationToken token)
    {
        if (_editSource is not { EngineDocument: { } original } document || target.Page != CurrentPageNumber ||
            target != _editTarget || PageSpace(target.Page) is not { } space ||
            space.Size.Width * space.Size.Height > 6_000_000) return null;
        var state = _studio;
        var scale = Math.Min(1.65, GetPageRenderScale());
        var bytes = await Task.Run(() => PdfContentEditor.Backdrop(original.Content, state, target, token), token);
        token.ThrowIfCancellationRequested();
        var preview = document with
        {
            PageCount = 1,
            EngineDocument = new PdfEngineDocument(document.FilePath, document.Title, 1, bytes, [original.PageLayouts[target.Page - 1]])
        };
        return await _pageImageService.RenderPageAsync(preview, 1, scale, token);
    }

    public Task<bool> ApplyEditAsync() => ExecuteEditAsync(false);
    public Task<bool> DeleteEditAsync() => ExecuteEditAsync(true);

    private async Task<bool> ExecuteEditAsync(bool deleting)
    {
        if (_editTarget is null || IsApplyingEdit || _editSource?.EngineDocument == null) return false;
        if (!deleting && !_draftChanged) { ResetDraft(); return true; }
        if (!deleting && !HasReplacementText()) return false;
        if (deleting && !CanRemoveEdit) return false;
        var pending = CaptureEdit(_editTarget);
        IsApplyingEdit = true;
        try
        {
            var result = await PreflightAsync(pending, deleting, CancellationToken.None);
            if (result == null) return false;
            PublishEdit(result);
            return true;
        }
        catch (Exception ex)
        {
            if (pending.Version == _documentVersion) ReportEditError(ex);
            return false;
        }
        finally { if (pending.Version == _documentVersion) IsApplyingEdit = false; }
    }

    private PendingEdit CaptureEdit(PdfEditBlock target) => new(_documentVersion, _blockRequest, _editAction,
        _editSource!, _studio, _editedContent, target, _boxDraft, _draftBounds);

    private bool StillEditing(PendingEdit pending) =>
        IsPdfEditing && _documentVersion == pending.Version && CurrentPageNumber == pending.Target.Page &&
        pending.Request == _blockRequest && pending.Action == _editAction && ReferenceEquals(_editSource, pending.Source) &&
        ReferenceEquals(_studio, pending.State) && ReferenceEquals(_editedContent, pending.Previous) &&
        ReferenceEquals(_editTarget, pending.Target) && ReferenceEquals(_boxDraft, pending.Draft) && _draftBounds == pending.Bounds;

    private async Task<PreparedEdit?> PreflightAsync(PendingEdit pending, bool deleting, CancellationToken token)
    {
        // A history jump can restore a draft before the destination page
        // finishes analysis. Never omit its neighbours during preflight.
        await _blocksReady.WaitAsync(token);
        if (!StillEditing(pending) || !ReadyToWrite(pending.Target)) return null;
        if(deleting)DropPendingWork();
        var task=deleting?ComputeAsync(pending,true,_editBlocks,token):
            StartCheck(pending,false).Check!;
        try
        {
            var result=await task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return StillEditing(pending)?result:null;
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested && !StillEditing(pending))
        {
            return null;
        }
    }

    private bool ReadyToWrite(PdfEditBlock target)
    {
        if (_blocksReady.IsCompletedSuccessfully && (target.TextBox == null && target.Image == null ||
            _editBlocks.Any(b => b.Id == target.Id))) return true;
        Notice(_blocksReady.IsCompleted ? "页面定位已变化，请重新选择文字后再应用。"
            : "正在确认文字周围的内容，请稍后再应用。");
        return false;
    }

    private bool FlushEditDraft()
    {
        if (IsApplyingEdit) { Notice("正在检查文字和页面，请稍候"); return false; }
        if (!_draftChanged || _editTarget is null) return true;
        if (!HasReplacementText() || !ReadyToWrite(_editTarget)) return false;
        if (_editSource?.EngineDocument is not { } input) return false;
        try
        {
            var next = ReadyResult() ?? PrepareEdit(input, _studio, _editTarget, _boxDraft, _draftBounds, false, _editBlocks, _editedContent);
            PublishEdit(next);
            return true;
        }
        catch (Exception ex) { ReportEditError(ex); return false; }
    }

    private bool HasReplacementText()
    {
        if (_boxDraft == null || !string.IsNullOrWhiteSpace(_boxDraft.Text)) return true;
        _editWarning = _editTarget?.ScanChange is null
            ? "请输入替换文字。要移除整个文字块，请点“删除”。按 Esc 可恢复原文。"
            : "请输入替换文字，或按 Esc 保留原图。";
        Notice(_editWarning, 8500);
        return false;
    }

    private void ClearEditWarning()
    {
        if (_editWarning != null && _editWarning == RecognitionMessage) Notice("", 0);
        _editWarning = null;
    }

    private void ReportEditError(Exception error)
    {
        DebugLog.Write($"PDF content preflight failed ({error.GetType().Name}).");
        _editWarning = error is InvalidDataException ? error.Message : "本次编辑无法完整写入，已保留原版。请更换字体或使用独立文本框。";
        Notice(_editWarning, 8500);
    }

    private void PublishEdit(PreparedEdit prepared)
    {
        _preparedContent = prepared;
        string? action = null;
        if (_editTarget is { } target)
        {
            if (target.Image != null)
                action = target.ConvertOnApply && target.Image.Replacement!=null?target.Image.Replacement.Action:
                    _draftBounds.Size == target.Bounds.Size ? "移动 PDF 图片" : "调整 PDF 图片大小";
            else if (target.ScanChange == null && target.TextBox is { } original && _boxDraft is { } draft &&
                prepared.State.Boxes.Count >= _studio.Boxes.Count &&
                prepared.State.RemovedText.Count == _studio.RemovedText.Count)
                action = target.SourceLines.Count > 1 && original.Text != draft.Text ? "修改段落" : DescribeText(original, draft);
        }
        ResetDraft();
        CommitStudio(prepared.State, action);
        Notice("已应用修改 · Ctrl+Z 可撤销", 2400);
    }

    private static PreparedEdit PrepareEdit(PdfEngineDocument source, PdfStudioState state, PdfEditBlock target,
        PdfTextBox? draft, Rect bounds, bool deleting, IReadOnlyList<PdfEditBlock> blocks, Task<byte[]>? previousContent,
        CancellationToken token = default)
    {
        if (!target.Editable) throw new InvalidDataException(target.ReadOnlyReason);
        var page = target.Page;
        var space = source.PageLayouts[page - 1].Coordinates;
        var next = state;
        string? writtenBox = null;
        if (target.Image is { } picture)
        {
            if (deleting || !space.Bounds.Contains(bounds)) throw PdfContentProgram.Unsafe();
            if(target.ConvertOnApply && state.Marks.Where(m=>m.PageNumber==page).SelectMany(m=>m.Quads(space))
                .Any(q=>target.Bounds.IntersectsWith(q.Bounds) || bounds.IntersectsWith(q.Bounds)))
                throw new InvalidDataException("图片上有关联批注，请先处理批注，避免批注与图片错位。");
            CheckOverlap([bounds]);
            next = state with
            {
                ImagePlacements = [..state.ImagePlacements.Where(i => i.Page!=page || i.Operator!=picture.Operator),
                    picture with {Destination=bounds}]
            };
        }
        else if (draft is { } box)
        {
            var exists = state.Boxes.Any(b => b.Id == box.Id);
            var joined = exists && target.JoinedIds != null
                ? state.Boxes.Where(b=>b.PageNumber==page && b.Id!=box.Id && target.JoinedIds.Contains(b.Id)).ToArray()
                : [];
            if (box.Locked || joined.Any(b=>b.Locked))
                throw new InvalidDataException("此文本框已锁定，请先在多选工具栏解锁。");
            if ((box.SplitAt>0 || joined.Length>0) && state.Marks.Any(m=>m.PageNumber==page &&
                m.Quads(space).Any(q=>q.Bounds.IntersectsWith(target.Bounds))))
                throw new InvalidDataException("此框有文字批注，已保留原有区块。请先处理相关高亮或下划线。");
            var others = state.Boxes.Where(b => b.Id != box.Id && !joined.Contains(b)).ToArray();
            if (joined.Length>0)
                next=state with {DeletedBoxes=[..state.DeletedBoxes, ..joined.Select(b=>(page,b.Id))]};
            if (deleting)
            {
                next = next with { Boxes = others };
                if (exists)
                    next = next with { DeletedBoxes = [.. state.DeletedBoxes, (page, box.Id)] };
                if (box.Replaces.Count > 0)
                    next = next with { RemovedText = [.. next.RemovedText, new(page, box.SourceFingerprint!, box.Replaces)] };
            }
            else
            {
                if (target.TextBox is not null && !exists)
                    box = box with { Id = Guid.NewGuid().ToString("N") };
                var fonts=new PdfEditFonts();
                PdfTextBox? split=null;
                if (box.SplitAt>0)
                {
                    (box,split)=ParagraphActions.Split(box,fonts);
                    var lower=PdfTextLayout.Create(split,fonts);
                    lower.CheckPage(space,split);
                    CheckOverlap(lower.PaintedAreas);
                    others=[..others,split];
                }
                var layout = PdfTextLayout.Create(box, fonts);
                // An extracted native line's font descent can extend below the crop
                // even when the last visible glyph fits. Remove only unused padding.
                var available = space.Bounds.Bottom - box.Y;
                if (box.Rotation != 0)
                {
                    if (layout.Height > box.Height + .05)
                        box = box.Reframe(new(0, 0, box.Width, Math.Ceiling(layout.Height * 100) / 100));
                }
                else if (layout.Height > box.Height + .05 || box.Height > available)
                    box = box with { Height = Math.Min(available, Math.Max(box.Height, Math.Ceiling(layout.Height * 100) / 100)) };
                layout.CheckPage(space, box);
                bounds = box.Bounds;
                CheckOverlap(layout.PaintedAreas);
                writtenBox = box.Id;
                next = next with { Boxes = [.. others, box with { Modified = true }] };
            }
            // Explicit deletion uses exactly the verified image strips and hidden
            // operators used by replacement. Empty input alone never deletes.
            if (target.ScanPatches.Count > 0)
                next = next with { ScanChanges = [.. state.ScanChanges, .. target.ScanPatches] };
        }
        else throw PdfContentProgram.Unsafe();
        var output = PdfContentEditor.Apply(source.Content, next, token);
        token.ThrowIfCancellationRequested();
        if (state.Marks.Any(m => m.PageNumber == page && m.PictureId == null))
            next = PdfTextAnchors.Reposition(next, space, target, bounds, deleting, writtenBox,
                previousContent?.WaitAsync(token).GetAwaiter().GetResult() ?? source.Content, output);
        return new(next, output);

        void CheckOverlap(IReadOnlyList<Rect> painted) => CheckEditOverlap(target,painted,state,blocks,page);
    }

    private static void CheckEditOverlap(PdfEditBlock target, IReadOnlyList<Rect> painted, PdfStudioState state,
        IReadOnlyList<PdfEditBlock> blocks, int page, bool strict = false)
    {
        PdfScanTextEditor.CheckGuardedInk(target.ScanPatches.Concat(state.ScanChanges.Where(c => c.Page == page)), painted);
        if (target.ScanChange?.Fragment is { } fragment)
        {
            foreach (var neighbour in fragment.ProtectedInk)
            foreach (var area in painted)
            {
                var overlap = Rect.Intersect(neighbour, area);
                if (!overlap.IsEmpty && overlap.Width > .45 && overlap.Height > .45)
                    throw new InvalidDataException("新文字会盖住同一行的邻字。请缩小字号、移动文本框，或改用整行编辑。");
            }
        }
        var envelope = painted.Aggregate(Rect.Empty, Rect.Union);
        foreach (var other in blocks.Where(b => !target.Includes(b) && b.Kind is PdfBlockKind.Picture or PdfBlockKind.Text or PdfBlockKind.Recognized))
        {
            // A line already placed on a fixed image is allowed to move on
            // the same background. Neighbouring OCR words are checked below.
            if (other is { Kind: PdfBlockKind.Picture, Editable: false } &&
                target is { Kind: PdfBlockKind.Text, TextBox: not null } &&
                other.Bounds.Contains(Center(target.Bounds))) continue;
            if (target.Image is { } moving && other.Kind == PdfBlockKind.Recognized && moving.Destination.Contains(Center(other.Bounds))) continue;
            if (target.ScanPatches.Any(p => other.Image?.Operator == p.Operator ||
                other.Kind == PdfBlockKind.Recognized && (p.ReadingStrip != null
                    ? target.SourceLines.Any(l => SameScanLine(other.SourceLines.FirstOrDefault(), l))
                    : p.Includes(Center(other.Bounds))))) continue;
            foreach (var occupied in other.Occupied)
            {
                if (!envelope.IntersectsWith(occupied)) continue;
                foreach (var area in painted)
                {
                    var overlap = Rect.Intersect(area, occupied);
                    if (overlap.IsEmpty || overlap.Width < .8 || overlap.Height < .8) continue;
                    if (!strict && target.TextBox != null && target.Occupied.Any(previous => previous.Contains(overlap))) continue;
                    throw new InvalidDataException("调整后将遮住相邻内容。请换一个位置、增加行宽或减小字号。");
                }
            }
        }
    }

    partial void StudioBoxesChanged(PdfStudioState previous)
    {
        if (_editSource?.EngineDocument == null) return;
        var pages = PdfContentEditor.ChangedPages(_studio).Concat(PdfContentEditor.ChangedPages(previous)).Distinct().ToArray();
        UpdateRecognitionGeometry(previous, _studio, _recognizedPages, _editedScanLines, _pictureText);
        InvalidateTextIndex();
        if (_activeRange is not null) ClearTextRange();
        if (_seekingHistory) _historyPreviewPages.UnionWith(pages);
        else RefreshEditedContent(pages);
        if (IsPdfEditing) RequestEditBlocks();
    }

    private void RefreshEditedContent(int[] pages)
    {
        DiscardSavePreparation();
        if (_editSource?.EngineDocument is not { } input) return;
        var state = _studio;
        var bytes = _preparedContent is { } prepared && ReferenceEquals(prepared.State, state)
            ? prepared.Content : ReusableContent(input,state);
        var content = bytes!=null?Task.FromResult(bytes):Task.Run(() => PdfContentEditor.Apply(input.Content, state));
        if(bytes!=null)RememberRendered(input,state,bytes);
        _preparedContent = null;
        _editedContent = content;
        ContentPreview = ApplyPreviewAsync(content, pages, ++_previewRequest);
    }

    // Session-only undo data. A change spanning several tiles has one page
    // region and therefore just one set of original OCR atoms to restore.
    private sealed record ScanLineDelta(TextLine[] Before, TextLine[] Remaining);
    private readonly Dictionary<(int Page, Rect Region), ScanLineDelta> _editedScanLines = [];

    // A recovery preview applies the identical projection to isolated copies.
    // Its pending changes must never mutate the live OCR or the undo log.
    private static void UpdateRecognitionGeometry(PdfStudioState previous, PdfStudioState state,
        Dictionary<int, RecognizedPage> pages, Dictionary<(int Page, Rect Region), ScanLineDelta> history,
        Dictionary<(int Page, int Op, Guid Version), ImageTextState> pictures)
    {
        foreach (var item in previous.ImagePlacements.Concat(state.ImagePlacements)
            .DistinctBy(i => (i.Page, i.Operator)))
        {
            if (!pages.TryGetValue(item.Page, out var entry)) continue;
            Rect Position(PdfStudioState s) => s.ImagePlacements
                .FirstOrDefault(i => i.Page == item.Page && i.Operator == item.Operator)?.Destination ?? item.Original;
            var from = Position(previous);
            var to = Position(state);
            if (ChangePictureText(previous, state, item, from, to, pages, pictures) || from == to) continue;
            var moved = entry.Lines.Select(line => from.Contains(Center(line.Bounds))
                ? line.Map(p => PdfTextAnchors.Map(from, to, p)) : line);
            pages[item.Page] = entry with
            {
                Lines = PageTextIndex.Ordered(moved),
                CoveredAreas = entry.CoveredAreas.Where(r => !r.IntersectsWith(from) && !r.IntersectsWith(to)).ToArray()
            };
        }
        foreach (var p in previous.ScanChanges.Concat(state.ScanChanges).Select(c => c.Page).Distinct())
        {
            if (!pages.TryGetValue(p, out var prior)) continue;
            var from = previous.ScanChanges.Where(c => c.Page == p).Select(c => c.Region).ToHashSet();
            var to = state.ScanChanges.Where(c => c.Page == p).Select(c => c.Region).ToHashSet();
            if (from.SetEquals(to)) continue;
            // Undo restores these exact (possibly corrected) atoms before the
            // earlier correction can be undone. A fresh OCR pass still invalidates it.
            var lines = prior.Lines.ToList();
            var known = true;
            foreach (var area in from.Except(to))
            {
                if (history.Remove((p, area), out var restored))
                {
                    foreach (var part in restored.Remaining) lines.Remove(part);
                    lines.AddRange(restored.Before);
                }
                else known = false;
            }
            foreach (var area in to.Except(from))
            {
                var change = state.ScanChanges.First(c => c.Page == p && c.Region == area);
                if (change.Fragment is { } fragment && fragment.Source.HasOcr)
                {
                    var original = lines.Find(line => SameScanLine(line, fragment.Source));
                    if (original is null) { known = false; continue; }
                    var remaining = fragment.Remaining();
                    history[(p, area)] = new([original], remaining);
                    lines.Remove(original);
                    lines.AddRange(remaining);
                }
                else
                {
                    history[(p, area)] = new(lines.Where(l => change.Includes(Center(l.Bounds))).ToArray(), []);
                    lines.RemoveAll(l => change.Includes(Center(l.Bounds)));
                }
            }
            // The replaced image text is now native and all other pixels
            // still have their original coverage, including partial scans.
            pages[p] = prior with
            {
                Lines = PageTextIndex.Ordered(lines),
                IsWholePage = known && prior.IsWholePage,
                CoveredAreas = known ? prior.CoveredAreas : []
            };
        }
    }

    private async Task ApplyPreviewAsync(Task<byte[]> work, int[] affected, long request)
    {
        try
        {
            var content = await work;
            if (request != _previewRequest || _editSource?.EngineDocument is not { } original || _currentDocument is not { } document) return;
            CancelContinuousPagesRefresh();
            CancelCurrentPageRefresh();
            CancelThumbnailRefresh();
            _pageImageCache.Invalidate(affected);
            if (_textSelectionService is PdfTextSelectionService native) native.Invalidate(document.EngineDocument);
            var layouts = original.PageLayouts.ToArray();
            var newText = _studio.Boxes.Select(b => b.PageNumber).ToHashSet();
            foreach (var n in affected)
            {
                if (n < 1 || n > layouts.Length) continue;
                var has = layouts[n - 1].HasNativeText || newText.Contains(n);
                layouts[n - 1] = layouts[n - 1] with { HasNativeText = has };
                SetPageNativeTextState(n, has);
                _renderedContinuousPages.Remove(n);
                var item = n <= ContinuousPages.Count ? ContinuousPages[n - 1] : null;
                if (item != null) { item.HasNativeText = has; item.PageImage = null; item.RenderedScale = null; }
                if (Thumbnails.Count >= n) Thumbnails[n - 1].PreviewImage = null;
            }
            _currentDocument = document with
            {
                EngineDocument = new PdfEngineDocument(document.FilePath, document.Title, document.PageCount, content, layouts)
            };
            InvalidateTextIndex();
            if (CurrentPageNumber > 0)
            {
                StartCurrentPageRefresh(CurrentPageNumber);
                if (IsContinuousPageMode) RefreshContinuousPagesAroundCurrent();
                StartThumbnailRefresh(_currentDocument);
            }
            NotifyTextSurface();
            QueueSavePreparation(content.Length);
        }
        catch (Exception ex) { if (request == _previewRequest) ReportEditError(ex); }
    }
}
