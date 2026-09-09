using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using InkboardPdfStudio.Services.Documents;
using PDFtoImage;
using PdfRenderOptions = PDFtoImage.RenderOptions;
using SkiaSharp;

namespace InkboardPdfStudio.Services.PdfEngine;

public sealed class CommercialPdfEngine : IPdfEngine
{
    private const int DefaultPageDpi = 168;
    private const int InteractivePreviewPageDpi = 108;

    public PdfEngineCapabilities Capabilities { get; } = new(
        IsOffline: true,
        SupportsPageLayout: true,
        SupportsRender: true,
        SupportsNativeText: true,
        SupportsAnnotationWriteback: false);

    public PdfEngineDocument OpenDocument(string path)
    {
        var fullPath = System.IO.Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        var content = File.ReadAllBytes(fullPath);
        using var contentStream = new MemoryStream(content, writable: false);
        using var reader = new PdfReader(contentStream);
        using var document = new PdfDocument(reader);
        var pageLayouts = new PdfEnginePageLayout[document.GetNumberOfPages()];
        for (var pageNumber = 1; pageNumber <= document.GetNumberOfPages(); pageNumber++)
        {
            var page = document.GetPage(pageNumber);
            var pageSize = page.GetPageSizeWithRotation();
            pageLayouts[pageNumber - 1] = new PdfEnginePageLayout(
                pageSize.GetWidth(),
                pageSize.GetHeight(),
                page.GetRotation(),
                PageContainsNativeText(page));
        }

        return new PdfEngineDocument(
            fullPath,
            System.IO.Path.GetFileName(fullPath),
            document.GetNumberOfPages(),
            content,
            pageLayouts);
    }

    public PdfEnginePageLayout GetPageLayout(PdfEngineDocument document, int pageNumber)
    {
        ValidatePageNumber(document, pageNumber);
        return document.PageLayouts[pageNumber - 1];
    }

    public Task<ImageSource> RenderPage(PdfEngineDocument document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
    {
        ValidatePageNumber(document, pageNumber);

        if (scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "The render scale must be greater than zero.");
        }

        var effectiveBaseDpi = scale > 1.35 ? DefaultPageDpi : InteractivePreviewPageDpi;
        var scaledDpi = effectiveBaseDpi * Math.Pow(Math.Max(0.5, scale), 0.82);
        var renderDpi = Math.Clamp((int)Math.Round(scaledDpi, MidpointRounding.AwayFromZero), 72, 240);
        var renderOptions = new PdfRenderOptions
        {
            Dpi = renderDpi,
            WithAspectRatio = true,
            WithAnnotations = false,
            BackgroundColor = SKColors.White,
            AntiAliasing = PdfAntiAliasing.All,
            UseTiling = true,
        };

        return PdfRenderGate.RunAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            await foreach (var renderedBitmap in Conversion.ToImagesAsync(document.Content, new[] { pageNumber - 1 }, null, renderOptions, cancellationToken).ConfigureAwait(false))
            {
                using (renderedBitmap)
                {
                    return await PdfImageSourceConverter.ConvertToBitmapSourceAsync(renderedBitmap).ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException("The PDF page renderer did not produce an image.");
        }, cancellationToken);
    }

    public Task<ImageSource> RenderThumbnail(PdfEngineDocument document, int pageNumber, int targetWidth, CancellationToken cancellationToken = default)
    {
        ValidatePageNumber(document, pageNumber);

        if (targetWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWidth), targetWidth, "The thumbnail width must be greater than zero.");
        }

        var pageLayout = document.PageLayouts[pageNumber - 1];
        var scale = Math.Max(0.0001, targetWidth / Math.Max(1.0, pageLayout.Width));
        return RenderPage(document, pageNumber, scale, cancellationToken);
    }

    public PdfEngineNativeTextResult GetNativeText(PdfEngineDocument document, int pageNumber)
    {
        ValidatePageNumber(document, pageNumber);

        if (!document.PageLayouts[pageNumber - 1].HasNativeText)
        {
            return new PdfEngineNativeTextResult(false, string.Empty, Array.Empty<Rect>());
        }

        using var reader = new PdfReader(document.OpenReadStream());
        using var pdfDocument = new PdfDocument(reader);
        var page = pdfDocument.GetPage(pageNumber);

        var strategy = new LocationTextExtractionStrategy();
        var text = PdfTextExtractor.GetTextFromPage(page, strategy).Trim();
        return new PdfEngineNativeTextResult(
            !string.IsNullOrWhiteSpace(text),
            text,
            Array.Empty<Rect>());
    }

    private static bool PageContainsNativeText(PdfPage page)
    {
        try
        {
            var listener = new NativeTextPresenceListener();
            var processor = new PdfCanvasProcessor(listener);
            processor.ProcessPageContent(page);
            return listener.HasText;
        }
        catch
        {
            // Text detection is a capability hint; a malformed text stream must not block opening/rendering the PDF.
            return false;
        }
    }

    private static void ValidatePageNumber(PdfEngineDocument document, int pageNumber)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber, "The requested page is outside the document range.");
        }
    }

    private sealed class NativeTextPresenceListener : IEventListener
    {
        private static readonly ICollection<EventType> SupportedEvents = new[] { EventType.RENDER_TEXT };

        public bool HasText { get; private set; }

        public void EventOccurred(IEventData data, EventType type)
        {
            if (!HasText && type == EventType.RENDER_TEXT && data is TextRenderInfo textRenderInfo)
            {
                HasText = !string.IsNullOrWhiteSpace(textRenderInfo.GetText());
            }
        }

        public ICollection<EventType> GetSupportedEvents() => SupportedEvents;
    }
}
