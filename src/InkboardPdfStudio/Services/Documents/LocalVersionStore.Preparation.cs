using System.Security.Cryptography;

namespace InkboardPdfStudio.Services.Documents;

internal sealed partial class LocalVersionStore
{
    private static int _active;
    private sealed record Pending(Guid Id, string Digest, byte[] Content);

    // In-memory only. No version directory or journal is accessed by this job.
    // Keep the immutable encoded bytes and their digest, not a second plain PDF.
    internal sealed class IdleCopy(LocalVersionStore owner, VersionJournal expected)
    {
        private Task<Pending?>? _job;
        private int _claimed;

        // Starting a save before composition finishes gives the verified
        // transaction readback priority. A job already scheduled retains its
        // reservation. Never cancel a ready copy that the writer can reuse.
        internal void PreferReadback() => Interlocked.Exchange(ref _claimed, 1);

        internal bool Ready => _job is { IsCompletedSuccessfully: true, Result: not null };
        internal Task Completion => _job ?? Task.CompletedTask;

        internal void Start(PreparedPdfBuffer pdf, Func<bool> obsolete)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0 || expected.Recovery != null || obsolete() ||
                !PdfHandwritingPersistenceService.Preparation.SuitableSize(pdf.Length)) return;
            var memory = GC.GetGCMemoryInfo();
            if (memory.MemoryLoadBytes >= memory.HighMemoryLoadThresholdBytes - 512L * 1024 * 1024 ||
                Interlocked.CompareExchange(ref _active, 1, 0) != 0) return;
            try
            {
                _job = Task.Run(() =>
                {
                    byte[]? input = null;
                    try
                    {
                        if (obsolete()) return null;
                        input = pdf.Copy();
                        var digest = Digest(input);
                        if (obsolete() || digest == expected.Head.Digest) return null;
                        var id = Guid.NewGuid();
                        var data = ProtectedData.Protect(input, owner.Salt(BlobName(id)), DataProtectionScope.CurrentUser);
                        return obsolete() || data.Length == 0 ? null : new Pending(id, digest, data);
                    }
                    catch (Exception) { return null; }
                    finally
                    {
                        if (input != null) CryptographicOperations.ZeroMemory(input);
                        Volatile.Write(ref _active, 0);
                    }
                });
            }
            catch (Exception) { Volatile.Write(ref _active, 0); }
        }

        internal bool Matches(LocalVersionStore store, VersionJournal journal) =>
            _job is { } pending && (!pending.IsCompleted || Ready) && ReferenceEquals(owner, store) &&
            journal.JournalId == expected.JournalId && journal.Head.Id == expected.Head.Id &&
            journal.Recovery == null && expected.Recovery == null;

        internal (Guid Id, byte[] Content)? Read(string digest)
        {
            if (_job?.GetAwaiter().GetResult() is { } saved && saved.Digest == digest)
                return (saved.Id, saved.Content);
            return null;
        }
    }

    // The save worker owns this reservation. It has no rights to create a file
    // or advance a journal. At most one extra protection operation at a time.
    internal sealed class Reservation(LocalVersionStore owner, VersionJournal expected)
    {
        private IdleCopy? _idle;
        private Task<byte[]?>? _job;
        private PdfFileRevision.Checkpoint? _source;
        private readonly Guid _id = Guid.NewGuid();
        internal bool Used { get; private set; }
        internal bool UsedIdle { get; private set; }
        private Task _digest = Task.CompletedTask;
        internal Task Completion => _idle is { } idle
            ? Task.WhenAll(idle.Completion, _digest) : _job ?? Task.CompletedTask;
        internal void Offer(IdleCopy candidate)
        {
            if (!Used && _job == null && _source == null && candidate.Matches(owner, expected)) _idle = candidate;
        }

        // The prospective readback is private to the transaction. Verification
        // and protection both read it, and neither is allowed to mutate it.
        internal void Start(PdfFileRevision.Checkpoint source)
        {
            if (_job != null || _source != null || source.Bytes is not { Length: >= 4 * 1024 * 1024 and <= PdfFileRevision.MaxComparisonBytes } bytes)
                return;
            if (_idle != null)
            {
                // A separate readback is always hashed, even on a cache hit.
                // Let this overlap the file flush and PDF verification. No
                // protection slot is owned here, even if scheduling fails.
                _source = source;
                try
                {
                    _digest = Task.Run(() =>
                    {
                        try { _ = source.Digest.Value; }
                        catch (Exception) { /* The save worker reads the same Lazy again. */ }
                    });
                }
                catch (Exception) { /* Lazy.Value will run on the save worker. */ }
                return;
            }
            try
            {
                var memory = GC.GetGCMemoryInfo();
                if (memory.MemoryLoadBytes > memory.HighMemoryLoadThresholdBytes - 192L * 1024 * 1024 ||
                    Interlocked.CompareExchange(ref _active, 1, 0) != 0) return;
                _source = source;
                _job = Task.Run(() =>
                {
                    try
                    {
                        _ = source.Digest.Value;
                        return ProtectedData.Protect(bytes, owner.Salt(BlobName(_id)), DataProtectionScope.CurrentUser);
                    }
                    catch (Exception) { return null; }
                    finally { Volatile.Write(ref _active, 0); }
                });
            }
            catch (Exception)
            {
                if (_source != null) Volatile.Write(ref _active, 0);
                _source = null;
            }
        }

        // Only after the PDF replacement, the usual locked journal comparison
        // and a second independent digest of the actual saved bytes.
        internal (Guid Id, byte[] Content)? Take(LocalVersionStore store, VersionJournal current, byte[] data, string digest)
        {
            if (Used || _source is not { } source || !ReferenceEquals(store, owner) ||
                current.JournalId != expected.JournalId || current.Head.Id != expected.Head.Id ||
                current.Recovery?.Id != expected.Recovery?.Id ||
                !ReferenceEquals(source.Bytes, data) || Convert.ToHexString(source.Digest.Value) != digest) return null;
            if (_idle != null)
            {
                if (!_idle.Matches(store, current) || _idle.Read(digest) is not { } cached) return null;
                Used = UsedIdle = true;
                return cached;
            }
            if (_job?.GetAwaiter().GetResult() is not { Length: > 0 } encoded) return null;
            Used = true;
            return (_id, encoded);
        }
    }
}
