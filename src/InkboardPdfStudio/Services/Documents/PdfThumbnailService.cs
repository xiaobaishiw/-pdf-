using System.IO;
using InkboardPdfStudio.Models;
using PDFtoImage;
using SkiaSharp;
using PdfRenderOptions = PDFtoImage.RenderOptions;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfThumbnailService : IPdfThumbnailService
{
    private const int TargetThumbnailWidth = 240;

    public async Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(document.FilePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        var renderOptions = new PdfRenderOptions
        {
            Dpi = 144,
            Width = TargetThumbnailWidth,
            WithAspectRatio = true,
            WithAnnotations = false,
            BackgroundColor = SKColors.White,
        };

        var previews = new List<PdfThumbnailPreview>(document.PageCount);
        for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var previewImage = await PdfRenderGate.RunAsync(async () =>
            {
                using var fileStream = File.OpenRead(fullPath);
                using var renderedBitmap = Conversion.ToImage(fileStream, new Index(pageNumber - 1), false, null, renderOptions);
                return await PdfImageSourceConverter.ConvertToBitmapSourceAsync(renderedBitmap, cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);

            previews.Add(new PdfThumbnailPreview(pageNumber, previewImage));
        }

        return previews;
    }
}
