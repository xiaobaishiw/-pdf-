using System.IO;
using System.Security.Cryptography;
using iText.Kernel.Pdf;
using iText.Signatures;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Construct a sibling file, validate it, and only then swap paths. A failed save leaves the input intact.</summary>
internal static class PdfFileTransaction
{
    internal static void Write(string source, string destination, Action<string> write, Action<PdfDocument>? verify = null,
        byte[]? expectedHash = null, PdfFileRevision? revision = null, CancellationToken token = default,
        PdfFileRevision.SavePoint? savePoint = null, Func<PdfDocument, bool>? unchanged = null,
        PdfFileRevision.InkBase? inkBase = null, PdfPagePlan? layout = null,
        LocalVersionStore.Reservation? recording = null, DocumentSaveProgress? progress = null)
    {
        var input = Path.GetFullPath(source);
        var output = Path.GetFullPath(destination);
        var isOriginal = string.Equals(input, output, StringComparison.OrdinalIgnoreCase);
        // Keep the input open without delete sharing until an exported
        // copy is committed, even if the user selected an alias of the input.
        using var inputGuard = isOriginal ? null : File.OpenRead(input);
        var existing = File.Exists(output);
        var outputHash = existing && !isOriginal ? Hash(output) : null;
        token.ThrowIfCancellationRequested();
        var before = revision?.Current;
        if (before is null)
        {
            var hash = Hash(input);
            before = new(new(() => hash), null, null);
        }
        else if (!before.Matches(input)) throw Changed();
        if (expectedHash is not null && !expectedHash.AsSpan().SequenceEqual(before.Digest.Value)) throw Changed();

        // The open snapshot and subsequent verified saves describe this revision only.
        // The on-disk comparison above is mandatory, even when the editor looks clean.
        if (isOriginal && revision is not null && savePoint?.SameAs(before.Saved) == true)
        {
            revision.Confirmed(before, savePoint);
            return;
        }
        // Reuse only the validation attached to this exact in-memory or
        // already verified revision. The full byte comparison above and a
        // second comparison immediately before replacement are mandatory.
        int count=before.VerifiedPages;
        if (count<=0 || !isOriginal || revision==null || savePoint==null ||
            unchanged!=null && before.Saved==null)
        {
            using (var reader = PdfReaders.Open(input, before.Bytes))
            using (var pdf = new PdfDocument(reader))
            {
                if (reader.IsEncrypted() || new SignatureUtil(pdf).GetSignatureNames().Count != 0)
                    throw new InvalidOperationException("文档已加密或带有数字签名，已阻止改写。请使用有编辑权限的未签名副本。");
                count = pdf.GetNumberOfPages();
                if (isOriginal && revision is not null && unchanged?.Invoke(pdf) == true)
                {
                    revision.Confirmed(before, savePoint);
                    return;
                }
            }
        }
        if (layout != null) count = layout.Count;
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".inkboard-{Guid.NewGuid():N}.tmp");
        try
        {
            write(temp);
            if (progress != null) progress.Step = DocumentSaveStep.Verifying;
            var remember = isOriginal && revision is not null;
            PdfFileRevision.Checkpoint? next = null;
            if(remember && new FileInfo(temp).Length<=PdfFileRevision.MaxComparisonBytes)
            {
                // Never shorten the durability barrier. Read and validate the
                // exact bytes under an exclusive handle while the OS flushes.
                using var file=File.Open(temp,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                var verifiedBytes=GC.AllocateUninitializedArray<byte>(checked((int)file.Length));
                file.ReadExactly(verifiedBytes);
                next = PdfFileRevision.Checkpoint.FromBytes(verifiedBytes, savePoint);
                var flush=Task.Run(()=>file.Flush(flushToDisk:true));
                try
                {
                    recording?.Start(next);
                    VerifyOutput(verifiedBytes);
                }
                finally { flush.GetAwaiter().GetResult(); }
            }
            else
            {
                using(var file=File.Open(temp,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                    file.Flush(flushToDisk:true);
                VerifyOutput(null);
            }

            void VerifyOutput(byte[]? bytes)
            {
                using var reader=PdfReaders.Open(temp,bytes);
                using var pdf=new PdfDocument(reader);
                if(pdf.GetNumberOfPages()!=count || reader.HasRebuiltXref())
                    throw new InvalidDataException("新 PDF 未通过页面及索引校验，已保留原文件。");
                if(reader.IsEncrypted() || pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.AcroForm)
                    && new SignatureUtil(pdf).GetSignatureNames().Count!=0)
                    throw new InvalidDataException("新 PDF 的加密或签名状态发生变化，已保留原文件。");
                for(var n=1;n<=count;n++)
                {
                    var size=pdf.GetPage(n).GetPageSize();
                    if(size.GetWidth()<=0 || size.GetHeight()<=0)throw new InvalidDataException("PDF 页面尺寸无效。");
                }
                layout?.Verify(pdf);
                verify?.Invoke(pdf);
            }

            if (remember && next == null)
            {
                var digest = Hash(temp);
                next = new(new(() => digest), null, savePoint);
            }
            if (!before.Matches(input) || outputHash is not null && !outputHash.AsSpan().SequenceEqual(Hash(output)))
                throw Changed();
            token.ThrowIfCancellationRequested();
            if (existing) File.Replace(temp, output, null);
            else File.Move(temp, output);
            if (next is not null) revision!.Accepted(next with { Base = inkBase, VerifiedPages = count });
        }
        finally
        {
            if (progress != null) progress.Step = DocumentSaveStep.Document;
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch (IOException) { }
            }
        }
    }

    internal static byte[] Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return SHA256.HashData(stream);
    }

    private static InvalidOperationException Changed() => new("文件已被其他程序修改，请重新打开后再保存。");
}
