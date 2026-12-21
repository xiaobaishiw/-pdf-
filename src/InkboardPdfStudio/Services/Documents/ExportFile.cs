using System.IO;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Never save the open document as a side effect of exporting a separate file.</summary>
internal static class ExportFile
{
    internal static string CheckName(string source, string destination, string extension)
    {
        var path = Path.GetFullPath(destination);
        if (string.Equals(path, Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择与原文件不同的名称。要更新原文件，请使用「保存」。");
        if (!string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase) ||
            path[Path.GetPathRoot(path)!.Length..].Contains(':') || Directory.Exists(path))
            throw new InvalidOperationException($"请为副本选择以 {extension} 结尾的文件名。");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("目标是文件链接，请另选文件名。");
        return path;
    }

    // Keep an input read handle through replacement. Apart from preserving
    // the snapshot, this also protects the source under Windows path aliases.
    // The caller validates serialized content before it is committed.
    internal static void Write(string source, string destination, string extension, Func<byte[]> serialize,
        CancellationToken token, PdfFileRevision.Checkpoint? expected = null)
    {
        byte[]? bytes = null;
        WriteStream(source, destination, extension, file =>
        {
            bytes = serialize();
            token.ThrowIfCancellationRequested();
            if (bytes.Length == 0) throw new InvalidDataException("导出内容为空，已保留原文件。");
            file.Write(bytes);
        }, path =>
        {
            if (bytes == null || !FileContent.Matches(path, bytes)) throw new IOException("导出的文件未通过完整性检查。");
        }, token, expected);
    }

    // Large handouts go directly to a sibling file, one rendered page at a time.
    internal static void WriteStream(string source, string destination, string extension, Action<Stream> write,
        Action<string> verify, CancellationToken token, PdfFileRevision.Checkpoint? expected = null)
    {
        token.ThrowIfCancellationRequested();
        var output = CheckName(source, destination, extension);
        using var input = File.OpenRead(source);
        if (expected != null && !expected.Matches(source))
            throw new InvalidOperationException("原文件已变化。请确认文档内容后再导出。");
        var previous = File.Exists(output) ? PdfFileTransaction.Hash(output) : null;
        var temp = Path.Combine(Path.GetDirectoryName(output)!, $".inkboard-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                write(stream);
                token.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }
            verify(temp);
            if (previous != null && !previous.AsSpan().SequenceEqual(PdfFileTransaction.Hash(output)))
                throw new InvalidOperationException("目标文件已变化，已停止导出。请另选文件名。");
            token.ThrowIfCancellationRequested();
            if (previous == null) File.Move(temp, output);
            else File.Replace(temp, output, null);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temp); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
