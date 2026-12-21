using System.IO;
using System.Security.Cryptography;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class OcrResultCache
{
    // Only when both switches are on. Saved versions copy the primary record.
    // A draft has different PDF bytes and its own authenticated projection.
    // Neither operation may extend the primary record's original expiry.
    private const string VersionExtension = ".ivocr";
    private string Prefix => Convert.ToHexString(_documentId) + ".";
    private string Archived(Guid id) => Path.Combine(_directory, Prefix + id.ToString("N") + VersionExtension);

    private IEnumerable<FileInfo> Archives(bool allDocuments = false)
    {
        if (!Directory.Exists(_directory)) yield break;
        var folder = new DirectoryInfo(_directory);
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        var prefix = Prefix;
        foreach (var file in folder.EnumerateFiles("*" + VersionExtension))
        {
            var name = file.Name;
            if (name.Length == 97 + VersionExtension.Length && name[64] == '.' &&
                name.EndsWith(VersionExtension, StringComparison.OrdinalIgnoreCase) &&
                (allDocuments ? name[..64].All(char.IsAsciiHexDigit) : name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) &&
                Guid.TryParseExact(name.AsSpan(65,32),"N",out _) &&
                !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                yield return file;
        }
    }

    private void ClearArchives()
    {
        foreach (var file in Archives()) file.Delete();
    }

    internal Task ClearArchivedAsync() => Enqueue(() =>
    {
        ClearArchives();
        return true;
    });

    private static bool Valid(FileInfo file) => file.Exists && file.Length is > 0 and <= MaxBytes &&
        !Expired(file) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private bool IsCurrent()
    {
        if (_lastWrite == null || !Valid(new FileInfo(_path))) return false;
        using var stream = File.OpenRead(_path);
        return stream.Length <= MaxBytes && SHA256.HashData(stream).AsSpan().SequenceEqual(_lastWrite);
    }

    internal Task<OcrCacheSnapshot?> LoadVersionAsync(VersionPoint point, PdfEngineDocument input) =>
        Enqueue(() =>
        {
            if (_lastWrite == null || !IsCurrent() || input.IsWriteProtected ||
                input.PageCount != point.Pages || LocalVersionStore.Digest(input.Content) != point.Digest) return null;
            var file = new FileInfo(Archived(point.Id));
            if (!Valid(file)) return null;
            return Load(ArchiveDigest(point), input, file.FullName);
        });

    private static byte[] ArchiveDigest(VersionPoint point)
    {
        var digest = Convert.FromHexString(point.Digest);
        if (!point.Draft) return digest;
        // Do not accept a different draft or a regular record with identical PDF bytes.
        byte[] context = [.. "Inkboard/OCR/draft/1"u8, .. point.Id.ToByteArray(), .. digest];
        return SHA256.HashData(context);
    }

    private void PruneArchives(VersionJournal journal)
    {
        var keep = journal.Saved.SkipLast(1).Select(p => Archived(p.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (journal.Recovery is { } draft) keep.Add(Archived(draft.Id));
        foreach (var old in Archives())
            if (!keep.Contains(old.FullName)) old.Delete();
    }

    private void WriteArchive(Guid id, byte[] ciphertext, DateTime stamp)
    {
        var temp = Path.Combine(_directory, $"{Guid.NewGuid():N}.ivocr.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(ciphertext);
                output.Flush(flushToDisk: true);
            }
            File.SetLastWriteTimeUtc(temp, stamp);
            File.Move(temp, Archived(id), overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal Task StoreDraftAsync(VersionJournal journal, OcrCacheSnapshot snapshot) =>
        Enqueue(() =>
        {
            if (journal.Recovery is not { Draft: true } point || !IsCurrent()) return false;
            var stamp = File.GetLastWriteTimeUtc(_path);
            var bytes = ProtectRecord(ArchiveDigest(point), snapshot, skipUnchanged: false, out _)!;
            if (!IsCurrent()) return false;
            PruneArchives(journal);
            WriteArchive(point.Id, bytes, stamp);
            // Optional draft OCR never takes space away from a live document.
            var primaryBytes = new DirectoryInfo(_directory).EnumerateFiles("*" + Extension)
                .Where(f => f.Name.Length == 64 + Extension.Length && f.Name[..64].All(Uri.IsHexDigit))
                .Sum(f => f.Length);
            TrimArchives(primaryBytes);
            return true;
        });

    internal Task RemoveDraftAsync(VersionPoint point) => Enqueue(() =>
    {
        if (point.Draft)
            foreach (var file in Archives())
                if (string.Equals(file.FullName, Archived(point.Id), StringComparison.OrdinalIgnoreCase))
                    file.Delete();
        return true;
    });

    private void ArchivePrevious(VersionJournal journal, Lazy<byte[]> previous, byte[] next)
    {
        if (journal.Head.Digest != Convert.ToHexString(next) || _lastWrite == null) return;
        try
        {
            PruneArchives(journal);
            if (journal.Saved.Length < 2 || journal.Saved[^2].Digest != Convert.ToHexString(previous.Value) ||
                journal.Saved[^2].Digest == journal.Head.Digest) return;
            var source = new FileInfo(_path);
            if (!Valid(source)) return;
            var stamp = source.LastWriteTimeUtc;
            using var input = File.OpenRead(_path);
            if (input.Length is < 1 or > MaxBytes) return;
            var ciphertext = new byte[input.Length];
            input.ReadExactly(ciphertext);
            if (!SHA256.HashData(ciphertext).AsSpan().SequenceEqual(_lastWrite)) return;
            WriteArchive(journal.Saved[^2].Id, ciphertext, stamp);
        }
        catch (Exception ex)
        {
            // The primary OCR record takes priority over optional history.
            DebugLog.Write($"Skipping historical OCR entry ({ex.GetType().Name}).");
        }
    }

    private void TrimArchives(long total)
    {
        foreach (var file in Archives(allDocuments:true).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (!Valid(file) || total + file.Length > MaxTotal ||
                !File.Exists(Path.Combine(_directory, file.Name[..64]+Extension)))
                file.Delete();
            else total += file.Length;
        }
    }
}
