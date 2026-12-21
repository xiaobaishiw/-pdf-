using System.IO;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Ocr;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private OcrResultCache? _ocrCache;
    private CancellationTokenSource? _aligningLabels;
    private string? _ocrCachePath;
    private long _cacheGeneration;
    private bool _rememberOcr;
    private long _toolChoiceVersion;
    private Task<OcrCacheSnapshot?>? _openingOcr;
    private Task _restoreOcr = Task.CompletedTask;

    public Task ActiveOcrCache { get; private set; } = Task.CompletedTask;
    internal Task OcrRestore => _restoreOcr;
    public int RememberedPageCount => _recognizedPages.Count;
    public bool RememberOcrResults
    {
        get => _rememberOcr;
        private set => SetProperty(ref _rememberOcr, value);
    }

    public bool CanRememberOcr => _ocrCache is not null && _restoreOcr.IsCompleted &&
        (RememberOcrResults || !HasUnsavedChanges && !IsSaving && !IsPageOperationInProgress);

    public bool HasStoredOcr => RememberOcrResults || _ocrCache?.Exists == true;

    public string OcrCacheHint => _ocrCache == null ? "当前文件不支持本机记录。加密或带签名的文件只在内存中识别。" :
        !_restoreOcr.IsCompleted ? "正在检查本机记录" :
        !CanRememberOcr ? "请先保存当前修改，再开启本机记录。" :
        RememberOcrResults ? "取消勾选会删除此文件、保存点和暂存的识别记录。当前打开的结果仍可使用。" :
        "仅此文件。识别和校对结果由当前 Windows 用户加密保存，30 天后失效。开启本机版本时，保存点和暂存也会保留对应结果。";

    private void ResetOcrCache()
    {
        ++_cacheGeneration;
        _aligningLabels?.Cancel();
        _aligningLabels?.Dispose();
        _aligningLabels = null;
        _ocrCache = null;
        _openingOcr = null;
        _ocrCachePath = null;
        RememberOcrResults = false;
        _restoreOcr = ActiveOcrCache = Task.CompletedTask;
    }

    private void BeginOcrRestore()
    {
        if (!IsPdfDocument || IsSampleDocument || _pdfRevision == null ||
            _currentDocument?.EngineDocument is not { IsWriteProtected: false } engine ||
            !Path.IsPathFullyQualified(DocumentPath)) return;
        _ocrCachePath = DocumentPath;
        _ocrCache = new OcrResultCache(DocumentPath);
        _openingOcr = _ocrCache.LoadAsync(_pdfRevision.Snapshot, engine);
        _restoreOcr = ActiveOcrCache = RestoreOcrAsync(_ocrCache, _openingOcr, ++_cacheGeneration);
    }

    private async Task RestoreOcrAsync(OcrResultCache cache, Task<OcrCacheSnapshot?> read, long generation)
    {
        var orientation = OcrOrientation;
        var toolChoice = _toolChoiceVersion;
        var notice = _noticeGeneration;
        try
        {
            var result = await read;
            if (generation != _cacheGeneration || _ocrCache != cache) return;
            if (result == null)
            {
                if (cache.Exists && notice == _noticeGeneration)
                    Notice("本机记录与当前文件不匹配或已损坏。请重新识别并开启本机记录。", 6500);
                return;
            }
            if (_currentDocument is not { } document) return;
            _aligningLabels = new();
            var ready = await AlignCachedLabelsAsync(document, result, _aligningLabels.Token);
            if (generation != _cacheGeneration || _ocrCache != cache) return;
            // Keep _openingOcr available to Ctrl+S until *all* pages are ready.
            // A save during alignment must never replace the cache with a prefix.
            if (OcrOrientation == orientation) OcrOrientation = ready.Orientation;
            AddCachedPages(ready);
            RememberOcrResults = true;
            if (_recognizedPages.Count != 0)
            {
                NotifyTextSurface();
                if (!IsPdfEditing && !IsChoosingOcrArea && !HasUnsavedChanges && !HasEditableSelection &&
                    toolChoice == _toolChoiceVersion && InputTool == SelectedTool &&
                    SelectedTool != EditorToolKind.Select && HasAdditionalText(CurrentPageNumber))
                    ToggleSelectionTool();
                if (notice == _noticeGeneration && !IsOcrBusy && !IsPdfEditing)
                    Notice($"已从本机恢复 {_recognizedPages.Count} 页识别结果", 3200);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"OCR cache read skipped ({ex.GetType().Name}).");
        }
        finally
        {
            if (_openingOcr == read) _openingOcr = null;
        }
    }

    private static async Task<OcrCacheSnapshot> AlignCachedLabelsAsync(Models.PdfDocumentInfo document,
        OcrCacheSnapshot result, CancellationToken token)
    {
        Dictionary<int,RecognizedPage>? adjusted = null;
        foreach (var (number, page) in result.Pages)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var aligned = await OcrLabelGaps.FromCacheAsync(document, number, page, token).ConfigureAwait(false);
                if (ReferenceEquals(aligned, page)) continue;
                adjusted ??= new(result.Pages);
                adjusted[number] = aligned;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { DebugLog.Write($"OCR label alignment skipped ({ex.GetType().Name})."); }
        }
        return adjusted == null ? result : result with { Pages=adjusted };
    }

    private void AddCachedPages(OcrCacheSnapshot snapshot)
    {
        foreach (var (number, page) in snapshot.Pages)
            if (MatchesInput(page, GetOcrImages(number), page.Orientation) && _recognizedPages.TryAdd(number, page))
                InvalidateTextIndex(number);
    }

    public Task<bool> SetRememberOcrAsync(bool enabled)
    {
        if (_ocrCache is null || enabled && (!CanRememberOcr || IsOcrBusy || IsPdfEditing))
        {
            Notice(OcrCacheHint);
            return Task.FromResult(false);
        }
        if (!enabled) return ForgetStoredOcr(clearSession: false);
        if (RememberOcrResults) return Task.FromResult(true);
        RememberOcrResults = true;
        return SaveOcrSnapshot(enable: true);
    }

    private OcrCacheSnapshot CaptureOcrSnapshot(PdfStudioState? pending = null)
    {
        // Freeze the dictionary on the UI thread. Later corrections replace whole
        // page records and cannot change the snapshot captured for a pending save.
        var pages = _recognizedPages.Where(kv => MatchesInput(kv.Value, GetOcrImages(kv.Key), kv.Value.Orientation))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        if (pending != null && (!ReferenceEquals(_studio.ImagePlacements, pending.ImagePlacements) ||
            !ReferenceEquals(_studio.ScanChanges, pending.ScanChanges)))
            UpdateRecognitionGeometry(_studio, pending, pages, new(_editedScanLines), new(_pictureText));
        return new(OcrOrientation, pages);
    }

    private OcrResultCache.PendingSave? CaptureOcrForSave()
    {
        if (_ocrCache == null || _pdfRevision == null ||
            !string.Equals(_ocrCachePath, DocumentPath, StringComparison.OrdinalIgnoreCase)) return null;
        // A quick Ctrl+S can beat the UI continuation of the first cache read.
        // Only a successfully authenticated, opted-in record may be carried over.
        var snapshot = RememberOcrResults ? Task.FromResult<OcrCacheSnapshot?>(CaptureOcrSnapshot()) : _openingOcr;
        return snapshot == null ? null : _ocrCache.CaptureSave(DocumentPath, _pdfRevision, snapshot);
    }

    private void ObserveSavedOcr(OcrResultCache.PendingSave? pending)
    {
        // A correction or recognition can finish during the write. Only refresh
        // from live data when the editor still represents the saved revision.
        if (pending == null || pending.Cache != _ocrCache ||
            RememberOcrResults && pending.Snapshot is { } saved &&
            (saved.Orientation != OcrOrientation || saved.Pages.Count != _recognizedPages.Count ||
             _recognizedPages.Any(p => !saved.Pages.TryGetValue(p.Key, out var previous) ||
                 !ReferenceEquals(p.Value, previous))))
        {
            _ = SaveOcrSnapshot(afterSave: true);
            return;
        }
        ActiveOcrCache = ObserveAsync(_cacheGeneration);
        async Task ObserveAsync(long generation)
        {
            await _restoreOcr;
            if (!await pending.Stored && generation == _cacheGeneration && RememberOcrResults)
            {
                RememberOcrResults = false;
                Notice("PDF 已保存，本机识别记录未更新。当前识别结果仍可用。", 7000);
            }
        }
    }

    private Task<bool> SaveOcrSnapshot(bool enable = false, bool afterSave = false)
    {
        if (!RememberOcrResults || _ocrCache is null || _pdfRevision is null ||
            !string.Equals(_ocrCachePath, DocumentPath, StringComparison.OrdinalIgnoreCase) ||
            HasUnsavedChanges || (!afterSave && (IsSaving || IsPageOperationInProgress)))
            return Task.FromResult(false);

        var task = WriteAsync(_ocrCache, _pdfRevision.Snapshot, CaptureOcrSnapshot(), ++_cacheGeneration);
        ActiveOcrCache = task;
        return task;

        async Task<bool> WriteAsync(OcrResultCache cache, Lazy<byte[]> digest, OcrCacheSnapshot snapshot, long generation)
        {
            try
            {
                await cache.StoreAsync(digest, snapshot, enable);
                if (generation == _cacheGeneration && enable)
                    Notice("已开启本机记录。下次打开这份 PDF 可直接使用识别结果。", 5000);
                return true;
            }
            catch (Exception ex)
            {
                DebugLog.Write($"OCR cache write failed ({ex.GetType().Name}).");
                if (generation == _cacheGeneration)
                {
                    RememberOcrResults = false;
                    Notice("本机记录未更新，当前识别结果仍可用。请检查磁盘空间或重新开启本机记录。", 7000);
                }
                return false;
            }
        }
    }

    private Task<bool> ForgetStoredOcr(bool clearSession)
    {
        if (_ocrCache == null) return Task.FromResult(false);
        var enabled = RememberOcrResults;
        _openingOcr = null;
        RememberOcrResults = false;
        var task = DeleteAsync(_ocrCache, ++_cacheGeneration);
        ActiveOcrCache = task;
        return task;

        async Task<bool> DeleteAsync(OcrResultCache cache, long generation)
        {
            try
            {
                await cache.RemoveAsync();
                if (generation == _cacheGeneration)
                    Notice(clearSession ? "已清除本文件的识别结果和本机记录" : "已删除本机记录。当前识别结果仍可使用。");
                return true;
            }
            catch (Exception ex)
            {
                DebugLog.Write($"OCR cache removal failed ({ex.GetType().Name}).");
                if (generation == _cacheGeneration)
                {
                    RememberOcrResults = enabled;
                    Notice("本机记录删除失败，请检查文件夹权限后重试。", 7000);
                }
                return false;
            }
        }
    }
}
