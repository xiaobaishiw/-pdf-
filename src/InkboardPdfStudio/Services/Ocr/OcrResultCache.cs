using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed record OcrCacheSnapshot(int Orientation, IReadOnlyDictionary<int, RecognizedPage> Pages);

/// <summary>One opt-in record per local document. No PDF data, filenames or text in the clear.</summary>
internal sealed partial class OcrResultCache
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private const int MaxTotal = 256 * 1024 * 1024;
    private const int MaxDocuments = 128;
    private const string Extension = ".ibocr";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly object QueueLock = new();
    private static Task _tail = Task.CompletedTask;
    private static readonly Lazy<byte[]> ModelId = new(ComputeModelId);
    private readonly string _directory;
    private readonly byte[] _documentId;
    private readonly string _path;
    private byte[]? _lastWrite;
    private byte[]? _lastFingerprint;
    private static byte[] Fingerprint(byte[] revision, ReadOnlySpan<byte> compressed)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(revision);
        digest.AppendData(compressed);
        return digest.GetHashAndReset();
    }

    public OcrResultCache(string path)
    {
        _directory = AppContext.GetData("Inkboard.OcrCachePath") as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InkboardPdfStudio", "OcrCache");
        _documentId = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
        _path = Path.Combine(_directory, Convert.ToHexString(_documentId) + Extension);
    }

    public bool Exists => File.Exists(_path);

    public static bool FinishPendingWrites(TimeSpan timeout)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        Task pending;
        lock (QueueLock) pending = Task.WhenAll(InFlight.Select(p => p.Written));
        if (!pending.Wait(timeout)) return false;
        Task work;
        lock (QueueLock) work = _tail;
        var remaining = timeout - started.Elapsed;
        return work.IsCompleted || remaining > TimeSpan.Zero && work.Wait(remaining);
    }

    // Preserve click order even across tabs. In particular an in-flight write must
    // finish before a clear or immediate reopen. No operation waits for the UI.
    private static Task<T> Enqueue<T>(Func<T> work)
    {
        lock (QueueLock)
        {
            var next = _tail.ContinueWith(_ => work(), CancellationToken.None,
                TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
            _tail = next.ContinueWith(_ => { }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return next;
        }
    }

    public Task<OcrCacheSnapshot?> LoadAsync(Lazy<byte[]> digest, PdfEngineDocument document)
    {
        lock (QueueLock)
        {
            if (_tail.IsCompleted && !Exists) return Task.FromResult<OcrCacheSnapshot?>(null);
            return Enqueue(() => Exists ? Load(digest.Value, document) : null);
        }
    }

    public Task StoreAsync(Lazy<byte[]> digest, OcrCacheSnapshot snapshot, bool enable,
        VersionJournal? versions = null, Lazy<byte[]>? previous = null) =>
        StoreAsync(digest, Task.FromResult<OcrCacheSnapshot?>(snapshot), enable, versions, previous);

    private Task StoreAsync(Lazy<byte[]> digest, Task<OcrCacheSnapshot?> record, bool enable,
        VersionJournal? versions, Lazy<byte[]>? previous) =>
        Enqueue(() =>
        {
            // This is a frozen UI snapshot or a load already ahead of us on
            // the same queue. Never wait on the dispatcher during a PDF save.
            if (!record.IsCompletedSuccessfully || record.Result is not { } snapshot) return false;
            // If another tab cleared or replaced this record, don't resurrect it.
            if (enable) ClearArchives();
            else
            {
                if (!IsCurrent()) throw new IOException();
                if (versions != null && previous != null) ArchivePrevious(versions, previous, digest.Value);
            }
            Store(digest.Value, snapshot, enable);
            return true;
        });

    public Task RemoveAsync()
    {
        Interlocked.Increment(ref _cleared);
        return Enqueue(() =>
        {
            ClearArchives();
            try { File.Delete(_path); }
            catch (DirectoryNotFoundException) { }
            _lastWrite = null;
            _lastFingerprint = null;
            return true;
        });
    }

    private static byte[] ComputeModelId()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("Inkboard/OCR/1"u8);
        foreach (var name in new[] { "detect.onnx", "recognize.onnx", "characters.keys" })
        {
            using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Models", "Ocr", name));
            hash.AppendData(SHA256.HashData(input));
        }
        return hash.GetHashAndReset();
    }

    // Bind the encrypted payload to the exact PDF bytes, local path and recognizer.
    // A file replaced at the same path must never inherit the previous user's selection.
    private byte[] Entropy(byte[] digest) => [.. _documentId, .. digest, .. ModelId.Value];

    private OcrCacheSnapshot? Load(byte[] digest, PdfEngineDocument document, string? archived = null)
    {
        if (document.IsWriteProtected) return null;
        byte[] encrypted;
        {
            var file = new FileInfo(archived ?? _path);
            if (!file.Exists) return null;
            if (Expired(file) || file.Length is < 1 or > MaxBytes)
            {
                if (archived == null) ClearArchives();
                file.Delete();
                return null;
            }
            using var input = File.OpenRead(file.FullName);
            if (input.Length is < 1 or > MaxBytes) return null;
            encrypted = new byte[input.Length];
            input.ReadExactly(encrypted);
        }

        byte[] data;
        try { data = ProtectedData.Unprotect(encrypted, Entropy(digest), DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { return null; }
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var zip = new BrotliStream(stream, CompressionMode.Decompress);
            using var reader = new BinaryReader(zip, Encoding.UTF8);
            var result = Decode(reader, document);
            if (zip.ReadByte() != -1) throw new InvalidDataException();
            if (archived == null)
            {
                _lastWrite = SHA256.HashData(encrypted);
                _lastFingerprint = Fingerprint(digest, data);
            }
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private byte[]? ProtectRecord(byte[] digest, OcrCacheSnapshot snapshot, bool skipUnchanged, out byte[] fingerprint)
    {
        using var stream = new MemoryStream();
        byte[] encrypted;
        try
        {
            using (var zip = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new BinaryWriter(zip, Encoding.UTF8))
                Encode(writer, snapshot);
            if (stream.Length > MaxBytes) throw new InvalidDataException();
            var compressed = stream.GetBuffer().AsSpan(0, (int)stream.Length);
            fingerprint = Fingerprint(digest, compressed);
            // The pre-save before a page operation may confirm unchanged bytes.
            // Avoid renewing the 30-day lifetime (or invalidating another tab's
            // write ticket) unless the PDF or the recognized content changed.
            if (skipUnchanged && fingerprint.AsSpan().SequenceEqual(_lastFingerprint)) return null;
            encrypted = ProtectedData.Protect(compressed,
                DataProtectionScope.CurrentUser, Entropy(digest));
        }
        finally { CryptographicOperations.ZeroMemory(stream.GetBuffer()); }
        if (encrypted.Length > MaxBytes) throw new InvalidDataException();
        return encrypted;
    }

    private void Store(byte[] digest, OcrCacheSnapshot snapshot, bool enable)
    {
        var encrypted = ProtectRecord(digest, snapshot, skipUnchanged: !enable, out var fingerprint);
        if (encrypted == null) return;
        Directory.CreateDirectory(_directory);
        var temp = Path.Combine(_directory, $"{Guid.NewGuid():N}.ibocr.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(encrypted);
                output.Flush(flushToDisk: true);
            }
            Trim(encrypted.Length);
            File.Move(temp, _path, overwrite: true);
            _lastWrite = SHA256.HashData(encrypted);
            _lastFingerprint = fingerprint;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static bool Expired(FileInfo file) => DateTime.UtcNow - file.LastWriteTimeUtc > Lifetime;

    private void Trim(int pendingBytes)
    {
        long total = pendingBytes;
        var kept = 1;
        foreach (var file in new DirectoryInfo(_directory).EnumerateFiles("*" + Extension)
                     .Where(f => f.Name.Length == 64 + Extension.Length && f.Name[..64].All(Uri.IsHexDigit))
                     .Where(f => !string.Equals(f.FullName, _path, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (Expired(file) || kept >= MaxDocuments || total + file.Length > MaxTotal)
            {
                file.Delete();
                continue;
            }
            total += file.Length;
            kept++;
        }
        TrimArchives(total);
    }
}
