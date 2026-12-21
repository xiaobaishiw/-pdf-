using System.IO;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private ReviewAgainCache? _againCache;
    private string? _againPath;
    private Lazy<byte[]>? _againRevision;
    private long _confirmedAgain;
    private Task? _againOpening;
    private bool _againLocked;
    private bool _againPending;
    private bool _againStored;
    private long _againOperation;

    internal event EventHandler? AgainPreferenceChanged;
    internal bool RememberAgain { get; private set; }
    internal bool HasOldAgainRecord { get; private set; }
    internal bool CanRememberAgain => _againCache != null && !_againLocked && _viewing == null &&
        string.Equals(_againPath, DocumentPath, StringComparison.OrdinalIgnoreCase);
    internal string AgainStatus { get; private set; } = "";
    internal Task<bool> ActiveAgainWrite { get; private set; } = Task.FromResult(true);

    private void ResetAgainList()
    {
        ++_againOperation;
        _again.Changed -= SaveAgainChange;
        _again = new();
        _againCache = null;
        _againOpening = null;
        _againPath = null;
        _againRevision = null;
        _againPending = _againStored = _againLocked = RememberAgain = HasOldAgainRecord = false;
        AgainStatus = "";
        ActiveAgainWrite = Task.FromResult(true);
    }

    private void AgainState(string status)
    {
        AgainStatus = status;
        AgainPreferenceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrackAgainRevision()
    {
        if (!IsPdfDocument || IsSampleDocument || _pdfRevision == null ||
            _currentDocument?.EngineDocument is not { IsWriteProtected: false } ||
            !Path.IsPathFullyQualified(DocumentPath)) return;
        _againPath = DocumentPath;
        _againRevision = _pdfRevision.Snapshot;
    }

    // Opening a document captures a lazy revision, without a disk lookup.
    // Read the actual record only for review or a verified save.
    private Task OpenAgainListAsync()
    {
        if (_againOpening != null)
        {
            if (_againPending && !HasUnsavedChanges && !IsSaving && RememberAgain) SaveAgainChange();
            return _againOpening;
        }
        if (!IsPdfDocument || IsSampleDocument || _pdfRevision == null || _viewing != null ||
            _currentDocument?.EngineDocument is not { IsWriteProtected: false } ||
            !Path.IsPathFullyQualified(DocumentPath)) return Task.CompletedTask;
        TrackAgainRevision();
        _again.Changed += SaveAgainChange;
        _againCache = new ReviewAgainCache(DocumentPath);
        return _againOpening = RestoreAgainAsync(_againCache, _pdfRevision.Snapshot);
    }

    private async Task RestoreAgainAsync(ReviewAgainCache storage, Lazy<byte[]> revision)
    {
        try
        {
            var record = await storage.LoadAsync(revision);
            if (storage != _againCache) return;
            if (record.Status == ReviewAgainCache.State.Ready)
            {
                RememberAgain = _againStored = true;
                _again.Load(record.Keys);
                AgainState("");
                // Saving while the record was being read has already passed
                // the normal save hook. Reconcile only the same open tab.
                if (_pdfRevision != null && !ReferenceEquals(_pdfRevision.Snapshot, revision))
                    ObserveSavedAgainList();
            }
            else if (record.Status != ReviewAgainCache.State.None)
            {
                HasOldAgainRecord = true;
                AgainState(record.Status switch
                {
                    ReviewAgainCache.State.Different => "文件版本已变，未沿用旧清单。",
                    ReviewAgainCache.State.Expired => "本机清单已过期。",
                    _ => "本机清单无法核对，未使用。"
                });
            }
        }
        catch (Exception)
        {
            if (storage != _againCache) return;
            _againLocked = true;
            AgainState("暂时无法读取本机清单。本次仍可复习。");
        }
    }

    internal Task<bool> SetRememberAgainAsync(bool enabled)
    {
        if (!CanRememberAgain || _againOpening?.IsCompleted != true) return Task.FromResult(false);
        if (RememberAgain == enabled && (enabled || !HasOldAgainRecord)) return ActiveAgainWrite;
        RememberAgain = enabled;
        if (!enabled)
        {
            _againPending = false;
            return ActiveAgainWrite = WriteAgainAsync(remove: true);
        }
        SaveAgainChange();
        return ActiveAgainWrite;
    }

    private async Task<bool> CarryAgainAsync(Lazy<byte[]> prior, Lazy<byte[]> current)
    {
        var version = _documentVersion;
        try
        {
            var storage = _againCache ?? new ReviewAgainCache(DocumentPath);
            return await storage.CarryForwardAsync(prior, current);
        }
        catch (Exception)
        {
            if (version == _documentVersion) AgainState("本机清单未能随文档更新，原记录已保留。");
            return false;
        }
    }

    private void ObserveSavedAgainList()
    {
        if (_againPath == null || _pdfRevision == null || _viewing != null) return;
        // A relocated PDF is a distinct local path, with its own consent.
        if (!string.Equals(_againPath, DocumentPath, StringComparison.OrdinalIgnoreCase))
        {
            ResetAgainList();
            TrackAgainRevision();
            ReviewContentChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        var prior = _againRevision;
        var current = _againRevision = _pdfRevision.Snapshot;
        if (prior != null && !ReferenceEquals(prior, current) &&
            (_againCache == null || RememberAgain && _againStored && HasUnsavedChanges && !_againLocked))
        {
            ActiveAgainWrite = CarryAgainAsync(prior, current);
        }
        if (RememberAgain) SaveAgainChange(afterSave: true);
    }

    private void SaveAgainChange() => SaveAgainChange(afterSave: false);
    private void SaveAgainChange(bool afterSave)
    {
        if (!RememberAgain || !CanRememberAgain || _pdfRevision == null) return;
        if (HasUnsavedChanges || !afterSave && IsSaving)
        {
            _againPending = true;
            AgainState("保存文档后更新本机清单。");
            return;
        }
        _againPending = false;
        ActiveAgainWrite = WriteAgainAsync(remove: false);
    }

    private async Task<bool> WriteAgainAsync(bool remove)
    {
        if (_againCache is not { } storage || _pdfRevision == null) return false;
        var change = ++_againOperation;
        var keys = remove ? [] : _again.Snapshot();
        var revision = _pdfRevision.Snapshot;
        try
        {
            if (remove) await storage.ForgetAsync();
            else await storage.SaveAsync(revision, keys);
            if (storage == _againCache)
            {
                if (change > _confirmedAgain)
                {
                    _confirmedAgain = change;
                    _againStored = !remove;
                }
                if (change == _againOperation)
                {
                    HasOldAgainRecord = false;
                    AgainState(_againPending ? "保存文档后更新本机清单。" : "");
                }
            }
            return true;
        }
        catch (Exception error)
        {
            if (storage != _againCache || change != _againOperation) return false;
            if (error is ReviewAgainCache.Conflict)
            {
                _againLocked = true;
                RememberAgain = false;
                AgainState("其他窗口更新了本机清单。已暂停写入，重新打开文档后可读取。");
            }
            else
            {
                RememberAgain = _againStored;
                AgainState(remove ? "未能删除本机清单。请检查文件夹权限后重试。" :
                    "未能更新本机清单。请检查磁盘空间和文件夹权限。");
            }
            return false;
        }
    }
}
