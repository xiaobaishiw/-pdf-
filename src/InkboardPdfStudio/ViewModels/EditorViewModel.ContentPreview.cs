using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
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
        if (_editTarget is null || IsApplyingEdit || _editSource?.EngineDocument is not { } input) return false;
        if (!deleting && !_draftChanged) { ResetDraft(); return true; }
        if (!deleting && !HasReplacementText()) return false;
        if (deleting && !CanRemoveEdit) return false;
        var version = _documentVersion;
        var current = _studio;
        var previousContent = _editedContent;
        var draft = _boxDraft;
        var target = _editTarget;
        var bounds = _draftBounds;
        var blocks = _editBlocks;
        IsApplyingEdit = true;
        try
        {
            var next = await Task.Run(() => PrepareEdit(input, current, target, draft, bounds, deleting, blocks, previousContent));
            if (_documentVersion != version || !ReferenceEquals(current, _studio) || _editTarget != target) return false;
            PublishEdit(next);
            return true;
        }
        catch (Exception ex)
        {
            if (version == _documentVersion) ReportEditError(ex);
            return false;
        }
        finally { if (version == _documentVersion) IsApplyingEdit = false; }
    }

    private bool FlushEditDraft()
    {
        if (IsApplyingEdit) { Notice("正在检查文字和页面，请稍候"); return false; }
        if (!_draftChanged || _editTarget is null) return true;
        if (!HasReplacementText()) return false;
        if (_editSource?.EngineDocument is not { } input) return false;
        try
        {
            var next = PrepareEdit(input, _studio, _editTarget, _boxDraft, _draftBounds, false, _editBlocks, _editedContent);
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
        ResetDraft();
        CommitStudio(prepared.State);
        Notice("已应用修改 · Ctrl+Z 可撤销", 2400);
    }

    private static PreparedEdit PrepareEdit(PdfEngineDocument source, PdfStudioState state, PdfEditBlock target,
        PdfTextBox? draft, Rect bounds, bool deleting, IReadOnlyList<PdfEditBlock> blocks, Task<byte[]>? previousContent)
    {
        if (!target.Editable) throw new InvalidDataException(target.ReadOnlyReason);
        var page = target.Page;
        var space = source.PageLayouts[page - 1].Coordinates;
        var next = state;
        string? writtenBox = null;
        if (target.Image is { } picture)
        {
            if (deleting || !space.Bounds.Contains(bounds)) throw PdfContentProgram.Unsafe();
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
            var others = state.Boxes.Where(b => b.Id != box.Id).ToArray();
            if (deleting)
            {
                next = state with { Boxes = others };
                if (exists)
                    next = next with { DeletedBoxes = [.. state.DeletedBoxes, (page, box.Id)] };
                if (box.Replaces.Count > 0)
                    next = next with { RemovedText = [.. next.RemovedText, new(page, box.SourceFingerprint!, box.Replaces)] };
            }
            else
            {
                if (target.TextBox is not null && !exists)
                    box = box with { Id = Guid.NewGuid().ToString("N") };
                var layout = PdfTextLayout.Create(box, new PdfEditFonts());
                // An extracted native line's font descent can extend below the crop
                // even when the last visible glyph fits. Remove only unused padding.
                var available = space.Bounds.Bottom - box.Y;
                if (layout.Height > box.Height + .05 || box.Height > available)
                    box = box with { Height = Math.Min(available, Math.Max(box.Height, Math.Ceiling(layout.Height * 100) / 100)) };
                layout.CheckPage(space, box);
                bounds = box.Bounds;
                CheckOverlap(layout.PaintedAreas);
                writtenBox = box.Id;
                next = state with { Boxes = [.. others, box with { Modified = true }] };
            }
            // Explicit deletion uses exactly the verified image strips and hidden
            // operators used by replacement. Empty input alone never deletes.
            if (target.ScanPatches.Count > 0)
                next = next with { ScanChanges = [.. state.ScanChanges, .. target.ScanPatches] };
        }
        else throw PdfContentProgram.Unsafe();
        var output = PdfContentEditor.Apply(source.Content, next);
        if (state.Marks.Any(m => m.PageNumber == page && m.PictureId == null))
            next = PdfTextAnchors.Reposition(next, space, target, bounds, deleting, writtenBox,
                previousContent?.GetAwaiter().GetResult() ?? source.Content, output);
        return new(next, output);

        void CheckOverlap(IReadOnlyList<Rect> painted)
        {
            var envelope = painted.Aggregate(Rect.Empty, Rect.Union);
            foreach (var other in blocks.Where(b => b.Id != target.Id && b.Kind is PdfBlockKind.Picture or PdfBlockKind.Text or PdfBlockKind.Recognized))
            {
                // A line already placed on a fixed image is allowed to move on
                // the same background. Neighbouring OCR words are checked below.
                if (other is { Kind: PdfBlockKind.Picture, Editable: false } &&
                    target is { Kind: PdfBlockKind.Text, TextBox: not null } &&
                    other.Bounds.Contains(Center(target.Bounds))) continue;
                if (target.Image is { } moving && other.Kind == PdfBlockKind.Recognized && moving.Destination.Contains(Center(other.Bounds))) continue;
                if (target.ScanPatches.Any(p => other.Image?.Operator == p.Operator ||
                    other.Kind == PdfBlockKind.Recognized && p.Region.Contains(Center(other.Bounds)))) continue;
                foreach (var occupied in other.Occupied)
                {
                    if (!envelope.IntersectsWith(occupied)) continue;
                    foreach (var area in painted)
                    {
                        var overlap = Rect.Intersect(area, occupied);
                        if (overlap.IsEmpty || overlap.Width < .8 || overlap.Height < .8) continue;
                        if (target.TextBox != null && target.Occupied.Any(previous => previous.Contains(overlap))) continue;
                        throw new InvalidDataException("调整后将遮住相邻内容。请换一个位置、增加行宽或减小字号。");
                    }
                }
            }
        }
    }

    partial void StudioBoxesChanged(PdfStudioState previous)
    {
        if (_editSource?.EngineDocument is not { } input) return;
        var state = _studio;
        var changed = PdfContentEditor.ChangedPages(state);
        var pages = changed.Concat(PdfContentEditor.ChangedPages(previous)).Distinct().ToArray();
        var content = _preparedContent is { } prepared && ReferenceEquals(prepared.State, state)
            ? Task.FromResult(prepared.Content) : Task.Run(() => PdfContentEditor.Apply(input.Content, state));
        _preparedContent = null;
        _editedContent = content;
        UpdateRecognitionGeometry(previous, state);
        _mergedText.Clear();
        if (_activeRange is not null) ClearTextRange();
        ContentPreview = ApplyPreviewAsync(content, pages, ++_previewRequest);
        if (IsPdfEditing) RequestEditBlocks();
    }

    // Session-only undo data. A change spanning several tiles has one page
    // region and therefore just one set of original OCR atoms to restore.
    private readonly Dictionary<(int Page, Rect Region), TextLine[]> _editedScanLines = [];

    private void UpdateRecognitionGeometry(PdfStudioState previous, PdfStudioState state)
    {
        foreach (var item in previous.ImagePlacements.Concat(state.ImagePlacements)
            .DistinctBy(i => (i.Page, i.Operator)))
        {
            if (!_recognizedPages.TryGetValue(item.Page, out var entry)) continue;
            Rect Position(PdfStudioState s) => s.ImagePlacements
                .FirstOrDefault(i => i.Page == item.Page && i.Operator == item.Operator)?.Destination ?? item.Original;
            var from = Position(previous);
            var to = Position(state);
            if (from == to) continue;
            var moved = entry.Lines.Select(line => from.Contains(Center(line.Bounds))
                ? line.Map(p => PdfTextAnchors.Map(from, to, p)) : line);
            _recognizedPages[item.Page] = entry with
            {
                Lines = PageTextIndex.Ordered(moved),
                CoveredAreas = entry.CoveredAreas.Where(r => !r.IntersectsWith(from) && !r.IntersectsWith(to)).ToArray()
            };
        }
        foreach (var p in previous.ScanChanges.Concat(state.ScanChanges).Select(c => c.Page).Distinct())
        {
            if (!_recognizedPages.TryGetValue(p, out var prior)) continue;
            var from = previous.ScanChanges.Where(c => c.Page == p).Select(c => c.Region).ToHashSet();
            var to = state.ScanChanges.Where(c => c.Page == p).Select(c => c.Region).ToHashSet();
            if (from.SetEquals(to)) continue;
            // Undo restores these exact (possibly corrected) atoms before the
            // earlier correction can be undone. A fresh OCR pass still invalidates it.
            var lines = prior.Lines.ToList();
            var known = true;
            foreach (var area in from.Except(to))
            {
                if (_editedScanLines.Remove((p, area), out var restored)) lines.AddRange(restored);
                else known = false;
            }
            foreach (var area in to.Except(from))
            {
                _editedScanLines[(p, area)] = lines.Where(l => area.Contains(Center(l.Bounds))).ToArray();
                lines.RemoveAll(l => area.Contains(Center(l.Bounds)));
            }
            // The replaced image text is now native and all other pixels
            // still have their original coverage, including partial scans.
            _recognizedPages[p] = prior with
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
            ClearPageImageCache();
            if (_textSelectionService is PdfTextSelectionService native) native.Invalidate(document.EngineDocument);
            var layouts = original.PageLayouts.ToArray();
            var newText = _studio.Boxes.Select(b => b.PageNumber).ToHashSet();
            foreach (var n in affected)
            {
                if (n < 1 || n > layouts.Length) continue;
                var has = layouts[n - 1].HasNativeText || newText.Contains(n);
                layouts[n - 1] = layouts[n - 1] with { HasNativeText = has };
                SetPageNativeTextState(n, has);
                var item = ContinuousPages.FirstOrDefault(p => p.PageNumber == n);
                if (item != null) { item.HasNativeText = has; item.PageImage = null; item.RenderedScale = null; }
                if (Thumbnails.Count >= n) Thumbnails[n - 1].PreviewImage = null;
            }
            _currentDocument = document with
            {
                EngineDocument = new PdfEngineDocument(document.FilePath, document.Title, document.PageCount, content, layouts)
            };
            _mergedText.Clear();
            if (CurrentPageNumber > 0)
            {
                StartCurrentPageRefresh(CurrentPageNumber);
                if (IsContinuousPageMode) RefreshContinuousPagesAroundCurrent();
                StartThumbnailRefresh(_currentDocument);
            }
            NotifyTextSurface();
        }
        catch (Exception ex) { if (request == _previewRequest) ReportEditError(ex); }
    }
}
