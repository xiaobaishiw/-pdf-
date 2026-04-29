using System.IO;
using System.Windows.Media;
using InkboardPdfStudio.Models;
using PDFtoImage;
using SkiaSharp;
using PdfRenderOptions = PDFtoImage.RenderOptions;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfPageImageService : IPdfPageImageService
{
    private const int DefaultPageDpi = 220;

    public async Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber, "The requested page is outside the document range.");
        }

        var fullPath = Path.GetFullPath(document.FilePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The render scale must be greater than zero.");
        }

        var renderDpi = Math.Max(72, (int)Math.Round(DefaultPageDpi * scale, MidpointRounding.AwayFromZero));
        var renderOptions = new PdfRenderOptions
        {
            Dpi = renderDpi,
            WithAspectRatio = true,
            WithAnnotations = false,
            BackgroundColor = SKColors.White,
            AntiAliasing = PdfAntiAliasing.All,
            UseTiling = true,
        };

        return await PdfRenderGate.RunAsync(async () =>
        {
            using var fileStream = File.OpenRead(fullPath);
            using var renderedBitmap = Conversion.ToImage(fileStream, new Index(pageNumber - 1), false, null, renderOptions);
            return await PdfImageSourceConverter.ConvertToBitmapSourceAsync(renderedBitmap, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }
}
