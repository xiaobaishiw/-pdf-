using System.Windows;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfTextSelectionService
{
    Task<PdfTextSelectionResult> SelectTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default);

    Task<string> ExtractTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default);
}
