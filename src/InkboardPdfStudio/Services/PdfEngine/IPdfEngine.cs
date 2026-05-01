using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.PdfEngine;

public interface IPdfEngine
{
    PdfEngineCapabilities Capabilities { get; }

    PdfEngineDocument OpenDocument(string path);

    PdfEnginePageLayout GetPageLayout(PdfEngineDocument document, int pageNumber);

    Task<ImageSource> RenderPage(PdfEngineDocument document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default);

    Task<ImageSource> RenderThumbnail(PdfEngineDocument document, int pageNumber, int targetWidth, CancellationToken cancellationToken = default);

    PdfEngineNativeTextResult GetNativeText(PdfEngineDocument document, int pageNumber);
}
