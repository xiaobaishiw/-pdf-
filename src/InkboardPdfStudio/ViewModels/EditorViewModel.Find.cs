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
            if (match.Next != null) return Reveal(match.Next, index);
            if (i == 0) { wrap = match.Wrap; initialPage = index; }
        }
        if (wrap != null && initialPage != null && StillCurrent()) return Reveal(wrap, initialPage);
        if (failed && StillCurrent()) Notice("部分页面无法读取，已跳过这些页面。");
        return null;

        bool StillCurrent() => ReferenceEquals(source, _currentDocument) && !IsPdfEditing &&
            start == CurrentPageNumber && ReferenceEquals(selected, _activeRange);

        PageTextRange Reveal(PageTextRange match, PageTextIndex index)
        {
            if (IsChoosingOcrArea) CancelRecognition();
            if (SelectedTool != EditorToolKind.Select) SelectTool(EditorToolKind.Select);
            if (CurrentPageNumber != match.PageNumber) SelectPage(match.PageNumber);
            SetTextRange(match, index);
            return match;
        }
    }
}
