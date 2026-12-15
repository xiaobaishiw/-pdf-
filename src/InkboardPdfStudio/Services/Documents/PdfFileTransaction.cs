using System.IO;
using System.Security.Cryptography;
using iText.Kernel.Pdf;
using iText.Signatures;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Construct a sibling file, validate it, and only then swap paths. A failed save leaves the input intact.</summary>
internal static class PdfFileTransaction
{
    internal static void Write(string source, string destination, Action<string> write, Action<PdfDocument>? verify = null,
        byte[]? expectedHash = null, PdfFileRevision? revision = null, CancellationToken token = default)
    {
        var input = Path.GetFullPath(source);
        var output = Path.GetFullPath(destination);
        var isOriginal = string.Equals(input, output, StringComparison.OrdinalIgnoreCase);
        var existing = File.Exists(output);
        var outputHash = existing && !isOriginal ? Hash(output) : null;
        token.ThrowIfCancellationRequested();
        var hash = Hash(input);
        expectedHash ??= revision?.Expected;
        if (expectedHash is not null && !hash.SequenceEqual(expectedHash)) throw Changed();
        int count;
        using (var reader = new PdfReader(input))
        using (var pdf = new PdfDocument(reader))
        {
            if (reader.IsEncrypted() || new SignatureUtil(pdf).GetSignatureNames().Count != 0)
                throw new InvalidOperationException("文档已加密或带有数字签名，已阻止改写。请使用有编辑权限的未签名副本。");
            count = pdf.GetNumberOfPages();
        }
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".inkboard-{Guid.NewGuid():N}.tmp");
        try
        {
            write(temp);
            using (var file = File.Open(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                file.Flush(flushToDisk: true);
            using (var reader = new PdfReader(temp))
            using (var pdf = new PdfDocument(reader))
            {
                if (pdf.GetNumberOfPages() != count || reader.HasRebuiltXref())
                    throw new InvalidDataException("新 PDF 未通过页面及索引校验，已保留原文件。");
                for (var n = 1; n <= count; n++)
                {
                    var size = pdf.GetPage(n).GetPageSize();
                    if (size.GetWidth() <= 0 || size.GetHeight() <= 0) throw new InvalidDataException("PDF 页面尺寸无效。");
                }
                verify?.Invoke(pdf);
            }
            var next = isOriginal && revision is not null ? Hash(temp) : null;
            if (!hash.SequenceEqual(Hash(input)) || outputHash is not null && !outputHash.SequenceEqual(Hash(output)))
                throw Changed();
            token.ThrowIfCancellationRequested();
            if (existing) File.Replace(temp, output, null);
            else File.Move(temp, output);
            if (next is not null) revision!.Accepted(next);
        }
        finally
        {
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
