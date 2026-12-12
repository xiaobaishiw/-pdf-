using System.Windows;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfTextSelectionService
{
    Task<PdfTextSelectionResult> SelectTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default);

    Task<string> ExtractTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default);

    Task<bool> HasTextAtAsync(PdfDocumentInfo document, int pageNumber, Rect probeBounds, Size displaySize, CancellationToken cancellationToken = default)
        => SelectTextAsync(document, pageNumber, probeBounds, displaySize, cancellationToken)
            .ContinueWith(
                task => !string.IsNullOrWhiteSpace(task.GetAwaiter().GetResult().Text),
                cancellationToken,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
}
