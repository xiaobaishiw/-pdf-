using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // Draft steps share the document timeline. They only reference immutable
    // boxes and the existing page baseline, never a new PDF or ink snapshot.
    private sealed record DraftFrame(PdfEditBlock? Target, PdfTextBox? Box, Rect Bounds,
        bool ManualWidth, int Start, int Length);

    private sealed record DraftStep(DraftFrame Before, DraftFrame After, long TypedAt = 0);
    private DraftFrame? _transformStart;
    private const int DraftDepth = 128;
    private int _draftStepCount;
    internal event EventHandler? DraftTextRestored;

    private DraftFrame CaptureDraft() =>
        new(_editTarget, _boxDraft, _draftBounds, _manualLineWidth, InitialCharacter, InitialLength);

    internal void SetDraftSelection(int start, int length)
    {
        if (_boxDraft is not { } box) return;
        InitialCharacter = Math.Clamp(start, 0, box.Text.Length);
        InitialLength = Math.Clamp(length, 0, box.Text.Length - InitialCharacter);
    }

    internal void BeginDraftTransform()
    {
        if (_transformStart != null || !HasEditTarget || IsApplyingEdit) return;
        _transformStart = CaptureDraft();
        RaiseHistoryStateChanged();
    }

    internal void EndDraftTransform(bool cancel = false)
    {
        if (_transformStart is not { } before) return;
        _transformStart = null;
        if (before.Target == _editTarget)
        {
            if (cancel || before.Bounds == _draftBounds)
            {
                if (before.Bounds != _draftBounds || before.ManualWidth != _manualLineWidth)
                    RestoreDraft(before);
            }
            else
            {
                RecordDraftStep(before);
                PrepareWhenIdle();
                return;
            }
        }
        RaiseHistoryStateChanged();
    }

    private void RecordDraftStep(DraftFrame before, bool typing = false)
    {
        if (_transformStart != null || !IsPdfEditing || _editTarget == null) return;
        FlushPendingHistoryMutation();
        var snapshot = _editorHistoryBaseline ??= CaptureEditorHistorySnapshot();
        var after = CaptureDraft();
        var now = typing ? Environment.TickCount64 : 0;
        // A continuous run of typing is one step. A paste, change in selection,
        // style change, move or resize always starts a separate step.
        if (typing && _editorRedoStack.Count == 0 && _editorUndoStack.TryPeek(out var last) &&
            last.Draft is { TypedAt: > 0 } previous && now - previous.TypedAt < 700 &&
            previous.After == before && before.Length == 0 && after.Length == 0 &&
            before.Box is { } original && after.Box is { } next &&
            previous.Before.Box is { } first &&
            Math.Sign(next.Text.Length - original.Text.Length) == Math.Sign(original.Text.Length - first.Text.Length) &&
            next.Style == original.Style)
        {
            before = previous.Before;
            _editorUndoStack.Pop();
            _draftStepCount--;
        }
        if (_editorRedoStack.Count > 0)
        {
            _draftStepCount -= _editorRedoStack.Count(e => e.Draft != null);
            _editorRedoStack.Clear();
        }
        _editorUndoStack.Push(new(snapshot, snapshot, Draft: new(before, after, now)));
        if (_viewing == null) _manualPoint = null;
        _draftStepCount++;
        if (_draftStepCount > DraftDepth) CompactDraftHistory();
        RaiseHistoryStateChanged();
    }

    private void CompactDraftHistory()
    {
        // Fold the oldest steps together rather than losing the original state.
        var recent = new Stack<EditorHistoryEntry>();
        while (recent.Count < DraftDepth * 3 / 4 && _editorUndoStack.TryPeek(out var entry) && entry.Draft != null)
            recent.Push(_editorUndoStack.Pop());
        if (_editorUndoStack.TryPeek(out var old) && old.Draft is { } first)
        {
            _editorUndoStack.Pop();
            while (_editorUndoStack.TryPeek(out var older) && older.Draft is { } step)
            {
                first = first with { Before = step.Before };
                _editorUndoStack.Pop();
            }
            _editorUndoStack.Push(old with { Draft = first });
        }
        _draftStepCount = recent.Count + 1;
        while (recent.TryPop(out var entry)) _editorUndoStack.Push(entry);
    }

    private void RestoreDraft(DraftFrame frame)
    {
        if (frame.Target is { } target) ShowHistoryPage(target.Page);
        _editAction++;
        _inspection?.Cancel();
        _placeText = null;
        var rewrite = _boxDraft is { } old && frame.Box is { } next &&
            (old.Text != next.Text || old.Style != next.Style || old.LineSpacing != next.LineSpacing || old.FirstBaseline != next.FirstBaseline ||
             old.TrackingEm != next.TrackingEm || old.Paragraph != next.Paragraph || old.SplitAt != next.SplitAt ||
             !old.Formatting.SequenceEqual(next.Formatting));
        if (frame.Target == null) ClearDraftNote();
        _editTarget = frame.Target;
        _boxDraft = frame.Box;
        _draftBounds = frame.Bounds;
        _manualLineWidth = frame.ManualWidth;
        InitialCharacter = frame.Start;
        InitialLength = frame.Length;
        DraftChanged();
        if (rewrite) DraftTextRestored?.Invoke(this, EventArgs.Empty);
        NotifyDraft();
    }

    private void DiscardDraftHistory()
    {
        _transformStart = null;
        // Undoing a committed PDF change may rebuild the page while a fully
        // undone draft waits behind it on the redo stack. Keep that order.
        if (_isRestoringHistory || _draftStepCount == 0) return;
        static void Trim(Stack<EditorHistoryEntry> stack)
        {
            while (stack.TryPeek(out var entry) && entry.Draft != null) stack.Pop();
            if (!stack.Any(e => e.Draft != null)) return;
            var retained = stack.Where(e => e.Draft == null).Reverse().ToArray();
            stack.Clear();
            foreach (var item in retained) stack.Push(item);
        }
        Trim(_editorUndoStack);
        Trim(_editorRedoStack);
        _draftStepCount = 0;
        RaiseHistoryStateChanged();
    }
}
