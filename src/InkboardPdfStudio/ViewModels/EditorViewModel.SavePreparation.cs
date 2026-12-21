using System.Windows.Threading;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using Preparation = InkboardPdfStudio.Services.Documents.PdfHandwritingPersistenceService.Preparation;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private DispatcherTimer? _prepareTimer;
    private Preparation? _preparedSave;
    internal bool SavePreparationReady => _preparedSave?.Ready == true;
    internal bool VersionPreparationReady => _preparedSave?.VersionReady == true;

    // Coalesce apply, undo and redo on the dispatcher. Never start an edit,
    // close a gesture, create a checkpoint or touch the file from this timer.
    private void QueueSavePreparation(int length)
    {
        if (!Preparation.SuitableSize(length) || IsSaving || _handwritingPersistenceService is not PdfHandwritingPersistenceService ||
            SynchronizationContext.Current is not DispatcherSynchronizationContext ||
            !_studio.Boxes.Any(box => box.Modified)) return;
        if (_prepareTimer == null)
        {
            _prepareTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
            _prepareTimer.Tick += OnPrepareSave;
        }
        _prepareTimer.Interval = TimeSpan.FromMilliseconds(750);
        _prepareTimer.Start();
    }

    private void OnPrepareSave(object? sender, EventArgs args)
    {
        _prepareTimer!.Stop();
        if (_preparedSave != null)
        {
            DiscardSavePreparation();
            return;
        }
        try
        {
            if (!IsPdfDocument || !HasUnsavedChanges || HasDraftChanges || IsSaving || IsApplyingEdit ||
                IsPageOperationInProgress || _viewing != null || IsVersionBusy || _isEmbeddedWhiteboardDocument ||
                IsOcrBusy || IsExporting || _interactiveEditDepth != 0 || _historyTransactionDepth != 0 ||
                _transformStart != null || _draftSave != null || DocumentLayers.Count != 0 ||
                _pageImageAnnotations.Values.Any(images => images.Count != 0) || _studio.Marks.Count != 0 ||
                !CanShareInkForSave()) return;
            var memory = GC.GetGCMemoryInfo();
            if (memory.MemoryLoadBytes > memory.HighMemoryLoadThresholdBytes - 256L * 1024 * 1024) return;
            var history = _versions is { Enabled: true, Journal: { Recovery: null } journal } versions &&
                memory.MemoryLoadBytes < memory.HighMemoryLoadThresholdBytes - 512L * 1024 * 1024
                ? new LocalVersionStore.IdleCopy(versions.Store, journal) : null;
            _preparedSave = Preparation.Start(ForPdfWrite(BuildHandwritingDocumentState()), TotalPages, history);
            if (_preparedSave == null) return;
            _prepareTimer.Interval = TimeSpan.FromSeconds(60);
            _prepareTimer.Start();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Skipped idle PDF preparation ({ex.GetType().Name}).");
        }
    }

    // Speculation must not force WPF to encode a large collection on the UI thread.
    private bool CanShareInkForSave()
    {
        long total = 0;
        foreach (var (page, strokes) in _pageInkStrokes)
        {
            if (strokes.Count == 0) continue;
            if (!TryGetDocumentPageLayoutMetrics(page, out var w, out var h) && !TryGetPageLayoutMetrics(page, out w, out h) ||
                !InkSnapshotCache.CanShare(strokes, page, w, h)) return false;
            total += strokes.Count;
        }
        return total >= 100;
    }

    private Preparation? TakeSavePreparation()
    {
        _prepareTimer?.Stop();
        var item = _preparedSave;
        // If assembly is still in progress, do not allocate another full
        // copy for history. The imminent transaction will read it anyway.
        item?.PreferReadback();
        _preparedSave = null;
        return item;
    }

    private void DiscardSavePreparation() => TakeSavePreparation()?.Discard();
}
