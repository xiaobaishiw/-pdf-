using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InkboardPdfStudio.Services.Documents;

internal sealed record VersionPoint(Guid Id,string Digest,long Length,DateTimeOffset At,int Page,int Pages,bool Draft);
internal sealed record VersionJournal(Guid JournalId,VersionPoint[] Saved,VersionPoint? Recovery)
{
    internal VersionPoint Head=>Saved[^1];
    internal bool Contains(VersionPoint point)=>Saved.Contains(point)||Recovery==point;
    internal IEnumerable<VersionPoint> All=>Recovery is null?Saved:Saved.Append(Recovery);
}

// One encrypted index and a bounded set of independently encrypted PDF
// snapshots. No plaintext PDF staging, paths, thumbnail or document titles.
// Publishing the index is the last write. An interrupted write therefore
// cannot make a partly written recording the newest selectable checkpoint.
internal sealed partial class LocalVersionStore
{
    internal const int MaxPoints=8;
    internal const long Limit=32L*1024*1024;
    private const long DocumentLimit=192L*1024*1024;
    private const long TotalLimit=512L*1024*1024;
    private const int Schema=1;
    private const string IndexName="timeline.ivx";
    private readonly string _home;
    private readonly string _directory;
    private readonly string _key;
    private static readonly SemaphoreSlim Gate=new(1,1);
    private sealed record Envelope(int Format,Guid JournalId,VersionPoint[] Saved,VersionPoint? Recovery);
    internal bool Exists=>File.Exists(Path.Combine(_directory,IndexName));
    internal string DirectoryPath=>_directory;

    internal LocalVersionStore(string path)
    {
        _home=Path.GetFullPath(AppContext.GetData("Inkboard.VersionsPath") as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkboardPdfStudio","LocalVersions"));
        _key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
        _directory=Path.Combine(_home,_key);
    }

    internal static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string BlobName(Guid id)=>id.ToString("N")+".ivp";
    private static string FileId(VersionPoint point)=>BlobName(point.Id);
    private byte[] Salt(string name)=>Encoding.ASCII.GetBytes($"Inkboard-Versions-{Schema}-{_key}-{name}");
    private static void CheckLocation(string path)
    {
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("本机版本目录包含链接，已停止读写。");
    }
    private async Task<T> Run<T>(Func<T> work,CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                // A second process can have the same file open. Read, compare,
                // commit and trim under the same per-vault mutex. No awaits while
                // the thread owns it, including after an abandoned write.
                var key=Digest(Encoding.UTF8.GetBytes(_home.ToUpperInvariant()));
                using var mutex=new Mutex(false, @"Local\Inkboard-LocalVersions-" + key);
                bool owns=false;
                try
                {
                    try { owns=mutex.WaitOne(TimeSpan.FromSeconds(8)); }
                    catch(AbandonedMutexException) { owns=true; }
                    if(!owns)throw new IOException("本机版本正被其他窗口使用。");
                    token.ThrowIfCancellationRequested();
                    return work();
                }
                finally { if(owns)mutex.ReleaseMutex(); }
            },token).ConfigureAwait(false);
        }
        finally{Gate.Release();}
    }

    private byte[] Decode(string name,long limit)
    {
        CheckLocation(_home);CheckLocation(_directory);
        var file=Path.Combine(_directory,name);
        CheckLocation(file);
        using var input=File.OpenRead(file);
        if(input.Length<32 || input.Length>limit+32768)throw new InvalidDataException("本机版本长度异常，原文件没有变化。");
        var bytes=GC.AllocateUninitializedArray<byte>((int)input.Length);
        input.ReadExactly(bytes);
        return ProtectedData.Unprotect(bytes,Salt(name),DataProtectionScope.CurrentUser);
    }

    private void Encode(string name,byte[] content) =>
        WriteProtected(name, ProtectedData.Protect(content,Salt(name),DataProtectionScope.CurrentUser));

    private void WriteProtected(string name,byte[] bytes)
    {
        Directory.CreateDirectory(_home);
        CheckLocation(_home);
        Directory.CreateDirectory(_directory);
        CheckLocation(_directory);
        var target=Path.Combine(_directory,name);
        var temp=Path.Combine(_directory,Guid.NewGuid().ToString("N")+".writing");
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk:true);
            }
            if(File.Exists(target))
            {
                CheckLocation(target);
                if(name!=IndexName)throw new IOException("版本标识冲突。");
                File.Replace(temp,target,null);
            }
            else File.Move(temp,target);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    private VersionJournal Load()
    {
        var data=JsonSerializer.Deserialize<Envelope>(Decode(IndexName,64*1024));
        if(data is not {Format:Schema,Saved.Length:>0 and <=MaxPoints} || data.JournalId==Guid.Empty)
            throw new InvalidDataException("无法校验本机版本目录。");
        var journal=new VersionJournal(data.JournalId,data.Saved,data.Recovery);
        if(journal.Saved.Any(p=>p is not {Draft:false}) || journal.Recovery is {Draft:false} ||
            journal.All.Select(p=>p.Id).Distinct().Count()!=journal.All.Count() ||
            journal.All.Any(p=>p.Id==Guid.Empty || p.Length is <1 or >Limit || p.Digest is not {Length:64} ||
                !p.Digest.All(char.IsAsciiHexDigit) || p.Page<1 || p.Page>p.Pages))
            throw new InvalidDataException("本机版本目录不完整。");
        return journal;
    }

    private VersionJournal Current(VersionJournal expected)
    {
        var stored=Load();
        if(stored.JournalId!=expected.JournalId || stored.Head.Id!=expected.Head.Id ||
            stored.Recovery?.Id!=expected.Recovery?.Id)
            throw new InvalidOperationException("另一个窗口已更新本机版本，请重新打开文档。");
        return stored;
    }

    internal Task<VersionJournal?> ReadAsync(Lazy<byte[]> revision,CancellationToken token=default)=>
        Run<VersionJournal?>(()=>
        {
            if(!Exists)return null;
            var active=Load();
            if(active.Head.Digest!=Convert.ToHexString(revision.Value))
                throw new InvalidDataException("磁盘文件与版本记录不匹配，已暂停本机恢复。");
            return active;
        },token);

    internal Task<byte[]> ReadPointAsync(VersionJournal journal,VersionPoint point,CancellationToken token=default)=>
        Run(()=>
        {
            var active=Current(journal);
            if(!active.Contains(point))throw new InvalidDataException("本机版本已更新。");
            var content=Decode(FileId(point),point.Length);
            token.ThrowIfCancellationRequested();
            if(content.Length!=point.Length || Digest(content)!=point.Digest)
                throw new InvalidDataException("本机版本未通过校验。");
            return content;
        },token);

    private static bool IsBlob(string path)=>Path.GetExtension(path)==".ivp" &&
        Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out _);

    private void Commit(VersionJournal journal)
    {
        var metadata=new Envelope(Schema,journal.JournalId,journal.Saved,journal.Recovery);
        Encode(IndexName,JsonSerializer.SerializeToUtf8Bytes(metadata));
    }

    private void ForgetFiles(IEnumerable<VersionPoint> points)
    {
        foreach(var point in points)
        {
            try
            {
                var path=Path.Combine(_directory,FileId(point));
                if(!File.Exists(path))continue;
                CheckLocation(path);File.Delete(path);
            }
            catch(IOException){ /* metadata already committed; retry when clearing this journal */ }
            catch(UnauthorizedAccessException){}
        }
    }

    private void CheckCapacity(long required)
    {
        var available=TotalLimit;
        if(!Directory.Exists(_home))return;
        CheckLocation(_home);
        foreach(var folder in Directory.EnumerateDirectories(_home))
        {
            var name=Path.GetFileName(folder);
            if(name.Length!=64 || !name.All(char.IsAsciiHexDigit) ||
                (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var file in Directory.EnumerateFiles(folder,"*.ivp"))
                if(IsBlob(file))available-=new FileInfo(file).Length;
        }
        if(required+32768>available)throw new InvalidDataException("本机版本已达 512 MB，请先清理不需要的文档版本。");
    }

    internal Task<VersionJournal> RecordAsync(VersionJournal? expected, byte[] source,int page,int pages,
        bool recovery,CancellationToken token=default,bool keepExistingDraft=false,Reservation? reservation=null) => Run(()=>
    {
        if(source.LongLength is <1 or >Limit)throw new InvalidDataException("本机版本支持不超过 32 MB 的 PDF。");
        var active=expected==null?null:Current(expected);
        if(active==null && (recovery || Exists))
            throw new InvalidDataException("本机已有此路径的版本记录，需重新打开后查看。");
        var digest=Digest(source);
        if(active!=null && !recovery && active.Head.Digest==digest)
        {
            if(active.Recovery==null || keepExistingDraft)return active;
            var clean=active with {Recovery=null};
            Commit(clean);
            ForgetFiles([active.Recovery]);
            return clean;
        }
        if(recovery && active?.Recovery?.Digest==digest)return active!;
        var protectedCopy = !recovery && active != null ? reservation?.Take(this, active, source, digest) : null;
        var point=new VersionPoint(protectedCopy?.Id ?? Guid.NewGuid(),digest,source.LongLength,DateTimeOffset.UtcNow,
            Math.Clamp(page,1,pages),pages,recovery);
        var entries=active?.Saved.ToList()??[];
        if(!recovery)entries.Add(point);
        var draft=recovery?point:keepExistingDraft?active?.Recovery:null;
        while(entries.Count>1 && (entries.Count>MaxPoints ||
            entries.Sum(e=>e.Length)+(draft?.Length??0)>DocumentLimit))entries.RemoveAt(0);
        var updated=new VersionJournal(active?.JournalId??Guid.NewGuid(),entries.ToArray(),draft);
        CheckCapacity(point.Length);
        token.ThrowIfCancellationRequested();
        if(protectedCopy is { } prepared) WriteProtected(FileId(point), prepared.Content);
        else Encode(FileId(point),source);
        try
        {
            token.ThrowIfCancellationRequested();
            Commit(updated);
        }
        catch
        {
            ForgetFiles([point]);throw;
        }
        if(active!=null)ForgetFiles(active.All.Where(old=>!updated.Contains(old)));
        return updated;
    },token);

    internal Task<VersionJournal> DiscardAsync(VersionJournal expected,CancellationToken token=default)=>Run(()=>
    {
        var active=Current(expected);
        var result=active with {Recovery=null};
        Commit(result);
        if(active.Recovery!=null)ForgetFiles([active.Recovery]);
        return result;
    },token);

    internal Task ClearAsync(VersionJournal? expected,CancellationToken token=default)=>Run(()=>
    {
        if(!Directory.Exists(_directory))return true;
        CheckLocation(_home);CheckLocation(_directory);
        if(expected!=null && Exists)Current(expected);
        // Only owned recordings for this document. No recursive deletion.
        foreach(var path in Directory.EnumerateFiles(_directory))
        {
            if(!IsBlob(path))continue;
            CheckLocation(path);File.Delete(path);
        }
        var index=Path.Combine(_directory,IndexName);
        if(File.Exists(index)){CheckLocation(index);File.Delete(index);}
        return true;
    },token);
}
