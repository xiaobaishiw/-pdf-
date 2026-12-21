using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private PageTextRange? _activeRange;
    private PageCoordinates _rangeSpace;
    private int _previewPage;
    public PageTextRange? ActiveTextRange => _activeRange;
    public bool HasTextRange => _activeRange is not null && InputTool == EditorToolKind.Select && IsPdfDocument;
    public bool HasOcrSelection => HasTextRange && _activeRange!.HasOcr;
    public bool HasUncertainText => HasTextRange && _activeRange!.IsUncertain;
    partial void ResetStudio();

    public void ClearTextRange()
    {
        var page = _activeRange?.PageNumber ?? _previewPage;
        if (page != 0)
        {
            _pageTextSelections.Remove(page);
            ContinuousPages.FirstOrDefault(p => p.PageNumber == page)?.SelectionHighlights.Clear();
        }
        _activeRange = null;
        _activeMarkId = null;
        _previewPage = 0;
        ClearSelectedTextStateForCurrentPage();
        NotifyTextSurface();
    }

    public bool CanSelectTextOnPage(int pageNumber, bool native) => native || HasAdditionalText(pageNumber);

    public async Task<PageTextIndex?> ReadTextPageAsync(int pageNumber, CancellationToken token = default)
    {
        var document = _currentDocument;
        if (document is null || pageNumber < 1 || pageNumber > document.PageCount ||
            _textSelectionService is not PdfTextSelectionService service) return null;
        var page = await service.ReadPageAsync(document, pageNumber, token);
        await _restoreOcr.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        return ReferenceEquals(document, _currentDocument) ? MergedPage(pageNumber, page.Index) : null;
    }

    private bool TryReadLoadedPage(int page, out PageTextIndex index)
    {
        if (_mergedText.TryGetValue(page, out index!)) return true;
        if (_currentDocument is not null && _textSelectionService is PdfTextSelectionService service &&
            service.TryGetPage(_currentDocument, page, out _, out var native))
        {
            index = MergedPage(page, native);
            return true;
        }
        index = null!;
        return false;
    }

    private async Task<bool> ProbePageAsync(int page, Rect probe, Size size, CancellationToken token)
    {
        if (_currentDocument is null || size.Width <= 0 || size.Height <= 0 || probe.Width <= 0 || probe.Height <= 0)
            return false;
        var index = await ReadTextPageAsync(page, token);
        if (index is null)
            return _currentDocument is not null && await _textSelectionService.HasTextAtAsync(_currentDocument, page, probe, size, token);
        var rect = index.Space.FromView(probe, size);
        return index.Hit(Center(rect), Math.Min(2, rect.Height / 2));
    }

    public bool HitRecognizedText(int page, Point point, Size view)
    {
        if (!HasAdditionalText(page) || !TryReadLoadedPage(page, out var index)) return false;
        return index.Hit(index.Space.FromView(point, view), .8);
    }

    internal void CancelTextPreview(int page)
    {
        if (page <= 0 || _previewPage != page) return;
        _previewPage = 0;
        ContinuousPages.FirstOrDefault(p => p.PageNumber == page)?.SelectionHighlights.Clear();
        if (page == CurrentPageNumber) UpdateSelectedTextHighlights([], Size.Empty);
        if (_activeRange != null) RefreshTextRange();
    }

    public void PreviewTextRange(int page, Point start, Point end, Size view)
    {
        if (IsChoosingOcrArea || !TryReadLoadedPage(page, out var index)) return;
        var selection = index.Select(page, index.Space.FromView(start, view), index.Space.FromView(end, view));
        _previewPage = page;
        PaintSelection(page, selection, index.Space, view);
    }

    public async Task SelectTextAsync(int page, Point start, Point end, Size view, CancellationToken token = default)
    {
        if (view.Width <= 0 || view.Height <= 0 || (start - end).Length < 2)
        {
            if (IsChoosingOcrArea) CancelRecognition();
            else if (!TrySelectMark(page, end, view)) ClearTextRange();
            return;
        }
        if (IsChoosingOcrArea)
        {
            RecognizeArea(page, new Rect(start, end), view);
            return;
        }

        var version = ++_textSelectionVersion;
        var index = await ReadTextPageAsync(page, token);
        if (index is null || version != _textSelectionVersion || token.IsCancellationRequested) return;
        var selected = index.Select(page, index.Space.FromView(start, view), index.Space.FromView(end, view));
        SetTextRange(selected, index);
    }

    public async Task SelectTextRectangleAsync(int page, Rect bounds, Size view)
    {
        var index = await ReadTextPageAsync(page);
        if (index is not null) SetTextRange(index.Within(page, index.Space.FromView(bounds, view)), index);
    }

    private void SetTextRange(PageTextRange? selection, PageTextIndex index)
    {
        if (selection is null)
        {
            ClearTextRange();
            return;
        }
        if (_activeRange is { } prev && prev.PageNumber != selection.PageNumber)
            ContinuousPages.FirstOrDefault(p => p.PageNumber == prev.PageNumber)?.SelectionHighlights.Clear();
        _previewPage = 0;
        _activeRange = selection;
        _activeMarkId = null;
        _rangeSpace = index.Space;
        SetSelectedText(selection.Text);
        RefreshTextRange();
        NotifyTextSurface();
    }

    private void RefreshTextRange()
    {
        if (_activeRange is null) return;
        var page = _activeRange.PageNumber;
        var size = new Size(_rangeSpace.Size.Width * PageScale, _rangeSpace.Size.Height * PageScale);
        var item = ContinuousPages.FirstOrDefault(p => p.PageNumber == page);
        if (item is { DisplayWidth: > 0, DisplayHeight: > 0 } && IsContinuousPageMode)
            size = new Size(item.DisplayWidth, item.DisplayHeight);
        if (page == CurrentPageNumber && !IsContinuousPageMode && CurrentPageDisplayWidth > 0 && CurrentPageDisplayHeight > 0)
            size = new Size(CurrentPageDisplayWidth, CurrentPageDisplayHeight);
        PaintSelection(page, _activeRange, _rangeSpace, size);
    }

    private void PaintSelection(int page, PageTextRange? range, PageCoordinates space, Size view)
    {
        var rects = range?.Quads.Where(q => _previewPage != 0 || Math.Abs(q.Direction.Y) <= .01).Select(q => space.ToView(q.Bounds, view)).ToArray() ?? [];
        var item = ContinuousPages.FirstOrDefault(p => p.PageNumber == page);
        if (item is not null)
        {
            item.SelectionHighlights.Clear();
            foreach (var rect in rects) item.SelectionHighlights.Add(rect);
        }
        if (page == CurrentPageNumber)
            UpdateSelectedTextHighlights(rects, view);
    }

    internal bool CanAdjustProof(PageTextRange range) =>
        ReferenceEquals(range, _activeRange) && !range.OnInsertedImage && range.Lines.Count == 1 &&
        _recognizedPages.TryGetValue(range.PageNumber, out var page) && page.Lines.Any(l =>
            l.Atoms.Where(a => !a.IsSpace).SequenceEqual(range.Atoms.Where(a => !a.IsSpace)));

    internal Task<ProofRegion>? LoadProof(PageTextRange range, CancellationToken token)
    {
        if (_currentDocument is not { } document || !ReferenceEquals(range, _activeRange)) return null;
        var frame = ProofRegion.Frame(range);
        if (!range.OnInsertedImage)
            return ProofRegion.RenderAsync(document,range.PageNumber,_rangeSpace,frame,token);
        var image = GetOcrImages(range.PageNumber).FirstOrDefault(i => i.Id == range.Atoms[0].ObjectId);
        return image == null ? null : Task.FromResult(ProofRegion.FromPicture(image,frame,_rangeSpace));
    }

    public bool CorrectOcrSelection(string corrected) => CorrectOcrSelection(corrected, null, false);

    private sealed record CorrectionPlan(PageTextRange Range, RecognizedPage Before, RecognizedPage After,
        TextLine Line, int Start, int Count, TextAtom Needle, bool Unchanged);

    private sealed record OcrSpan(RecognizedPage Page, int ObjectIndex, IReadOnlyList<TextLine> Lines, int Index, int Start)
    {
        public RecognizedPage WithLines(IReadOnlyList<TextLine> updated)
        {
            if (ObjectIndex < 0) return Page with { Lines = updated };
            var streams = Page.Inserted.ToArray();
            streams[ObjectIndex] = streams[ObjectIndex] with { LocalLines = updated };
            return Page with { Inserted = streams };
        }
    }

    // Resolve against the original OCR stream, not just the visible endpoints.
    // Native text or an overlapping picture can hide the middle of a row.
    private OcrSpan? LocateOcrSpan(PageTextRange? range)
    {
        if (IsOcrBusy || IsSaving || IsVersionBusy || IsPageOperationInProgress ||
            range is not { HasOcr: true, Atoms.Count: > 0, Lines.Count: 1 } || !ReferenceEquals(range, _activeRange) ||
            !_recognizedPages.TryGetValue(range.PageNumber, out var page)) return null;
        var first = range.Atoms[0];
        if (range.Atoms.Any(a => !a.IsOcr || a.Origin != first.Origin || a.ObjectId != first.ObjectId)) return null;
        var streams = page.Inserted.ToArray();
        var objectIndex = -1;
        var original = page.Lines;
        var projected = original;
        if (range.OnInsertedImage)
        {
            objectIndex = Array.FindIndex(streams, i => i.Id == first.ObjectId);
            var item = GetOcrImages(range.PageNumber).FirstOrDefault(i => i.Id == first.ObjectId);
            if (objectIndex < 0 || item == null) return null;
            original = streams[objectIndex].LocalLines;
            projected = streams[objectIndex].Project(item.Box, item.Angle).ToArray();
        }
        for (var i = 0; i < projected.Count; i++)
        {
            if (projected[i].Excluded) continue;
            var source = projected[i].Atoms;
            for (var start = 0; start + range.Atoms.Count <= source.Count; start++)
                if (source[start] == first && source.Skip(start).Take(range.Atoms.Count).SequenceEqual(range.Atoms))
                    return new(page, objectIndex, original, i, start);
        }
        return null;
    }

    internal bool ExcludeOcrSelection(PageTextRange selected)
    {
        if (LocateOcrSpan(selected) is not { } span) return false;
        var rows = span.Lines.ToList();
        var source = rows[span.Index].Atoms;
        var end = span.Start + selected.Atoms.Count;
        rows.RemoveAt(span.Index);
        var at = span.Index;
        if (source.Take(span.Start).Any(a => !a.IsSpace)) rows.Insert(at++, new(source.Take(span.Start).ToArray()));
        rows.Insert(at++, new(source.Skip(span.Start).Take(selected.Atoms.Count).ToArray()) { Excluded = true });
        if (source.Skip(end).Any(a => !a.IsSpace)) rows.Insert(at, new(source.Skip(end).ToArray()));
        CommitCorrection(selected.PageNumber, span.Page, span.WithLines(rows), exclude: true);
        return true;
    }

    private CorrectionPlan? PlanCorrection(string corrected, TextQuad? adjusted)
    {
        if (_activeRange is not { } range || string.IsNullOrWhiteSpace(corrected) || corrected.Any(char.IsControl) ||
            corrected.Length > 4096 || LocateOcrSpan(range) is not { } span) return null;
        var (page, objectIndex, original, idx, start) = span;
        var first = range.Atoms[0];
        var stop = start + range.Atoms.Count - 1;
        var atoms = original[idx].Atoms.ToList();
        var q1 = atoms[start].Quad;
        var q2 = atoms[stop].Quad;
        var box = new TextQuad(q1.TopLeft, q2.TopRight, q1.BottomLeft, q2.BottomRight);
        bool moved = adjusted.HasValue && adjusted.Value != ProofRegion.Frame(range);
        if (moved)
        {
            // Don't move part of a line away from its own word. User input
            // refines the recognition only. Existing pixel checks still apply.
            if (objectIndex >= 0 || atoms.Take(start).Any(a => !a.IsSpace) || atoms.Skip(stop + 1).Any(a => !a.IsSpace) ||
                !ProofRegion.Valid(box, adjusted!.Value, page.Space.Bounds)) return null;
            box = adjusted.Value;
            if (original.Where((_, i) => i != idx).Any(other => other.Atoms.Any(a =>
                !a.IsSpace && box.Contains(a.Quad.Center) && !ProofRegion.Frame(range).Contains(a.Quad.Center)))) return null;
        }
        var symbols = System.Globalization.StringInfo.ParseCombiningCharacters(corrected);
        var replacement = symbols.Select((offset, i) => first with
        {
            Value = corrected[offset..(i + 1 == symbols.Length ? corrected.Length : symbols[i + 1])],
            Quad = !moved && symbols.Length == range.Atoms.Count ? atoms[start + i].Quad : box.Slice((double)i / symbols.Length, (double)(i + 1) / symbols.Length),
            Confidence = 1,
            Corrected = true
        }).ToArray();
        bool unchanged = replacement.SequenceEqual(atoms.Skip(start).Take(range.Atoms.Count));
        atoms.RemoveRange(start, stop - start + 1);
        atoms.InsertRange(start, replacement);
        var changed = original.ToArray();
        changed[idx] = new TextLine(atoms);
        var updated = span.WithLines(changed);
        var needle = changed[idx].Atoms[start];
        if (objectIndex >= 0 && GetOcrImages(range.PageNumber).FirstOrDefault(i => i.Id == first.ObjectId) is { } pic)
            needle = updated.Inserted[objectIndex].Project(pic.Box, pic.Angle).ElementAt(idx).Atoms[start];
        return new(range, page, updated, changed[idx], start, replacement.Length, needle, unchanged);
    }

    internal async Task<PdfScanTextEditor.Candidate> InspectProofAsync(PageTextRange selected, string corrected,
        TextQuad? position, CancellationToken token)
    {
        if (!ReferenceEquals(_activeRange, selected) || !CanRequestScanEdit ||
            PlanCorrection(corrected, position) is not { } plan || _currentDocument?.EngineDocument is not { } source)
            throw new System.IO.InvalidDataException("选区已变化或蓝框超出可调整范围。");
        var state = _studio;
        var version = _documentVersion;
        var number = selected.PageNumber;
        if (GetOcrImages(number).Any(i => i.Box.IntersectsWith(plan.Line.Bounds)))
            throw new System.IO.InvalidDataException("选区与其他对象重叠。");
        var row = PdfScanTextEditor.ProofLabel(plan.Line, plan.Start, plan.Count, plan.After.Lines) ?? plan.Line;
        var fragment = plan.Count == row.Atoms.Count ? null :
            ScanTextFragment.Create(row, row.Atoms.Skip(plan.Start).Take(plan.Count).ToArray());
        if (fragment == null && plan.Count != row.Atoms.Count)
            throw new System.IO.InvalidDataException("请先选中完整一行进行分离预览。");
        var result = await Task.Run(() => PdfScanTextEditor.Inspect(source.Content, number,
            [row], plan.After.Lines, state, token, fragment), token);
        token.ThrowIfCancellationRequested();
        if (version != _documentVersion || !ReferenceEquals(state,_studio) || !ReferenceEquals(selected,_activeRange))
            throw new System.IO.InvalidDataException("页面已变化，请重新选择。");
        return result;
    }

    internal bool CorrectOcrSelection(string corrected, TextQuad? adjusted, bool retainSelection)
    {
        if (PlanCorrection(corrected,adjusted) is not { } plan || !ReferenceEquals(_activeRange,plan.Range)) return false;
        var range = plan.Range;
        if (plan.Unchanged)
        {
            Notice("已确认识别无误。");
            return true;
        }
        CommitCorrection(range.PageNumber, plan.Before, plan.After);
        if (retainSelection && TryReadLoadedPage(range.PageNumber, out var index))
        {
            var needle = plan.Needle;
            for (int i = 0; i < index.Lines.Count; i++)
            {
                var row = index.Lines[i];
                int at = row.Atoms.ToList().IndexOf(needle);
                if (at < 0 || at + plan.Count > row.Atoms.Count) continue;
                var chosen = index.Between(range.PageNumber, new(i, at), new(i, at + plan.Count));
                if (chosen != null && chosen.Text == corrected) SetTextRange(chosen, index);
                break;
            }
        }
        return true;
    }
}
