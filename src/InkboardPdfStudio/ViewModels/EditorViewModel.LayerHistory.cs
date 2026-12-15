namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // The embedded board reuses this view model but owns a different page,
    // coordinate system and set of objects. Never replay a PDF entry into it.
    private sealed record ParentHistory(
        Stack<EditorHistoryEntry> Undo,
        Stack<EditorHistoryEntry> Redo,
        EditorHistorySnapshot Before,
        int? SavedRevision,
        bool Dirty)
    {
        public bool Changed { get; set; }
        public bool SavedInLayer { get; set; }
    }

    private ParentHistory? _parentHistory;

    private void SuspendParentHistory()
    {
        CloseInlineCommentSettings();
        FlushPendingHistoryMutation();
        if (_parentHistory == null)
        {
            _parentHistory = new(_editorUndoStack, _editorRedoStack, CaptureEditorHistorySnapshot(),
                _savedContentRevision, _hasUnsavedChanges);
            _editorUndoStack = new();
            _editorRedoStack = new();
        }
        else _parentHistory.Changed |= _editorUndoStack.Count > 0;
        _editorHistoryBaseline = null;
    }

    private void ResumeParentHistory(bool changed, bool dirty)
    {
        if (_parentHistory is not { } parent) return;
        _parentHistory = null;
        CancelPendingHistoryMutation();
        _editorUndoStack = parent.Undo;
        _editorRedoStack = parent.Redo;
        _editorHistoryBaseline = parent.Before;
        _savedContentRevision = parent.SavedRevision;
        _contentRevision = parent.Before.ContentRevision;
        _studio = parent.Before.Studio;
        if (changed || parent.Changed)
        {
            _contentRevision = ++_documentChangeVersion;
            CommitHistoryEntry(parent.Before, CaptureEditorHistorySnapshot());
        }
        if (parent.SavedInLayer) _savedContentRevision = dirty ? null : _contentRevision;
        HasUnsavedChanges = parent.SavedInLayer ? dirty : parent.Dirty || changed || parent.Changed;
        MarkStateChanged();
        RaiseHistoryStateChanged();
    }
}
