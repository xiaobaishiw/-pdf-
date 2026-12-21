using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>One opt-in, user-protected record per local path. Only an exact
/// document revision can restore it. No note text or page numbers are stored.</summary>
internal sealed class ReviewAgainCache
{
    internal enum State { None, Ready, Different, Invalid, Expired }
    internal readonly record struct Record(State Status, string[] Keys);
    internal sealed class Conflict() : IOException("本机再看清单已由其他窗口更新。");
    private const int MaxEntries = 32_768;
    private const int MaxBytes = MaxEntries * 32 + 16_384;
    private const int MaxTotal = 32 * 1024 * 1024;
    private const int MaxFiles = 128;
    private const string Extension = ".ibagain";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly object Gate = new();
    private static Task _tail = Task.CompletedTask;
    private readonly string _folder;
    private readonly string _file;
    private readonly byte[] _entropy;
    private bool _loaded;
    private byte[]? _ticket;

    internal ReviewAgainCache(string file)
    {
        _folder = AppContext.GetData("Inkboard.ReviewAgainPath") as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkboardPdfStudio", "ReviewAgain");
        _entropy = SHA256.HashData(Encoding.UTF8.GetBytes("Inkboard-Review-1\0" + Path.GetFullPath(file).ToUpperInvariant()));
        _file = Path.Combine(_folder, Convert.ToHexString(_entropy) + Extension);
    }

    // Queue reads as well as writes. Closing a tab, unchecking, or reopening
    // immediately after an answer must observe the user's actual click order.
    private static Task<T> Enqueue<T>(Func<T> work)
    {
        lock (Gate)
        {
            var job = _tail.ContinueWith(_ => work(), CancellationToken.None,
                TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
            _tail = job.ContinueWith(_ => { }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return job;
        }
    }

    internal static bool FinishPendingWrites(TimeSpan timeout)
    {
        Task pending;
        lock (Gate) pending = _tail;
        return pending.Wait(timeout);
    }

    internal Task<Record> LoadAsync(Lazy<byte[]> revision) => Enqueue(() => ReadRecord(revision));

    // A verified save can occur before the user ever opens the sidebar.
    // Only carry forward an existing, readable opt-in from the exact input.
    // Reopening still has to prove the identity of each question.
    internal Task<bool> CarryForwardAsync(Lazy<byte[]> previous, Lazy<byte[]> current) => Enqueue(() =>
    {
        if (!File.Exists(_file) || previous.Value.AsSpan().SequenceEqual(current.Value)) return true;
        if (_loaded) CheckTicket();
        var prior = ReadRecord(previous);
        return prior.Status != State.Ready || Replace(Encode(current.Value, prior.Keys), current.Value, prior.Keys);
    });

    private Record ReadRecord(Lazy<byte[]> revision)
    {
        var raw = ReadCurrent();
        _ticket = raw == null ? null : SHA256.HashData(raw);
        _loaded = true;
        if (raw == null) return new Record(State.None, []);
        if (File.GetLastWriteTimeUtc(_file) < DateTime.UtcNow - Lifetime) return new Record(State.Expired, []);
        try { return Decode(raw, revision.Value); }
        catch (Exception e) when (e is CryptographicException or InvalidDataException or EndOfStreamException or ArgumentException)
        {
            return new Record(State.Invalid, []);
        }
    }

    internal Task SaveAsync(Lazy<byte[]> revision, string[] keys) =>
        Enqueue(() => Replace(Encode(revision.Value, keys), revision.Value, keys));

    internal Task ForgetAsync() => Enqueue(() => Replace(null, [], []));

    private byte[]? ReadCurrent()
    {
        try
        {
            using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new InvalidDataException();
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private byte[] Encode(byte[] revision, string[] keys)
    {
        if (keys.Length > MaxEntries || revision.Length != 32) throw new InvalidDataException();
        using var data = new MemoryStream();
        try
        {
            using (var writer = new BinaryWriter(data, Encoding.UTF8, true))
            {
                writer.Write(1);
                writer.Write(revision);
                writer.Write(DateTime.UtcNow.Ticks);
                writer.Write(keys.Length);
                foreach (var key in keys)
                {
                    if (key.Length != 64) throw new InvalidDataException();
                    writer.Write(Convert.FromHexString(key));
                }
            }
            var raw = data.ToArray();
            try
            {
                var bytes = ProtectedData.Protect(raw, _entropy, DataProtectionScope.CurrentUser);
                return bytes.Length <= MaxBytes ? bytes : throw new InvalidDataException();
            }
            finally { CryptographicOperations.ZeroMemory(raw); }
        }
        finally { CryptographicOperations.ZeroMemory(data.GetBuffer()); }
    }

    private Record Decode(byte[] bytes, byte[] expected)
    {
        if (bytes.Length == 0) throw new InvalidDataException();
        var raw = ProtectedData.Unprotect(bytes, _entropy, DataProtectionScope.CurrentUser);
        try
        {
            using var input = new MemoryStream(raw, writable: false);
            using var reader = new BinaryReader(input);
            if (reader.ReadInt32() != 1) throw new InvalidDataException();
            var revision = reader.ReadBytes(32);
            var written = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var count = reader.ReadInt32();
            if (count is < 0 or > MaxEntries || input.Length - input.Position != 32L * count)
                throw new InvalidDataException();
            if (written < DateTime.UtcNow - Lifetime) return new(State.Expired, []);
            if (!revision.AsSpan().SequenceEqual(expected)) return new(State.Different, []);
            var keys = new string[count];
            for (var i = 0; i < count; i++) keys[i] = Convert.ToHexString(reader.ReadBytes(32));
            if (keys.Distinct(StringComparer.Ordinal).Count() != count) throw new InvalidDataException();
            return new(State.Ready, keys);
        }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    private void CheckTicket()
    {
        if (!_loaded) throw new InvalidOperationException("请先读取本机再看清单。");
        var current = ReadCurrent();
        if (current == null ? _ticket != null : _ticket == null || !SHA256.HashData(current).AsSpan().SequenceEqual(_ticket))
            throw new Conflict();
    }

    private bool Replace(byte[]? bytes, byte[] revision, string[] keys)
    {
        // Serialize the final compare and replace between processes as well.
        using var guard = new Mutex(false, @"Local\InkboardReview_" + Convert.ToHexString(_entropy));
        try
        {
            if (!guard.WaitOne(TimeSpan.FromSeconds(4))) throw new IOException();
        }
        catch (AbandonedMutexException) { }
        try
        {
            CheckTicket();
            if (bytes == null)
            {
                if (_ticket != null) File.Delete(_file);
                _ticket = null;
                return true;
            }
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmp");
            bool ownTemp = false;
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownTemp = true;
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                var check = Decode(File.ReadAllBytes(path), revision);
                if (check.Status != State.Ready || !check.Keys.SequenceEqual(keys)) throw new InvalidDataException();
                CheckTicket();
                File.Move(path, _file, overwrite: _ticket != null);
                ownTemp = false;
                _ticket = SHA256.HashData(bytes);
            }
            finally
            {
                if (ownTemp)
                {
                    try { File.Delete(path); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            Trim();
            return true;
        }
        finally { guard.ReleaseMutex(); }
    }

    private void Trim()
    {
        try
        {
            var files = new DirectoryInfo(_folder).EnumerateFiles("*" + Extension)
                .Where(p => p.Name.Length == 64 + Extension.Length && p.Name[..64].All(char.IsAsciiHexDigit) &&
                    !p.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(p => p.FullName.Equals(_file, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(p => p.LastWriteTimeUtc).ToArray();
            long size = 0;
            int count = 0;
            foreach (var entry in files)
            {
                if (entry.LastWriteTimeUtc < DateTime.UtcNow - Lifetime || count >= MaxFiles || size + entry.Length > MaxTotal)
                {
                    try { entry.Delete(); } catch (IOException) { }
                    continue;
                }
                size += entry.Length;
                count++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
