using System.IO;
using System.Windows.Media;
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
        var engineDocument = GetEngineDocument(document);

        var previews = new List<PdfThumbnailPreview>(document.PageCount);
        for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var previewImage = await _engine.RenderThumbnail(engineDocument, pageNumber, TargetThumbnailWidth, cancellationToken).ConfigureAwait(false);

            previews.Add(new PdfThumbnailPreview(pageNumber, previewImage));
        }

        return previews;
    }

    public async Task RenderThumbnailsIncrementalAsync(PdfDocumentInfo document, Action<int, ImageSource> onPageRendered, CancellationToken cancellationToken = default)
    {
        var engineDocument = GetEngineDocument(document);
        const int maxConcurrency = 3;
        var nextPage = 0;
        var workerCount = Math.Min(maxConcurrency, document.PageCount);

        async Task RenderWorkerAsync()
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pageNumber = Interlocked.Increment(ref nextPage);
                if (pageNumber > document.PageCount)
                {
                    return;
                }

                var image = await _engine
                    .RenderThumbnail(engineDocument, pageNumber, TargetThumbnailWidth, cancellationToken)
                    .ConfigureAwait(false);
                onPageRendered(pageNumber, image);
            }
        }

        var workers = Enumerable.Range(0, workerCount)
            .Select(_ => RenderWorkerAsync())
            .ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private PdfEngineDocument GetEngineDocument(PdfDocumentInfo document)
    {
        var engineDocument = document.EngineDocument;
        if (engineDocument is not null)
        {
            return engineDocument;
        }

        var fullPath = Path.GetFullPath(document.FilePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        return _engine.OpenDocument(fullPath);
    }
}
