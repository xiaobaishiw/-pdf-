using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private LocalVersionSession? _versions;
    private TemporaryPageHistory? _openPageHistory;
    private VersionJournal? HistoryJournal => Versions ?? _openPageHistory?.Journal;
    private bool _applyingVersion;
    private bool _versionBusy;
    private VersionPoint? _viewing;
    private VersionPoint? _manualPoint;
    private int _viewRevision;
    private LiveWorkspace? _latestWorkspace;
    private string? _draftProblem;
    private DispatcherTimer? _draftTimer;
    private CancellationTokenSource? _draftSave;

    internal Task ActiveVersions { get; private set; } = Task.CompletedTask;
    internal Task<bool> ActiveVersionSwitch { get; private set; } = Task.FromResult(false);
    internal VersionJournal? Versions => _versions?.Journal;
    internal VersionPoint? DisplayedVersion => _viewing ?? HistoryJournal?.Head;
    internal bool HasLocalVersions => _versions?.HasData == true;
    internal bool MayEnableVersions => _versions is { HasData:false } && !HasUnsavedChanges && !IsSaving &&
        _currentDocument?.EngineDocument is { Content.LongLength: <=LocalVersionStore.Limit };
    public bool CanShowLocalVersions => _versions != null && IsPdfDocument && !_isEmbeddedWhiteboardDocument;
    public bool IsVersionBusy
    {
        get => _versionBusy;
        private set
        {
            if (SetProperty(ref _versionBusy, value)) RaiseHistoryStateChanged();
        }
    }
    public bool HasPendingRecovery => CanShowLocalVersions && _versions is { Enabled:true, HasUnclaimedDraft:true };
    public string PageWriteHint => _versions switch
    {
        { Enabled:true } => "页面操作会直接保存 PDF。可按 Ctrl+Z 撤回，或从「本机版本」恢复。",
        { Problem:null, HasData:false } when _pdfRevision?.Current.Bytes != null =>
            "页面操作会直接保存 PDF。24 MB 以内可在当前窗口按 Ctrl+Z 撤回，关闭后清空。",
        _ => "页面操作会直接保存 PDF。当前无法保留撤回记录，建议先备份。"
    };
    public string VersionLabel => _versions switch
    {
        null => "本机版本",
        { Problem:not null } => "本机版本 · 已暂停",
        { HasUnclaimedDraft:true } => "本机版本 · 暂存可恢复",
        { Enabled:true } => $"本机版本 · {Versions!.Saved.Length} 个保存点",
        _ => "本机版本 · 未开启"
    };

    internal string? VersionMessage => _versions?.Problem ?? _draftProblem ??
        (_versions?.HasUnclaimedDraft == true
            ? "上次的改动尚未保存。请先恢复或丢弃这份暂存，再为新改动启用自动暂存。"
            : _versions is { HasData:false } && _currentDocument?.EngineDocument is { Content.LongLength:>LocalVersionStore.Limit }
                ? "文件超过 32 MB，暂不支持本机版本。"
                : HasUnsavedChanges && !IsViewBoundary ? "请先保存或撤销当前改动，再切换保存点。" : null);

    private void ResetLocalVersions()
    {
        CancelPdfRecovery();
        _versions = null;
        _openPageHistory = null;
        ActiveVersions = Task.CompletedTask;
        ActiveVersionSwitch = Task.FromResult(false);
        _viewing = _manualPoint = null;
        _draftProblem = null;
        _latestWorkspace = null;
        IsVersionBusy = false;
        NotifyVersions();
    }

    private void BeginLocalVersions()
    {
        if (!HasDocument || !IsPdfDocument || IsSampleDocument || _isEmbeddedWhiteboardDocument ||
            _pdfRevision == null || _currentDocument?.EngineDocument is not
                { CheckedWriteRestrictions:true, IsWriteProtected:false } ||
            _handwritingPersistenceService is not PdfHandwritingPersistenceService ||
            !Path.IsPathFullyQualified(DocumentPath)) return;
        try
        {
            _versions = new LocalVersionSession(DocumentPath, _pdfRevision.Snapshot);
            ActiveVersions = FinishLoadingAsync(_versions);
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Local versions unavailable ({ex.GetType().Name}).");
        }

        async Task FinishLoadingAsync(LocalVersionSession session)
        {
            await session.Loading;
            if (_versions != session) return;
            NotifyVersions();
            if (session.HasUnclaimedDraft && !IsOcrBusy)
                Notice("发现未保存的暂存，可在「历史记录 → 本机版本」预览并恢复。", 7600);
            if (HasUnsavedChanges) SchedulePdfRecovery();
        }
    }

    private void NotifyVersions()
    {
        RaisePropertyChanged(nameof(VersionLabel));
        RaisePropertyChanged(nameof(PageWriteHint));
        RaisePropertyChanged(nameof(HasPendingRecovery));
        RaisePropertyChanged(nameof(CanShowLocalVersions));
        RaiseHistoryStateChanged();
    }

    internal async Task<bool> SetLocalVersionsAsync(bool enabled)
    {
        if (!CanShowLocalVersions || _versions is not { } session || IsVersionBusy || IsSaving ||
            _pdfRevision is not { } disk || IsPageOperationInProgress) return false;
        if (enabled && session.Enabled) return true;
        if (enabled && !MayEnableVersions || !enabled && _viewing != null)
        {
            Notice(enabled ? VersionMessage ?? "请先保存，再开启本机版本。" : "请先返回最新保存点或保存当前版本。");
            return false;
        }
        CancelPdfRecovery();
        DiscardSavePreparation();
        var page = CurrentPageNumber;
        var count = TotalPages;
        IsVersionBusy = true;
        try
        {
            if (enabled)
                await Task.Run(() => session.EnableAsync(disk.Current, page, count));
            else
            {
                var cache = _ocrCache;
                await session.DisableAsync();
                if (cache != null) await cache.ClearArchivedAsync();
            }
            if (session != _versions) return false;
            _openPageHistory = null;
            _manualPoint = null;
            _draftProblem = null;
            if (enabled && HasUnsavedChanges) SchedulePdfRecovery();
            return true;
        }
        catch (Exception ex)
        {
            if (session == _versions)
                Notice(_draftProblem = ex is InvalidDataException ? ex.Message : "未能更新本机版本。请检查文件及本机存储空间。", 7000);
            return false;
        }
        finally
        {
            if (session == _versions)
            {
                IsVersionBusy = false;
                NotifyVersions();
            }
        }
    }

    private void CompleteVersionSave(PreparedDocumentSave prepared)
    {
        if (_versions is not { } session || session != prepared.Versions) return;
        if (!PathsEqual(session.Path, prepared.Path))
        {
            ResetLocalVersions();
            BeginLocalVersions();
            return;
        }
        if (!session.Enabled && session.Problem == null)
        {
            if (_openPageHistory == null || _pdfRevision == null) return;
            var live = _latestWorkspace;
            _openPageHistory = _openPageHistory.AfterSave(_pdfRevision.Current, prepared.VersionPage,
                prepared.VersionPages, live == null ? null : new(live.Orientation,live.Recognition));
        }
        CancelPdfRecovery();
        _latestWorkspace = null;
        _viewing = _manualPoint = null;
        _draftProblem = null;
        if (session.Problem != null) Notice(session.Problem, 7600);
        NotifyVersions();
        if (HasUnsavedChanges) SchedulePdfRecovery();
    }

    private void CancelPdfRecovery()
    {
        _draftTimer?.Stop();
        if (_draftSave != null)
        {
            _draftSave.Cancel();
            _draftSave = null;
        }
    }

    private void SchedulePdfRecovery()
    {
        if (_applyingVersion || _versions is not { Enabled:true } session) return;
        CancelPdfRecovery();
        if (session.HasUnclaimedDraft || !CanShowLocalVersions ||
            !HasUnsavedChanges && Versions?.Recovery == null ||
            SynchronizationContext.Current is not DispatcherSynchronizationContext) return;
        if (_draftTimer == null)
        {
            _draftTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
            _draftTimer.Tick += OnDraftTimer;
        }
        _draftTimer.Start();
    }

    private async void OnDraftTimer(object? sender, EventArgs args)
    {
        _draftTimer?.Stop();
        if (IsSaving || IsVersionBusy || IsApplyingEdit || _interactiveEditDepth != 0 || _historyTransactionDepth != 0 ||
            _transformStart != null || IsPageOperationInProgress)
        {
            SchedulePdfRecovery();
            return;
        }
        await SaveRecoveryPointAsync();
    }

    internal async Task<bool> SaveRecoveryPointAsync()
    {
        CancelPdfRecovery();
        if (!CanShowLocalVersions || _versions is not { Enabled:true, HasUnclaimedDraft:false } session ||
            _pdfRevision is not { } disk || IsSaving || IsVersionBusy || _transformStart != null ||
            IsApplyingEdit || IsPageOperationInProgress) return false;
        using var stop = new CancellationTokenSource();
        _draftSave = stop;
        var token = stop.Token;
        var change = _documentChangeVersion;
        var expected = disk.Current;
        var page = CurrentPageNumber;
        var count = TotalPages;
        try
        {
            if (!HasUnsavedChanges)
            {
                await session.DiscardAsync(_ocrCache, ownOnly:true);
                return false;
            }
            var state = ForPdfWrite(BuildHandwritingDocumentState());
            PdfStudioState? projected = null;
            if (HasDraftChanges && _editTarget is { } target)
            {
                if (_boxDraft != null && string.IsNullOrWhiteSpace(_boxDraft.Text)) return false;
                // Use exactly the same safety checks as Apply. Never publish, consume
                // undo steps or clear the user's live selection from an idle timer.
                var preflight = await PreflightAsync(CaptureEdit(target), false, token);
                if (preflight == null) return false;
                projected = preflight.State;
                state = state with { TextStudio = preflight.State, EditedContent = Task.FromResult(preflight.Content) };
            }
            var bytes = state.EditedContent != null ? await state.EditedContent.WaitAsync(token)
                : expected.Bytes ?? await File.ReadAllBytesAsync(session.Path, token);
            if (state.EditedContent == null && expected.Bytes == null &&
                LocalVersionStore.Digest(bytes) != Convert.ToHexString(expected.Digest.Value)) return false;
            var prepared = state with
            {
                EditedContent = Task.FromResult(bytes),
                PendingWrite = projected == null ? _preparedSave : null
            };
            var pdf = await Task.Run(() => PdfHandwritingPersistenceService.RecoveryBytes(prepared, bytes, count), token);
            token.ThrowIfCancellationRequested();
            if (session != _versions || expected != disk.Current || change != _documentChangeVersion || IsSaving) return false;
            var cache = RememberOcrResults ? _ocrCache : null;
            OcrCacheSnapshot? recognition = null;
            if (cache != null)
            {
                try { recognition = CaptureOcrSnapshot(projected); }
                catch (Exception ex) { DebugLog.Write($"Skipping draft OCR projection ({ex.GetType().Name})."); }
            }
            await session.RecoverableAsync(pdf, page, count, expected.Digest, cache, recognition, token);
            if (stop != _draftSave || session != _versions) return false;
            _draftProblem = null;
            return session.Journal?.Recovery != null;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            DebugLog.Write($"PDF draft not updated ({ex.GetType().Name}).");
            if (session == _versions && stop == _draftSave)
                _draftProblem = "当前改动未通过暂存检查或本机空间不足。原文件未更改，请检查后手动保存。";
            return false;
        }
        finally
        {
            if (_draftSave == stop)
            {
                _draftSave = null;
                RaisePropertyChanged(nameof(VersionLabel));
                RaisePropertyChanged(nameof(HasPendingRecovery));
            }
        }
    }

    private bool ForgetMyDraftOnClose()
    {
        CancelPdfRecovery();
        if (_versions is not { Enabled:true, HasUnclaimedDraft:false } session) return true;
        try
        {
            session.DiscardAsync(_ocrCache, ownOnly:true).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception)
        {
            Notice("未能丢弃本机暂存，请查看本机版本后重试。", 6500);
            return false;
        }
    }

    internal async Task<bool> DropLocalDraftAsync(VersionPoint expected)
    {
        if (_versions is not { Enabled:true } session || session.Journal?.Recovery != expected ||
            IsVersionBusy || IsSaving || _viewing?.Draft == true) return false;
        CancelPdfRecovery();
        IsVersionBusy = true;
        try
        {
            await session.DiscardAsync(_ocrCache);
            if (session != _versions) return false;
            _draftProblem = null;
            if (expected == _manualPoint) _manualPoint = null;
            if (HasUnsavedChanges) SchedulePdfRecovery();
            return true;
        }
        catch (Exception)
        {
            if (session == _versions) Notice("未能丢弃本机暂存，请重新打开文档。");
            return false;
        }
        finally
        {
            if (session == _versions)
            {
                IsVersionBusy = false;
                NotifyVersions();
            }
        }
    }

    internal async Task<ImageSource?> PreviewVersionAsync(VersionPoint point, int page, CancellationToken token)
    {
        if (_versions is not { Enabled:true } session || _currentDocument == null || _pdfRevision == null ||
            page < 1 || page > point.Pages) return null;
        var input = await session.ReadSnapshotAsync(point, _currentDocument, _pdfRevision.Current, token);
        if (session != _versions || input.Document.EngineDocument == null) return null;
        var size = input.Document.EngineDocument.PageLayouts[page-1].Coordinates.Size;
        var scale = Math.Min(1.25, 1280.0 / Math.Max(size.Height, size.Width));
        return await _pageImageService.RenderPageAsync(input.Document, page, scale, token);
    }

    // Live PDF edits address operators in their original input. When returning
    // to the tip, resume that same graph and its undo stack, not a cold reload
    // of a flattened save that just happens to look identical.
    private sealed record LiveWorkspace(
        PdfDocumentInfo Document, HandwritingDocumentState State, PdfDocumentInfo? Source,
        Task<byte[]>? Content, Stack<EditorHistoryEntry> Undo, Stack<EditorHistoryEntry> Redo,
        EditorHistorySnapshot? Baseline, int Revision, int? Saved, int DraftSteps, bool Dirty,
        Dictionary<int, RecognizedPage> Recognition, Dictionary<(int, Rect), ScanLineDelta> Lines,
        Dictionary<(int,int,Guid),ImageTextState> Pictures, bool Corrections, int Page, int Orientation);

    private LiveWorkspace CaptureWorkspace() => new(_currentDocument!, BuildHandwritingDocumentState() with
        { TextStudio = _studio }, _editSource, _editedContent, _editorUndoStack, _editorRedoStack,
        _editorHistoryBaseline, _contentRevision, _savedContentRevision, _draftStepCount, _hasUnsavedChanges,
        new(_recognizedPages), new(_editedScanLines), new(_pictureText), _hasCorrectionHistory, CurrentPageNumber, OcrOrientation);

    private void ResumeWorkspace(LiveWorkspace frame, PdfFileRevision disk)
    {
        ApplyDocument(frame.Document, skipEditableStateLoad:true, editableState:frame.State,
            localDisk:disk, startPage:frame.Page);
        _editSource = frame.Source;
        _editedContent = frame.Content;
        _editorUndoStack = frame.Undo;
        _editorRedoStack = frame.Redo;
        _editorHistoryBaseline = frame.Baseline;
        _contentRevision = frame.Revision;
        _savedContentRevision = frame.Saved;
        _draftStepCount = frame.DraftSteps;
        HasUnsavedChanges = frame.Dirty;
        foreach (var pair in frame.Recognition) _recognizedPages.Add(pair.Key, pair.Value);
        foreach (var pair in frame.Lines) _editedScanLines.Add(pair.Key, pair.Value);
        foreach (var pair in frame.Pictures) _pictureText.Add(pair.Key, pair.Value);
        _hasCorrectionHistory = frame.Corrections;
        NotifyTextSurface();
    }

    private bool IsViewBoundary => _viewing != null && _contentRevision == _viewRevision &&
        _historyMutationTimer?.IsEnabled != true && _historyTransactionDepth == 0 && !HasDraftChanges;
    private bool MaySwitch => (_versions is { CanRead:true } || _openPageHistory != null) &&
        CanShowLocalVersions && !IsVersionBusy &&
        !IsSaving && !IsApplyingEdit && !IsOcrBusy && !IsPageOperationInProgress && !_seekingHistory &&
        _interactiveEditDepth == 0 && _historyTransactionDepth == 0 && _transformStart == null &&
        (!HasUnsavedChanges || IsViewBoundary);

    internal bool CanRestoreVersion(VersionPoint point) => MaySwitch && point != DisplayedVersion &&
        HistoryJournal?.Contains(point) == true;

    private VersionPoint? HistoryVersion(bool undo)
    {
        if (!MaySwitch || HistoryJournal is not { } journal) return null;
        if (_viewing == null)
        {
            if (!undo) return _manualPoint != null && journal.Contains(_manualPoint) ? _manualPoint : null;
            return journal.Saved.Length > 1 ? journal.Saved[^2] : null;
        }
        if (!IsViewBoundary) return null;
        if (_manualPoint == _viewing || _viewing.Draft)
            return undo ? journal.Head : null;
        int index = Array.IndexOf(journal.Saved, _viewing);
        if (index < 0) return undo ? journal.Head : null;
        index += undo ? -1 : 1;
        return index >= 0 && index < journal.Saved.Length ? journal.Saved[index] : null;
    }

    private bool NavigateVersion(bool undo)
    {
        if (HistoryVersion(undo) is not { } point || !CanRestoreVersion(point)) return false;
        ActiveVersionSwitch = SwitchVersionAsync(point, manual:false);
        return true;
    }

    internal Task<bool> RestoreVersionAsync(VersionPoint point) =>
        ActiveVersionSwitch = SwitchVersionAsync(point, manual:true);

    private async Task<bool> SwitchVersionAsync(VersionPoint point, bool manual)
    {
        if (!CanRestoreVersion(point) || _versions is not { } session || _pdfRevision is not { } disk ||
            _currentDocument is not { } template) return false;
        var revision = disk.Current;
        var change = _documentChangeVersion;
        var previouslyViewed = _viewing;
        var working = IsPdfEditing;
        var orientation = OcrOrientation;
        CancelPdfRecovery();
        IsVersionBusy = true;
        try
        {
            await _restoreOcr;
            await ContentPreview;
            if (session != _versions) return false;
            var temporary = _openPageHistory;
            var snapshot = temporary == null
                ? await session.ReadSnapshotAsync(point, template, revision, CancellationToken.None)
                : await temporary.ReadSnapshotAsync(session,point,template,revision,CancellationToken.None);
            if (_versions != session || temporary != _openPageHistory) return false;
            var latest = point == HistoryJournal!.Head;
            var historical = temporary?.Recognition(point);
            var generation = _cacheGeneration;
            if (temporary == null && RememberOcrResults && !latest && _ocrCache is { } currentCache)
            {
                try
                {
                    historical = await currentCache.LoadVersionAsync(point, snapshot.Document.EngineDocument!);
                    if (historical != null)
                        historical = await AlignCachedLabelsAsync(snapshot.Document, historical, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    historical = null;
                    DebugLog.Write($"Historical OCR unavailable ({ex.GetType().Name}).");
                }
                if (!RememberOcrResults || generation != _cacheGeneration) historical = null;
            }
            if (_versions != session || _pdfRevision != disk || disk.Current != revision ||
                _documentChangeVersion != change || HasDraftChanges ||
                IsSaving || IsApplyingEdit || IsOcrBusy || IsPageOperationInProgress || _isEmbeddedWhiteboardDocument)
                return false;
            if (template.FilePath != DocumentPath || IsPdfEditing != working || _historyTransactionDepth != 0 ||
                _interactiveEditDepth != 0 || _transformStart != null || _closePersistenceCompleted) return false;
            FlushPendingHistoryMutation();
            var previous = CaptureWorkspace();
            // Keep the authenticated cache handle. Creating a new one would
            // lose its last-write token and break the next OCR cache save.
            var cache = _ocrCache;
            var remember = RememberOcrResults;
            _applyingVersion = true;
            _editorUndoStack = new();
            _editorRedoStack = new();
            try
            {
                if (latest && _latestWorkspace != null)
                    ResumeWorkspace(_latestWorkspace, disk);
                else
                {
                    ApplyDocument(snapshot.Document, skipEditableStateLoad:true, editableState:snapshot.Annotations,
                        localDisk:disk, startPage:point.Page);
                    if (!latest)
                    {
                        _editSource = snapshot.Document;
                        _editedContent = Task.FromResult(snapshot.Document.EngineDocument!.Content);
                        MarkDocumentDirty(recordHistory:false);
                        ResetEditorHistory();
                        _hasCorrectionHistory = false;
                    }
                }
            }
            catch
            {
                _editorUndoStack = new();
                _editorRedoStack = new();
                ResumeWorkspace(previous, disk);
                throw;
            }
            finally
            {
                _applyingVersion = false;
                OcrOrientation = latest && _latestWorkspace != null ? _latestWorkspace.Orientation : orientation;
                _ocrCachePath = DocumentPath;
                _ocrCache = cache;
                RememberOcrResults = remember;
                if (working && !IsPdfEditing) EnterPdfEditing();
            }
            if (historical != null && (remember || temporary != null))
            {
                OcrOrientation = historical.Orientation;
                AddCachedPages(historical);
                NotifyTextSurface();
                if (working && !HasEditTarget) RequestEditBlocks();
            }
            if (IsPageManagerOpen) RefreshPageManagerItems();
            if (latest)
            {
                _latestWorkspace = null;
                _viewing = null;
                if (previouslyViewed?.Draft == true) session.Unclaim();
                if (manual || _manualPoint != previouslyViewed) _manualPoint = null;
                Notice(temporary == null ? "已回到最新保存点。" : "已回到当前文件的页面布局。", 3600);
            }
            else
            {
                _latestWorkspace ??= previous;
                _viewing = point;
                if (manual) _manualPoint = point;
                else if (_manualPoint != point) _manualPoint = null;
                _viewRevision = _contentRevision;
                if (point.Draft) session.Claim(point);
                Notice(temporary != null ? "页面操作已撤回到工作区。按 Ctrl+Y 重做，保存后才写入文件。"
                    : manual || point.Draft ? "已恢复到工作区，原件未改动。Ctrl+Z 可返回，保存后才写入文件。"
                    : "已撤到较早的保存点。Ctrl+Y 可重做，保存后才写入文件。", 6500);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (session == _versions)
                Notice(ex is InvalidDataException ? ex.Message : "无法完整还原本机版本，已保留当前文件。", 7600);
            return false;
        }
        finally
        {
            if (session == _versions)
            {
                IsVersionBusy = false;
                NotifyVersions();
                if (HasUnsavedChanges && !IsViewBoundary) SchedulePdfRecovery();
            }
        }
    }
}
