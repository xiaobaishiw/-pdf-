using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using InkboardPdfStudio.Services.PdfEngine;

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

    public Task StoreAsync(Lazy<byte[]> digest, OcrCacheSnapshot snapshot, bool enable) =>
        StoreAsync(digest, Task.FromResult<OcrCacheSnapshot?>(snapshot), enable);

    private Task StoreAsync(Lazy<byte[]> digest, Task<OcrCacheSnapshot?> record, bool enable) =>
        Enqueue(() =>
        {
            // This is a frozen UI snapshot or a load already ahead of us on
            // the same queue. Never wait on the dispatcher during a PDF save.
            if (!record.IsCompletedSuccessfully || record.Result is not { } snapshot) return false;
            // If another tab cleared or replaced this record, don't resurrect it.
            if (!enable)
            {
                if (_lastWrite == null || !Exists) throw new IOException();
                using var input = File.OpenRead(_path);
                if (input.Length > MaxBytes || !SHA256.HashData(input).SequenceEqual(_lastWrite)) throw new IOException();
            }
            Store(digest.Value, snapshot);
            return true;
        });

    public Task RemoveAsync()
    {
        Interlocked.Increment(ref _cleared);
        return Enqueue(() =>
        {
            try { File.Delete(_path); }
            catch (DirectoryNotFoundException) { }
            _lastWrite = null;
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

    private OcrCacheSnapshot? Load(byte[] digest, PdfEngineDocument document)
    {
        if (document.IsWriteProtected) return null;
        byte[] encrypted;
        {
            if (!Exists) return null;
            var file = new FileInfo(_path);
            if (Expired(file) || file.Length is < 1 or > MaxBytes)
            {
                file.Delete();
                return null;
            }
            using var input = File.OpenRead(_path);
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
            _lastWrite = SHA256.HashData(encrypted);
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private void Store(byte[] digest, OcrCacheSnapshot snapshot)
    {
        using var stream = new MemoryStream();
        byte[] encrypted;
        try
        {
            using (var zip = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new BinaryWriter(zip, Encoding.UTF8))
                Encode(writer, snapshot);
            if (stream.Length > MaxBytes) throw new InvalidDataException();
            encrypted = ProtectedData.Protect(stream.GetBuffer().AsSpan(0, (int)stream.Length),
                DataProtectionScope.CurrentUser, Entropy(digest));
        }
        finally { CryptographicOperations.ZeroMemory(stream.GetBuffer()); }
        if (encrypted.Length > MaxBytes) throw new InvalidDataException();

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
    }
}
