using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // Stop at the first match. A large PDF need not be fully indexed before the user sees any result.
    public async Task<PageTextRange?> FindTextAsync(string text, bool previous = false, CancellationToken token = default)
    {
        if (_currentDocument == null || !IsPdfDocument || !HasDocument || IsPdfEditing || CurrentPageNumber < 1 ||
            string.IsNullOrWhiteSpace(text) || text.Contains('\0')) return null;
        var source = _currentDocument;
        var query = PageTextSearch.Normalize(text);
        if (query.Length == 0) return null;
        await _restoreOcr.WaitAsync(token);
        if (!ReferenceEquals(source, _currentDocument)) return null;
        var revision = _textIndexRevision;
        var start = CurrentPageNumber;
        var count = TotalPages;
        var selected = _activeRange;
        var origin = selected?.PageNumber == start &&
            StringComparer.OrdinalIgnoreCase.Equals(PageTextSearch.Normalize(selected.Text), query) ? selected : null;
        var failed = false;
        PageTextRange? wrap = null;
        PageTextIndex? initialPage = null;
        for (var i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = (start - 1 + (previous ? -i : i) + count) % count + 1;
            PageTextIndex? index;
            try { index = await ReadTextPageAsync(page, token); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed = true;
                continue;
            }
            if (index == null || !StillCurrent()) return null;
            var match = await Task.Run(() => PageTextSearch.Search(index, page, query, previous,
                page == start ? origin : null, token), token);
            token.ThrowIfCancellationRequested();
            if (!StillCurrent()) return null;
            if (match.Next != null) return RevealSearchMatch(match.Next, index);
            if (i == 0) { wrap = match.Wrap; initialPage = index; }
        }
        if (wrap != null && initialPage != null && StillCurrent()) return RevealSearchMatch(wrap, initialPage);
        if (failed && StillCurrent()) Notice("部分页面无法读取，已跳过这些页面。");
        return null;

        bool StillCurrent() => ReferenceEquals(source, _currentDocument) && revision == _textIndexRevision && !IsPdfEditing &&
            start == CurrentPageNumber && ReferenceEquals(selected, _activeRange);
    }

    private PageTextRange RevealSearchMatch(PageTextRange match, PageTextIndex index)
    {
        ReadingJumpStarting?.Invoke(this, EventArgs.Empty);
        if (IsChoosingOcrArea) CancelRecognition();
        if (SelectedTool != EditorToolKind.Select) SelectTool(EditorToolKind.Select);
        if (CurrentPageNumber != match.PageNumber) SelectPage(match.PageNumber);
        SetTextRange(match, index);
        return match;
    }

    private long _textIndexRevision;
    internal event EventHandler? TextIndexChanged;

    // Evicting a page due to cache pressure does not invalidate saved anchors.
    // Corrections, page edits, new OCR, and image movements do.
    private void InvalidateTextIndex(int? page = null)
    {
        if (page is { } number) _mergedText.Remove(number);
        else _mergedText.Clear();
        _textIndexRevision++;
        TextIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    internal DocumentTextSearch? BeginTextSearch(string text, bool imagesOnly)
    {
        if (_currentDocument == null || !IsPdfDocument || !HasDocument || IsPdfEditing ||
            string.IsNullOrWhiteSpace(text) || text.Contains('\0')) return null;
        var query = PageTextSearch.Normalize(text);
        return query.Length == 0 ? null : new(this, query, imagesOnly);
    }

    // Load a bounded number of excerpts per request. The continuation is a
    // character offset, not a page object or a reference to the file contents.
    internal sealed class DocumentTextSearch(EditorViewModel vm, string query, bool imagesOnly)
    {
        private readonly int _document = vm._documentVersion;
        private readonly long _revision = vm._textIndexRevision;
        private int _page = 1, _offset;
        private bool _fetching;
        internal int PageCount { get; } = vm.TotalPages;
        internal int PagesChecked => _page - 1;
        internal int FailedPages { get; private set; }
        internal bool HasMore => _page <= PageCount;
        internal bool Valid => _document == vm._documentVersion && _revision == vm._textIndexRevision &&
            !vm.IsPdfEditing && vm.IsPdfDocument && vm.HasDocument && PageCount == vm.TotalPages;

        internal async Task FetchAsync(int limit, Action<IReadOnlyList<TextSearchHit>> report, CancellationToken token)
        {
            if (_fetching || limit <= 0) return;
            _fetching = true;
            try
            {
                while (Valid && HasMore && limit > 0)
                {
                    token.ThrowIfCancellationRequested();
                    PageTextSearch.Batch batch;
                    try
                    {
                        var index = await vm.ReadTextPageAsync(_page, token);
                        if (!Valid || index == null) return;
                        batch = await Task.Run(() => PageTextSearch.FindAll(index, _page, query,
                            _offset, limit, imagesOnly, token), token);
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        FailedPages++;
                        batch = new([], null);
                    }
                    token.ThrowIfCancellationRequested();
                    if (!Valid) return;
                    if (batch.NextOffset is { } next) _offset = next;
                    else { _page++; _offset = 0; }
                    limit -= batch.Hits.Count;
                    report(batch.Hits);
                }
            }
            finally { _fetching = false; }
        }

        internal async Task<PageTextRange?> RevealAsync(TextSearchHit hit, CancellationToken token)
        {
            if (!Valid || hit.PageNumber < 1 || hit.PageNumber > PageCount) return null;
            var index = await vm.ReadTextPageAsync(hit.PageNumber, token);
            token.ThrowIfCancellationRequested();
            if (!Valid || index == null || hit.Resolve(index) is not { } range) return null;
            return vm.RevealSearchMatch(range, index);
        }
    }
}
