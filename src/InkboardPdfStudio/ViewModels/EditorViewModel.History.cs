using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.ViewModels;

// A popup never retains a document snapshot, an OCR string or a page image.
internal sealed record EditHistoryItem(int Index, string Action, string Location, string Time,
    bool Current, bool Future, bool Saved)
{
    public string Status => (Current, Saved, Future) switch
    {
        (true, true, _) => "当前 · 已保存",
        (true, _, _) => "当前",
        (_, true, _) => "上次保存",
        (_, _, true) => "可重做",
        _ => ""
    };
    public string Description => $"{Action} {Location} {Time} {Status}".Trim();
}

internal sealed record EditHistoryList(object Token, IReadOnlyList<EditHistoryItem> Steps, int Position);

public sealed partial class EditorViewModel
{
    private object? _openHistory;
    private bool _seekingHistory;
    private bool _refreshHistoryBlocks;
    private bool _cacheHistoryOcr;
    private readonly HashSet<int> _historyPreviewPages = [];

    private bool MayBrowseHistory => HasDocument && CanChangeHistory && !_seekingHistory &&
        !_isRestoringHistory && !IsPageOperationInProgress && _historyTransactionDepth == 0;

    internal EditHistoryList? ReadHistory()
    {
        if (_inlineCommentHistoryActive) CloseInlineCommentSettings();
        if (!MayBrowseHistory)
        {
            if (HasDocument && IsPdfDocument) Notice("请在当前操作结束后查看历史。");
            return null;
        }
        FlushPendingHistoryMutation();
        var position = _editorUndoStack.Count;
        var entries = _editorUndoStack.Reverse().Concat(_editorRedoStack).ToArray();
        var initial = entries.Length == 0 ? _contentRevision : entries[0].Before.ContentRevision;
        var items = new EditHistoryItem[entries.Length + 1];
        items[0] = new(0, "起始状态", "", "", position == 0, false, _savedContentRevision == initial);
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            int page = entry.Correction?.Page ?? entry.Draft?.After.Target?.Page ?? entry.After.PageNumber;
            string location = IsPdfDocument ? $"第 {page} 页" : _isEmbeddedWhiteboardDocument ? "批注白板" : "白板";
            if (entry.Draft != null) location += " · 草稿";
            if (entry.Correction != null) location += " · 本机";
            // Draft and correction steps share a document revision. Only the PDF
            // state that actually produced that revision gets a save marker.
            bool saved = entry.After.ContentRevision == _savedContentRevision &&
                entry.Before.ContentRevision != entry.After.ContentRevision;
            items[i + 1] = new(i + 1, Describe(entry), location, entry.At.ToString("HH:mm:ss"),
                position == i + 1, position < i + 1, saved);
        }
        return new(_openHistory = new object(), items, position);
    }

    internal bool GoToHistory(EditHistoryList history, int index)
    {
        if (!MayBrowseHistory) return false;
        FlushPendingHistoryMutation();
        // A button from a closed document, a previous tab, or a discarded redo
        // branch must not navigate a different stack with the same length.
        if (!ReferenceEquals(_openHistory, history.Token) || (uint)index >= (uint)history.Steps.Count) return false;
        _openHistory = null;
        if (_editorUndoStack.Count == index) return true;
        _seekingHistory = true;
        try
        {
            while (_editorUndoStack.Count != index)
            {
                var back = _editorUndoStack.Count > index;
                var from = back ? _editorUndoStack : _editorRedoStack;
                var to = back ? _editorRedoStack : _editorUndoStack;
                if (from.TryPeek(out var top) && top.Draft != null)
                {
                    // Restore the final caret and formatting once for a run of
                    // typing. Keep every intermediate entry for the next visit.
                    DraftStep step;
                    do
                    {
                        var entry = from.Pop();
                        to.Push(entry);
                        step = entry.Draft!;
                    }
                    while (_editorUndoStack.Count != index && from.TryPeek(out top) && top.Draft != null);
                    RestoreDraft(back ? step.Before : step.After);
                }
                else if (!(back ? Undo() : Redo())) return false;
            }
            // Undoing a later edit on another page restores that page first.
            // End on the page shown by the chosen step, including its caret.
            if (_editorUndoStack.TryPeek(out var selected))
                ShowHistoryPage(selected.Correction?.Page ?? selected.Draft?.After.Target?.Page ?? selected.After.PageNumber);
            return true;
        }
        finally
        {
            _seekingHistory = false;
            try
            {
                // Restore ink and OCR deltas in order, but generate just one
                // preview PDF, OCR cache write and page analysis at the end.
                if (_historyPreviewPages.Count > 0) RefreshEditedContent(_historyPreviewPages.ToArray());
                if (_cacheHistoryOcr) _ = SaveOcrSnapshot();
                if (_refreshHistoryBlocks) RequestEditBlocks(preserveDraft: true);
                RefreshWhiteboardHistoryRecovery();
            }
            finally
            {
                _historyPreviewPages.Clear();
                _refreshHistoryBlocks = _cacheHistoryOcr = false;
                RaiseHistoryStateChanged();
            }
        }
    }

    private void RefreshWhiteboardHistoryRecovery()
    {
        if (!IsWhiteboardDocument || _isEmbeddedWhiteboardDocument || !HasDocument) return;
        if (HasUnsavedChanges) ScheduleWhiteboardRecoverySave();
        else
        {
            CancelWhiteboardRecoverySave();
            // An older recovery snapshot must not resurrect a stroke after
            // undo returns to the on-disk state. Serialize with pending writes.
            _ = ClearMatchingRecoveryAsync(DocumentPath, _documentVersion, _documentChangeVersion);
        }
    }

    private async Task ClearMatchingRecoveryAsync(string path, int document, int change)
    {
        await _whiteboardRecoverySaveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_documentVersion == document && _documentChangeVersion == change && DocumentPath == path && !HasUnsavedChanges)
                _whiteboardRecoveryService.Delete(path);
        }
        catch (Exception ex)
        {
            Infrastructure.DebugLog.WriteException("Whiteboard recovery cleanup failed after undo", ex);
        }
        finally { _whiteboardRecoverySaveGate.Release(); }
    }

    private void ShowHistoryPage(int number)
    {
        if (!IsPdfDocument || number == CurrentPageNumber || number < 1 || number > TotalPages || HasDraftChanges) return;
        var restoring = _isRestoringHistory;
        _isRestoringHistory = true;
        try { SelectPage(number); }
        finally { _isRestoringHistory = restoring; }
        RefreshEditorHistoryBaseline();
    }

    private static string Describe(EditorHistoryEntry entry)
    {
        if (entry.Action != null) return entry.Action;
        if (entry.Correction != null) return "校对 OCR 文字";
        if (entry.Draft is { } draft)
        {
            var from = draft.Before;
            var to = draft.After;
            if (from.Target == null) return to.Target?.ScanChange != null ? "识别文字转为文本框" : "新建文本框";
            if (from.Box is { } first && to.Box is { } second) return DescribeText(first, second);
            if(to.Target?.Image?.Replacement is { } change && change!=from.Target?.Image?.Replacement)return change.Action;
            return from.Bounds.Size != to.Bounds.Size ? "调整图片大小" : "移动图片";
        }

        var a = entry.Before;
        var b = entry.After;
        var previous = a.Studio;
        var current = b.Studio;
        if (previous.ScanChanges.Count != current.ScanChanges.Count)
            return current.Boxes.Count > previous.Boxes.Count ? "替换扫描文字" : "移除扫描文字";
        if (!ReferenceEquals(previous.ImagePlacements, current.ImagePlacements))
            return "调整 PDF 图片";
        if (previous.Boxes.Count > current.Boxes.Count || previous.RemovedText.Count != current.RemovedText.Count)
            return "删除文字";
        if (!ReferenceEquals(previous.Boxes, current.Boxes) && current.Boxes.LastOrDefault() is { } box)
        {
            var old = previous.Boxes.FirstOrDefault(item => item.Id == box.Id);
            if (old != null) return DescribeText(old, box);
            return box.Replaces.Count == 0 ? "添加文本框" : "编辑 PDF 文字";
        }
        if (a.Images.Count != b.Images.Count) return CountChange("图片", a.Images.Count, b.Images.Count);
        if (!a.Images.SequenceEqual(b.Images)) return "调整图片";
        if (!a.Comments.SequenceEqual(b.Comments) || a.RelatedComments != null)
            return CountChange("批注", a.Comments.Count, b.Comments.Count);
        if (!a.Shapes.SequenceEqual(b.Shapes)) return CountChange("形状", a.Shapes.Count, b.Shapes.Count);
        if (!ReferenceEquals(previous.Marks, current.Marks))
        {
            if (previous.Marks.Count >= current.Marks.Count)
                return CountChange("文字标记", previous.Marks.Count, current.Marks.Count);
            return current.Marks.Last().Kind switch
            {
                PdfTextMarkKind.Highlight => "添加高亮",
                PdfTextMarkKind.Underline => "添加下划线",
                _ => "添加删除线"
            };
        }
        if (a.InkStrokeCount != b.InkStrokeCount || !ReferenceEquals(a.Ink, b.Ink))
            return CountChange("笔迹", a.InkStrokeCount, b.InkStrokeCount);
        if (!a.Layers.SequenceEqual(b.Layers)) return CountChange("图层", a.Layers.Count, b.Layers.Count);
        if (a.Appearance != b.Appearance) return "调整白板外观";
        return "编辑页面";

        static string CountChange(string name, int before, int after) =>
            (after > before ? "添加" : after < before ? "删除" : "修改") + name;
    }

    private static string DescribeText(PdfTextBox before, PdfTextBox after)
    {
        if (before.Text != after.Text)
        {
            if (before.Text.Contains('\n') && before.Text.Where(c => !char.IsWhiteSpace(c))
                .SequenceEqual(after.Text.Where(c => !char.IsWhiteSpace(c)))) return "段落重排";
            return "修改文字";
        }
        if (before.SplitAt != after.SplitAt) return after.SplitAt>0 ? "拆分文本框" : "取消拆分";
        if (before.Paragraph != after.Paragraph) return "段落排版";
        if (before.LineSpacing != after.LineSpacing) return "调整行距";
        if (before.TrackingEm != after.TrackingEm) return "调整字距";
        if (before.Style != after.Style || !before.Formatting.SequenceEqual(after.Formatting)) return "调整文字样式";
        return before.Bounds.Size != after.Bounds.Size ? "调整文本框大小" : "移动文本框";
    }
}
