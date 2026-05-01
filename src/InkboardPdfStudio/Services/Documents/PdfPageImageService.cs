using System.IO;
using System.Windows.Media;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfPageImageService : IPdfPageImageService
{
    private readonly IPdfEngine _engine;

    public PdfPageImageService()
        : this(new CommercialPdfEngine())
    {
    }

    public PdfPageImageService(IPdfEngine engine)
    {
        _engine = engine;
    }

    public async Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber, "The requested page is outside the document range.");
        }

        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The render scale must be greater than zero.");
        }

        var engineDocument = document.EngineDocument;
        if (engineDocument is null)
        {
            var fullPath = Path.GetFullPath(document.FilePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
            }

            engineDocument = _engine.OpenDocument(fullPath);
        }

        return await _engine.RenderPage(engineDocument, pageNumber, scale, cancellationToken).ConfigureAwait(false);
    }
}
