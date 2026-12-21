using System.IO;

namespace InkboardPdfStudio.Services.PdfEngine;

public sealed class PdfEngineDocument
{
    public PdfEngineDocument(string filePath, string title, int pageCount, byte[] content, PdfEnginePageLayout[] pageLayouts)
    {
        FilePath = filePath;
        Title = title;
        PageCount = pageCount;
        Content = content;
        PageLayouts = pageLayouts;
    }

    public string FilePath { get; }

    public string Title { get; }

    public int PageCount { get; }

    public bool IsWriteProtected { get; init; }

    // Only the file reader that inspected these exact bytes can issue this
    // hint. Synthetic render documents have no write validation.
    internal bool CheckedWriteRestrictions { get; init; }

    internal byte[] Content { get; }

    internal PdfEnginePageLayout[] PageLayouts { get; }

    private readonly object _previewLock = new();
    private (int Page, WeakReference<byte[]> Bytes)? _mixedPage;

    // One weak entry per document. Zoom and thumbnail requests often arrive
    // together. Never keep a second full document resident for annotation display.
    internal byte[] ViewWithExternalMarks(int pageNumber, AnnotationDisplay display, CancellationToken token)
    {
        lock (_previewLock)
        {
            token.ThrowIfCancellationRequested();
            if (_mixedPage is { } last && last.Page == pageNumber && last.Bytes.TryGetTarget(out var bytes))
                return bytes;
            var isolated = display.Isolate(Content, pageNumber, token);
            _mixedPage = (pageNumber, new(isolated));
            return isolated;
        }
    }

    internal Stream OpenReadStream()
    {
        return new MemoryStream(Content, writable: false);
    }
}
