using System.IO;
using System.IO.Compression;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Lossless Flate for newly generated data only. No point thinning or rasterization.</summary>
internal static class PdfInkCompression
{
    // Let the PDF library handle small streams. Compressing every pen tap
    // separately would add more overhead than it saves.
    private const int Minimum = 8192;

    internal static bool Pack(PdfStream? stream, bool metadata = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (stream == null || stream.IsFlushed() || stream.ContainsKey(PdfName.Filter) ||
            stream.ContainsKey(PdfName.DecodeParms) ||
            stream.GetOutputStream()?.GetOutputStream() is not MemoryStream buffer || !buffer.CanRead ||
            buffer.Length < Minimum) return false;

        // Keep the original stream intact until ZLib has written its trailer.
        // WriteTo includes all bytes regardless of the current writer position.
        var capacity = (int)Math.Clamp(buffer.Length / (metadata ? 3 : 5), 4096, 4 * 1024 * 1024);
        using var compressed = new MemoryStream(capacity);
        var options = new ZLibCompressionOptions { CompressionLevel = metadata ? 3 : 5 };
        using (var zlib = new ZLibStream(compressed, options, leaveOpen: true))
        {
            if (buffer.TryGetBuffer(out var bytes))
            {
                var rest = bytes.AsSpan();
                while (!rest.IsEmpty)
                {
                    token.ThrowIfCancellationRequested();
                    var count = Math.Min(256 * 1024, rest.Length);
                    zlib.Write(rest[..count]);
                    rest = rest[count..];
                }
            }
            else buffer.WriteTo(zlib);
        }

        token.ThrowIfCancellationRequested();
        if (compressed.Length >= buffer.Length) return false;
        stream.SetData(compressed.ToArray());
        stream.Put(PdfName.Filter, PdfName.FlateDecode);
        stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
        return true;
    }
}
