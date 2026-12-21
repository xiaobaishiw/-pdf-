using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Ocr;

namespace InkboardPdfStudio.Services.Documents;

// A tab-local history for page operations when the user hasn't opted into
// local versions. Reuse exact, already verified PDF bytes. No disk cache,
// no file handles or back-references to a previous editor/visual tree.
internal sealed class TemporaryPageHistory
{
    private const long PreviousBytesLimit = 64L * 1024 * 1024;
    private const int PreviousAtomsLimit = 120_000;
    private readonly Guid _id = Guid.NewGuid();
    private sealed record Entry(VersionPoint Point, byte[] Pdf, OcrCacheSnapshot? Recognition, int Atoms);
    private readonly List<Entry> _entries = [];
    internal VersionJournal Journal { get; private set; } = null!;

    private static Entry Frame(byte[] pdf, string hash, int page, int count, OcrCacheSnapshot? ocr)
    {
        long atoms = 0;
        if (ocr != null)
        {
            foreach (var result in ocr.Pages.Values)
            {
                atoms += result.Lines.Sum(l => (long)l.Atoms.Count);
                atoms += result.Inserted.Sum(pic => pic.LocalLines.Sum(l => (long)l.Atoms.Count));
                if (atoms > PreviousAtomsLimit) break;
            }
        }
        var point = new VersionPoint(Guid.NewGuid(),hash,pdf.Length,
            DateTimeOffset.UtcNow,Math.Clamp(page,1,count),count,false);
        return atoms > PreviousAtomsLimit ? new(point,pdf,null,0) : new(point,pdf,ocr,(int)atoms);
    }

    private void Update()
    {
        while (_entries.Count > 2 && (_entries.Count > LocalVersionStore.MaxPoints ||
               _entries.SkipLast(1).Sum(p => p.Point.Length) > PreviousBytesLimit))
            _entries.RemoveAt(0);
        long kept = 0;
        for (int i = _entries.Count-1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (kept + entry.Atoms > PreviousAtomsLimit)
                _entries[i] = entry with { Recognition=null, Atoms=0 };
            else kept += entry.Atoms;
        }
        Journal = new(_id,_entries.Select(e => e.Point).ToArray(),null);
    }

    internal static TemporaryPageHistory? AfterPageChange(TemporaryPageHistory? history,
        PdfFileRevision.Checkpoint before, int page, int count, OcrCacheSnapshot recognition,
        PdfFileRevision.Checkpoint after, int target, int pages)
    {
        if (before.Bytes == null || after.Bytes == null) return null;
        if (before.Digest.Value.AsSpan().SequenceEqual(after.Digest.Value)) return history;
        history ??= new();
        var old = Frame(before.Bytes,Convert.ToHexString(before.Digest.Value),page,count,recognition);
        if (history._entries.Count != 0)
        {
            if (history.Journal.Head.Digest != old.Point.Digest) history._entries.Clear();
            else history._entries.RemoveAt(history._entries.Count-1);
        }
        history._entries.Add(old);
        history._entries.Add(Frame(after.Bytes,Convert.ToHexString(after.Digest.Value),target,pages,null));
        history.Update();
        return history;
    }

    // A normal save replaces the current tip. Saving an earlier page layout
    // explicitly creates a new step so an accidental restore can be reversed.
    internal TemporaryPageHistory? AfterSave(PdfFileRevision.Checkpoint current, int page, int count,
        OcrCacheSnapshot? priorTip)
    {
        if (current.Bytes == null) return null;
        if (ReferenceEquals(_entries[^1].Pdf, current.Bytes)) return this;
        var updated = Frame(current.Bytes,Convert.ToHexString(current.Digest.Value),page,count,null);
        if (Journal.Head.Digest == updated.Point.Digest) return this;
        if (priorTip != null)
        {
            var old = _entries[^1];
            _entries[^1] = Frame(old.Pdf,old.Point.Digest,old.Point.Page,old.Point.Pages,priorTip);
            _entries.Add(updated);
        }
        else _entries[^1] = updated;
        Update();
        return this;
    }

    internal void ClearRecognition()
    {
        for (int i = 0; i < _entries.Count; i++)
            _entries[i] = _entries[i] with { Recognition=null, Atoms=0 };
    }

    internal OcrCacheSnapshot? Recognition(VersionPoint point) =>
        _entries.FirstOrDefault(entry => entry.Point == point)?.Recognition;

    internal Task<LocalPdfSnapshot> ReadSnapshotAsync(LocalVersionSession session, VersionPoint point,
        PdfDocumentInfo template, PdfFileRevision.Checkpoint disk, CancellationToken token)
    {
        var entry = _entries.FirstOrDefault(entry => entry.Point == point) ?? throw new InvalidDataException();
        return session.OpenVerifiedAsync(point, template, disk, Journal.Head.Digest, entry.Pdf, token);
    }
}
