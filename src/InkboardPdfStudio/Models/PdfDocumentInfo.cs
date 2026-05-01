using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Models;

public sealed partial record PdfDocumentInfo(
    string FilePath,
    string Title,
    int PageCount,
    bool IsSampleDocument,
    IReadOnlyList<PdfPageLayoutInfo>? PageLayouts = null);

public sealed partial record PdfDocumentInfo
{
    public PdfEngineDocument? EngineDocument { get; init; }
}
