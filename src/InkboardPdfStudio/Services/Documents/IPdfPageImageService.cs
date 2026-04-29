using System.Windows.Media;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfPageImageService
{
    Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default);
}
