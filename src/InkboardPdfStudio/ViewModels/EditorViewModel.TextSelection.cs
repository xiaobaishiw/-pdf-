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

    public bool CorrectOcrSelection(string corrected)
    {
        var range = _activeRange;
        if (range is not { HasOcr: true } || range.Atoms.Any(a => !a.IsOcr) ||
            range.Lines.Count != 1 || string.IsNullOrWhiteSpace(corrected) || corrected.Any(char.IsControl) ||
            corrected.Length > 4096 || !_recognizedPages.TryGetValue(range.PageNumber, out var page)) return false;
        var first = range.Atoms[0];
        var last = range.Atoms[^1];
        var streams = page.Inserted.ToArray();
        var objectIndex = -1;
        var original = page.Lines;
        var projected = original;
        if (range.OnInsertedImage)
        {
            objectIndex = Array.FindIndex(streams, i => i.Id == first.ObjectId);
            var item = GetOcrImages(range.PageNumber).FirstOrDefault(i => i.Id == first.ObjectId);
            if (objectIndex < 0 || item == null) return false;
            original = streams[objectIndex].LocalLines;
            projected = streams[objectIndex].Project(item.Box, item.Angle).ToArray();
        }
        var idx = projected.ToList().FindIndex(l => l.Atoms.Contains(first) && l.Atoms.Contains(last));
        if (idx < 0) return false;
        var start = projected[idx].Atoms.ToList().IndexOf(first);
        var stop = projected[idx].Atoms.ToList().IndexOf(last);
        if (stop - start + 1 != range.Atoms.Count) return false;
        var atoms = original[idx].Atoms.ToList();
        var q1 = atoms[start].Quad;
        var q2 = atoms[stop].Quad;
        var box = new TextQuad(q1.TopLeft, q2.TopRight, q1.BottomLeft, q2.BottomRight);
        var symbols = System.Globalization.StringInfo.ParseCombiningCharacters(corrected);
        var replacement = symbols.Select((offset, i) => first with
        {
            Value = corrected[offset..(i + 1 == symbols.Length ? corrected.Length : symbols[i + 1])],
            Quad = symbols.Length == range.Atoms.Count ? atoms[start + i].Quad : box.Slice((double)i / symbols.Length, (double)(i + 1) / symbols.Length),
            Confidence = 1,
            Corrected = true
        }).ToArray();
        atoms.RemoveRange(start, stop - start + 1);
        atoms.InsertRange(start, replacement);
        var changed = original.ToArray();
        changed[idx] = new TextLine(atoms);
        if (objectIndex >= 0)
            streams[objectIndex] = new RecognizedImage(first.ObjectId!, changed);
        var updated = objectIndex >= 0 ? page with { Inserted = streams } : page with { Lines = changed };
        CommitCorrection(range.PageNumber, page, updated);
        return true;
    }
}
