using System.IO;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>One sequential PDF writer and any number of independent readers.
/// Keep only the chunks actually used. No second full copy for a manual save,
/// and no shared pool containing document bytes after a tab is closed.</summary>
internal sealed class PreparedPdfBuffer
{
    private const int Chunk = 512 * 1024;
    private readonly byte[][] _blocks;
    private readonly int _length;
    internal int Length => _length;
    private PreparedPdfBuffer(byte[][] blocks, int length)
    {
        _blocks = blocks;
        _length = length;
    }

    internal static PreparedPdfBuffer Compose(Action<Stream> build, Func<bool> obsolete)
    {
        using var writer = new Sink(obsolete);
        build(writer);
        if (obsolete()) throw new OperationCanceledException();
        if (writer.Length == 0) throw new InvalidDataException("PDF 内容为空。");
        return new(writer.Blocks.ToArray(), (int)writer.Length);
    }

    // Use only the initialized prefix. The final chunk normally has a tail.
    internal void WriteTo(Stream target)
    {
        for (var i = 0; i < _blocks.Length; i++)
            target.Write(_blocks[i].AsSpan(0, Math.Min(Chunk, _length - i * Chunk)));
    }

    internal byte[] Copy()
    {
        var result = GC.AllocateUninitializedArray<byte>(_length);
        using var stream = new MemoryStream(result);
        WriteTo(stream);
        return result;
    }

    private sealed class Sink(Func<bool> obsolete) : Stream
    {
        internal readonly List<byte[]> Blocks = [];
        private int _size;
        private bool _closed;

        public override bool CanRead => false;
        public override bool CanWrite => !_closed;
        public override bool CanSeek => false;
        public override long Length => _size;
        public override long Position { get => _size; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override void WriteByte(byte value) => Write([value]);
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        protected override void Dispose(bool disposing)
        {
            _closed = true;
            base.Dispose(disposing);
        }

        public override void Write(ReadOnlySpan<byte> bytes)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (bytes.Length > PdfFileRevision.MaxComparisonBytes - _size)
                throw new NotSupportedException("文件过大，使用常规保存。");
            while (!bytes.IsEmpty)
            {
                if (obsolete()) throw new OperationCanceledException();
                var start = _size % Chunk;
                if (start == 0) Blocks.Add(GC.AllocateUninitializedArray<byte>(Chunk));
                var count = Math.Min(bytes.Length, Chunk - start);
                bytes[..count].CopyTo(Blocks[^1].AsSpan(start, count));
                _size += count;
                bytes = bytes[count..];
            }
        }
    }
}
