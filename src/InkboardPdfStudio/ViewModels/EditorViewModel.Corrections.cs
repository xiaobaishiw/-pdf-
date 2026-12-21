using System.Windows;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private sealed record RecognitionCorrection(int Page, RecognizedPage Before, RecognizedPage After);
    private bool _hasCorrectionHistory;

    private void CommitCorrection(int number, RecognizedPage before, RecognizedPage after, bool exclude = false)
    {
        FlushPendingHistoryMutation();
        var state = _editorHistoryBaseline ?? CaptureEditorHistorySnapshot();
        _editorUndoStack.Push(new(state, state, new(number, before, after)));
        if (_viewing == null) _manualPoint = null;
        _editorRedoStack.Clear();
        _hasCorrectionHistory = true;
        RestoreCorrection(number, after);
        Notice(exclude ? "已排除误识别，原图不变。按 Ctrl+Z 可撤销。" :
            "已校对，可用 Ctrl+Z 撤销。导出可搜索副本时会采用校对结果。");
    }

    private void RestoreCorrection(int number, RecognizedPage result)
    {
        _recognizedPages[number] = result;
        InvalidateTextIndex(number);
        if (_seekingHistory) _cacheHistoryOcr = true;
        else _ = SaveOcrSnapshot();
        ClearTextRange();
        if (IsPdfEditing && CurrentPageNumber == number && !HasDraftChanges)
        {
            // Rebuilding OCR blocks during undo/redo must preserve fully undone
            // moves and typing on the other side of this correction.
            var restoring = _isRestoringHistory;
            _isRestoringHistory = true;
            try { RequestEditBlocks(); }
            finally { _isRestoringHistory = restoring; }
        }
        RaiseHistoryStateChanged();
    }

    private void ForgetCorrections(int? page = null)
    {
        if (!_hasCorrectionHistory) return;
        RemoveCorrections(_editorUndoStack, page);
        RemoveCorrections(_editorRedoStack, page);
        _hasCorrectionHistory = _editorUndoStack.Any(e => e.Correction != null) || _editorRedoStack.Any(e => e.Correction != null);
        RaiseHistoryStateChanged();
    }

    private static void RemoveCorrections(Stack<EditorHistoryEntry> stack, int? page = null)
    {
        bool Discard(EditorHistoryEntry entry) => entry.Correction is { } edit && (!page.HasValue || edit.Page == page);
        if (!stack.Any(Discard)) return;
        var keep = stack.Where(e => !Discard(e)).Reverse().ToArray();
        stack.Clear();
        foreach (var entry in keep) stack.Push(entry);
    }

    private static RecognizedPage KeepCorrections(RecognizedPage fresh, RecognizedPage previous)
    {
        static IReadOnlyList<TextLine> Patch(IReadOnlyList<TextLine> lines, IReadOnlyList<TextLine> old) =>
            ApplyPatches(lines, old.Where(l => l.Excluded || l.Atoms.Any(a => a.Corrected)));
        return fresh with
        {
            Lines = Patch(fresh.Lines, previous.Lines),
            Inserted = fresh.Inserted.Select(i => previous.Inserted.FirstOrDefault(o => o.Id == i.Id) is { } existing
                ? i with { LocalLines = Patch(i.LocalLines, existing.LocalLines) } : i).ToArray()
        };
    }

    // A region can be narrower than a line. Retain both unselected ends and splice
    // the replacement atoms at the corresponding glyph advances, in reading direction.
    private static IReadOnlyList<TextLine> ApplyPatches(IReadOnlyList<TextLine> original, IEnumerable<TextLine> patches)
    {
        var result = original.ToList();
        foreach (var patch in patches)
        {
            if (patch.Atoms.Count == 0) continue;
            var direction = patch.Atoms[0].Quad.Direction;
            direction.Normalize();
            var matching = result.Where(line => line.Bounds.IntersectsWith(patch.Bounds) &&
                Math.Abs(Vector.Multiply(line.Atoms[0].Quad.Direction, direction)) > .92 * line.Atoms[0].Quad.Width &&
                line.Atoms.Any(a => patch.Atoms.Any(b => PageTextIndex.OverlapsText(a, b)))).ToArray();
            if (matching.Length == 0) { result.Add(patch); continue; }
            foreach (var line in matching) result.Remove(line);
            if (patch.Excluded || matching.Any(l => l.Excluded))
            {
                // Never join readable neighbors across an exclusion. Explicit
                // regional re-recognition may replace only part of a hidden run.
                foreach (var line in matching)
                {
                    var start = 0;
                    for (var i = 0; i <= line.Atoms.Count; i++)
                    {
                        if (i < line.Atoms.Count && !patch.Atoms.Any(b => PageTextIndex.OverlapsText(line.Atoms[i], b))) continue;
                        if (i > start) result.Add(new(line.Atoms.Skip(start).Take(i - start).ToArray()) { Excluded = line.Excluded });
                        start = i + 1;
                    }
                }
                result.Add(patch);
                continue;
            }
            var merged = matching.SelectMany(l => l.Atoms)
                .Where(a => !patch.Atoms.Any(b => PageTextIndex.OverlapsText(a, b)))
                .Concat(patch.Atoms).OrderBy(a => Vector.Multiply(a.Quad.Center - new Point(), direction)).ToArray();
            result.Add(new(merged));
        }
        return PageTextIndex.Ordered(result);
    }
}
