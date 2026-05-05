using System.Windows.Media;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfThumbnailService
{
    Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default);

    Task RenderThumbnailsIncrementalAsync(PdfDocumentInfo document, Action<int, ImageSource> onPageRendered, CancellationToken cancellationToken = default);
}
