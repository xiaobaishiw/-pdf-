using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Documents;

internal sealed record LocalPdfSnapshot(PdfDocumentInfo Document, HandwritingDocumentState Annotations);

internal sealed class LocalVersionSession
{
    private readonly SemaphoreSlim _serial=new(1,1);
    internal LocalVersionStore Store { get; }
    internal string Path { get; }
    internal Task Loading {get;}
    private volatile VersionJournal? _journal;
    internal VersionJournal? Journal=>_journal;
    internal string? Problem{get;private set;}
    internal bool Enabled=>Journal!=null && Problem==null;
    // Merely viewing an earlier crash draft must not make it replaceable.
    private volatile VersionPoint? _owned;
    internal bool HasUnclaimedDraft=>Journal?.Recovery is { } draft && draft!=_owned;
    internal void Unclaim()=>_owned=null;
    internal void Claim(VersionPoint point)
    {
        if(point.Draft && point==Journal?.Recovery)_owned=point;
    }
    internal bool HasData=>Journal!=null || Store.Exists;
    internal bool CanRead=>Enabled && Loading.IsCompleted;

    internal LocalVersionSession(string path,Lazy<byte[]> expected)
    {
        Path=path;
        Store=new LocalVersionStore(path);
        Loading=Store.Exists?OpenAsync(expected):Task.CompletedTask;
    }

    private async Task OpenAsync(Lazy<byte[]> expected)
    {
        try{_journal=await Store.ReadAsync(expected).ConfigureAwait(false);}
        catch(Exception){Problem="本机版本与当前文件不匹配，或记录无法解密。已保护当前文件。";}
    }

    private static byte[] VerifiedBytes(PdfFileRevision.Checkpoint source,string path)
    {
        if(source.Bytes!=null)return source.Bytes;
        if(new FileInfo(path).Length>LocalVersionStore.Limit)
            throw new InvalidDataException("本机版本支持不超过 32 MB 的 PDF。");
        var data=File.ReadAllBytes(path);
        if(LocalVersionStore.Digest(data)!=Convert.ToHexString(source.Digest.Value))
            throw new InvalidDataException("文件已在其他窗口修改，请重新打开。");
        return data;
    }

    internal async Task EnableAsync(PdfFileRevision.Checkpoint source,int page,int count)
    {
        await Loading.ConfigureAwait(false);
        await _serial.WaitAsync().ConfigureAwait(false);
        try
        {
            if(Enabled)return;
            if(!source.Matches(Path))throw new InvalidDataException("原文件已发生变化，请重新打开。");
            var bytes=VerifiedBytes(source,Path);
            _journal=await Store.RecordAsync(null,bytes,page,count,false).ConfigureAwait(false);
            Problem=null;
        }
        finally{_serial.Release();}
    }

    // Runs on the save worker after the atomic replacement succeeded.
    // A version-storage error must never retry or roll back a valid PDF save.
    internal void Saved(PdfFileRevision.Checkpoint before,PdfFileRevision.Checkpoint after,int number,int pages,
        LocalVersionStore.Reservation? reservation=null)
    {
        Loading.GetAwaiter().GetResult();
        if(!Enabled)return;
        _serial.Wait();
        try
        {
            if(!Enabled || Journal is not { } old)return;
            if(old.Head.Digest!=Convert.ToHexString(before.Digest.Value))
                throw new InvalidDataException("本机版本基准不匹配。");
            if(old.Recovery==null && before.Digest.Value.AsSpan().SequenceEqual(after.Digest.Value))return;
            var data=VerifiedBytes(after,Path);
            _journal=Store.RecordAsync(old,data,number,pages,false,keepExistingDraft:HasUnclaimedDraft,
                reservation:reservation).GetAwaiter().GetResult();
        }
        catch(Exception){Problem="PDF 已保存，但本机版本未更新。请检查存储空间和记录大小。";}
        finally{_serial.Release();}
    }

    internal async Task RecoverableAsync(byte[] pdf, int page, int pages, Lazy<byte[]> expected,
        OcrResultCache? cache, OcrCacheSnapshot? recognition, CancellationToken token)
    {
        await _serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if(!Enabled || HasUnclaimedDraft || Journal is not { } old || old.Head.Digest!=Convert.ToHexString(expected.Value))return;
            if(!expected.Value.AsSpan().SequenceEqual(PdfFileTransaction.Hash(Path)))
                throw new InvalidDataException("原文件在其他窗口中发生了变化。");
            _journal=await Store.RecordAsync(old,pdf,page,pages,true,token).ConfigureAwait(false);
            _owned=_journal.Recovery;
            // The journal already committed. Keep the serial gate until this optional
            // record is ordered before a subsequent save, discard or disable.
            if (cache != null && recognition != null)
            {
                try { await cache.StoreDraftAsync(_journal, recognition).ConfigureAwait(false); }
                catch (Exception ex) { DebugLog.Write($"Draft OCR skipped ({ex.GetType().Name})."); }
            }
        }
        finally{_serial.Release();}
    }

    internal async Task DiscardAsync(OcrResultCache? cache, bool ownOnly = false)
    {
        await _serial.WaitAsync().ConfigureAwait(false);
        try
        {
            if ((!ownOnly || !HasUnclaimedDraft) && Journal is { Recovery: { } draft } data)
            {
                _journal = await Store.DiscardAsync(data).ConfigureAwait(false);
                if (cache != null) await cache.RemoveDraftAsync(draft).ConfigureAwait(false);
            }
        }
        finally{_serial.Release();}
    }

    internal async Task DisableAsync()
    {
        await Loading.ConfigureAwait(false);
        await _serial.WaitAsync().ConfigureAwait(false);
        try
        {
            await Store.ClearAsync(Journal).ConfigureAwait(false);
            _journal=null;
            Problem=null;
        }
        finally{_serial.Release();}
    }

    internal async Task<LocalPdfSnapshot> ReadSnapshotAsync(VersionPoint point,
        PdfDocumentInfo template,PdfFileRevision.Checkpoint disk,CancellationToken token)
    {
        var index=Journal;
        if(!Enabled || index==null || !index.Contains(point))throw new InvalidDataException("版本列表已更新，请重新选择。");
        var bytes=await Store.ReadPointAsync(index,point,token).ConfigureAwait(false);
        return await OpenVerifiedAsync(point,template,disk,index.Head.Digest,bytes,token).ConfigureAwait(false);
    }

    internal Task<LocalPdfSnapshot> OpenVerifiedAsync(VersionPoint point, PdfDocumentInfo template,
        PdfFileRevision.Checkpoint disk, string headDigest, byte[] bytes, CancellationToken token)
    {
        return Task.Run(()=>
        {
            if(!disk.Matches(Path) || headDigest!=Convert.ToHexString(disk.Digest.Value))
                throw new InvalidDataException("磁盘文件已在其他窗口修改，请重新打开。");
            token.ThrowIfCancellationRequested();
            if (bytes.LongLength != point.Length || LocalVersionStore.Digest(bytes) != point.Digest)
                throw new InvalidDataException("版本校验未通过，已保留当前文件。");
            var input=CommercialPdfEngine.OpenSnapshot(Path,bytes);
            if(input.IsWriteProtected || input.PageCount!=point.Pages)
                throw new InvalidDataException("页面数量或文档保护状态已改变，无法原位恢复。");
            var restored=PdfHandwritingPersistenceService.ReadSnapshot(Path,bytes);
            token.ThrowIfCancellationRequested();
            var layouts=input.PageLayouts.Select(p=>new PdfPageLayoutInfo(p.Width,p.Height,p.HasNativeText)).ToArray();
            return new LocalPdfSnapshot(template with
            {
                PageCount=input.PageCount, PageLayouts=layouts, EngineDocument=input
            },restored);
        },token);
    }
}
