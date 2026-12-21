using iText.IO.Source;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services;

internal static class PdfReaders
{
    // iText copies the entire input of its Stream overload. Engine and edit buffers are
    // immutable, so each reader can use its own cursor over the same byte array.
    internal static PdfReader Open(byte[] content) =>
        new(new RandomAccessSourceFactory().CreateSource(content), new ReaderProperties());

    internal static PdfReader Open(string path, byte[]? content) =>
        content is null ? new PdfReader(path) : Open(content);
}
