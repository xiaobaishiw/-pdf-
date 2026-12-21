using System.IO;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class OcrResultCache
{
    // These tickets live only while an opted-in PDF is being saved. Closing
    // a tab disposes its UI, not the in-flight PDF write or its OCR snapshot.
    private static readonly HashSet<PendingSave> InFlight = [];
    private int _cleared;

    internal PendingSave CaptureSave(string path, PdfFileRevision revision, Task<OcrCacheSnapshot?> snapshot)
    {
        var pending = new PendingSave(this, path, revision, snapshot, Volatile.Read(ref _cleared));
        lock (QueueLock) InFlight.Add(pending);
        return pending;
    }

    internal static Task BeforeReopenAsync(string path)
    {
        lock (QueueLock)
        {
            if (InFlight.Count == 0) return Task.CompletedTask;
            var fullPath = Path.GetFullPath(path);
            return Task.WhenAll(InFlight.Where(p => p.Matches(fullPath)).Select(p => p.Written));
        }
    }

    internal sealed class PendingSave(OcrResultCache cache, string path, PdfFileRevision revision,
        Task<OcrCacheSnapshot?> snapshot, int cleared) : IDisposable
    {
        private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Lazy<byte[]> _before = revision.Snapshot;
        internal bool Matches(string? other) => string.Equals(path, other, StringComparison.OrdinalIgnoreCase);
        internal Task Written => _written.Task;
        internal Task<bool> Stored { get; private set; } = Task.FromResult(true);
        internal OcrCacheSnapshot? Snapshot => snapshot.IsCompletedSuccessfully ? snapshot.Result : null;
        internal OcrResultCache Cache => cache;

        // Only the verified original-file transaction can advance the revision.
        // A redirected copy, failed save or explicit Clear never opts a file in.
        internal void Commit(string target, VersionJournal? versions = null)
        {
            var accepted = revision.Snapshot;
            if (!Matches(target) || ReferenceEquals(accepted, _before) || Volatile.Read(ref cache._cleared) != cleared)
                return;
            Stored = StoreAcceptedAsync(accepted, versions);
        }

        private async Task<bool> StoreAcceptedAsync(Lazy<byte[]> accepted, VersionJournal? versions)
        {
            try
            {
                await cache.StoreAsync(accepted, snapshot, enable:false, versions, _before).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                DebugLog.Write($"OCR cache update after PDF save failed ({ex.GetType().Name}).");
                return false;
            }
        }

        public void Dispose()
        {
            // Commit already queued the cache write. Any subsequent LoadAsync
            // is ordered after that write, without waiting for the dispatcher.
            lock (QueueLock) InFlight.Remove(this);
            _written.TrySetResult();
        }
    }
}
