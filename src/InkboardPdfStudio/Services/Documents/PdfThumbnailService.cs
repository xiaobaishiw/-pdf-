using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfThumbnailService : IPdfThumbnailService
{
    private const int TargetThumbnailWidth = 240;
    private readonly IPdfEngine _engine;

    public PdfThumbnailService()
        : this(new CommercialPdfEngine())
    {
    }

    public PdfThumbnailService(IPdfEngine engine)
    {
        _engine = engine;
    }

    public async Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default)
    {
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

        var previews = new List<PdfThumbnailPreview>(document.PageCount);
        for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var previewImage = await _engine.RenderThumbnail(engineDocument, pageNumber, TargetThumbnailWidth, cancellationToken).ConfigureAwait(false);

            previews.Add(new PdfThumbnailPreview(pageNumber, previewImage));
        }

        return previews;
    }
}
