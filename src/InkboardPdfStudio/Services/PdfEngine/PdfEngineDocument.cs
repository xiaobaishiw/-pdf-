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

    internal byte[] Content { get; }

    internal PdfEnginePageLayout[] PageLayouts { get; }

    internal Stream OpenReadStream()
    {
        return new MemoryStream(Content, writable: false);
    }
}
