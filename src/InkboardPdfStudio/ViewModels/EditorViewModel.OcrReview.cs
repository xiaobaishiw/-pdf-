using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // A review walks only existing, visible OCR ranges. Build the native/OCR
    // index lazily for one page at a time, never submit a new recognition job.
    internal sealed class OcrReview(EditorViewModel vm, Queue<int> pages)
    {
        private readonly int _document = vm._documentVersion;
        private readonly int _revision = vm._documentChangeVersion;
        private readonly long _recognition = vm._recognitionGeneration;
        private readonly Queue<PageTextRange> _rows = [];
        internal int Total { get; private set; }
        internal int Current => Total - _rows.Count;
        internal int Confirmed { get; set; }
        internal int Excluded { get; set; }
        internal int Skipped { get; set; }
        internal int Unavailable { get; private set; }
        internal bool Valid => vm.CanReviewRecognized && _document == vm._documentVersion &&
            _revision == vm._documentChangeVersion && _recognition == vm._recognitionGeneration;

        internal async Task<PageTextRange?> NextAsync(CancellationToken token)
        {
            while (Valid)
            {
                token.ThrowIfCancellationRequested();
                if (_rows.TryDequeue(out var old))
                {
                    var index = await vm.ReadTextPageAsync(old.PageNumber,token);
                    token.ThrowIfCancellationRequested();
                    if (index == null || !Valid) return null;
                    var found = false;
                    for (int i=0; i<index.Lines.Count; i++)
                    {
                        var line = index.Lines[i];
                        if (!line.Atoms.Contains(old.Atoms[0]) || index.WholeLine(old.PageNumber,i) is not { } current ||
                            !current.Atoms.SequenceEqual(old.Atoms)) continue;
                        if (vm.SelectedTool != EditorToolKind.Select) vm.SelectTool(EditorToolKind.Select);
                        if (vm.CurrentPageNumber != current.PageNumber) vm.SelectPage(current.PageNumber);
                        vm.SetTextRange(current,index);
                        found = true;
                        if (vm.PlanCorrection(current.Text,null) != null) return current;
                        vm.ClearTextRange();
                        break;
                    }
                    if (!found) Skipped++; else Unavailable++;
                    continue;
                }
                if (!pages.TryDequeue(out var page)) return null;
                PageTextIndex? visible;
                try { visible = await vm.ReadTextPageAsync(page,token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Unavailable++; continue; }
                token.ThrowIfCancellationRequested();
                if (!Valid || visible == null) return null;
                for (var i=0; i<visible.Lines.Count; i++)
                    if (visible.Lines[i].Atoms.Any(NeedsReview) && visible.WholeLine(page,i) is { } item &&
                        item.Atoms.All(a => a.IsOcr && a.ObjectId == item.Atoms[0].ObjectId) &&
                        item.Atoms.Any(NeedsReview) && item.Text.Length<=4096)
                        _rows.Enqueue(item);
                Total = _rows.Count;
            }
            return null;
        }
    }

    internal bool CanReviewRecognized => IsPdfDocument && HasDocument && _recognizedPages.Count > 0 &&
        !IsPdfEditing && !IsOcrBusy && !IsVersionBusy && !IsPageOperationInProgress && !IsSaving;

    // Handout search requires a complete, reliable row. An uncertain separator
    // can change a quantity or a code, so let the reader verify that row too.
    private static bool NeedsReview(TextAtom atom) => atom.IsUncertain && !atom.Corrected;

    internal bool HasOcrToReview(int number) =>
        _recognizedPages.TryGetValue(number, out var result) &&
        result.AllLines.Any(line => !line.Excluded && line.Atoms.Any(NeedsReview) && line.Atoms.Any(a => !a.IsSpace));

    internal OcrReview? BeginReview(int[]? selectedPages = null)
    {
        if (!CanReviewRecognized) return null;
        if (IsChoosingOcrArea) CancelRecognition();
        // Freeze the scope at the click. A correction can change the current
        // notes filter, but must never add other pages to an active review.
        IEnumerable<int> source = selectedPages == null ? _recognizedPages.Keys : selectedPages.Distinct();
        var pages = source.Where(HasOcrToReview).OrderBy(n => n < CurrentPageNumber).ThenBy(n => n);
        return new(this, new Queue<int>(pages));
    }
}
