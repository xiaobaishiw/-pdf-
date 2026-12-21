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
        return OpenSnapshot(fullPath,content);
    }

    internal static PdfEngineDocument OpenSnapshot(string fullPath,byte[] content)
    {
        using var reader = PdfReaders.Open(content);
        using var document = new PdfDocument(reader);
        var pageLayouts = new PdfEnginePageLayout[document.GetNumberOfPages()];
        var oldInk = new PdfHandwritingPersistenceService.LegacyInkReader(document);
        var attached = new Lazy<bool>(() => PdfHandwritingPersistenceService.HasEditableAttachment(document));
        var links = new PageLinks();
        for (var pageNumber = 1; pageNumber <= pageLayouts.Length; pageNumber++)
        {
            var page = document.GetPage(pageNumber);
            var coordinates = Text.PageCoordinates.FromPage(page);
            var pageSize = coordinates.Size;
            pageLayouts[pageNumber - 1] = new PdfEnginePageLayout(
                pageSize.Width,
                pageSize.Height,
                page.GetRotation(),
                PageContainsNativeText(page))
            {
                Coordinates = coordinates,
                Annotations = AnnotationDisplay.Inspect(page, pageNumber, oldInk, attached, links)
            };
        }

        links.Attach(document, pageLayouts);
        return new PdfEngineDocument(
            fullPath,
            System.IO.Path.GetFileName(fullPath),
            pageLayouts.Length,
            content,
            pageLayouts)
        {
            CheckedWriteRestrictions = true,
            IsWriteProtected = reader.IsEncrypted() || HasSignedFields(document)
        };
    }

    private static bool HasSignedFields(PdfDocument document)
    {
        if (!document.GetCatalog().GetPdfObject().ContainsKey(PdfName.AcroForm)) return false;
        try { return new iText.Signatures.SignatureUtil(document).GetSignatureNames().Count>0; }
        catch { return true; }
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

        var layout = document.PageLayouts[pageNumber - 1];
        var preview = PagePreviewPlan.For(layout.Width, layout.Height, scale);
        var renderOptions = new PdfRenderOptions
        {
            Dpi = preview.Dpi,
            Width = preview.Limited && preview.Width >= preview.Height ? preview.Width : null,
            Height = preview.Limited && preview.Width < preview.Height ? preview.Height : null,
            WithAspectRatio = true,
            WithAnnotations = false,
            BackgroundColor = SKColors.White,
            AntiAliasing = PdfAntiAliasing.All,
            UseTiling = true,
        };

        return RenderBitmapAsync(document, pageNumber, renderOptions, cancellationToken);
    }

    private static Task<ImageSource> RenderBitmapAsync(
        PdfEngineDocument document, int pageNumber, PdfRenderOptions renderOptions, CancellationToken cancellationToken)
    {
        return PdfRenderGate.RunAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            async Task<ImageSource> Paint(byte[] bytes, int index, PdfRenderOptions options)
            {
                await foreach (var renderedBitmap in Conversion.ToImagesAsync(bytes, new[] { index }, null, options, cancellationToken).ConfigureAwait(false))
                {
                    using (renderedBitmap)
                        return await PdfImageSourceConverter.ConvertToBitmapSourceAsync(renderedBitmap, cancellationToken).ConfigureAwait(false);
                }
                throw new InvalidOperationException("The PDF page renderer did not produce an image.");
            }

            var display = document.PageLayouts[pageNumber - 1].Annotations;
            if (display.Visible)
            {
                try
                {
                    var options = renderOptions with { WithAnnotations = true };
                    if (!display.Mixed) return await Paint(document.Content, pageNumber - 1, options).ConfigureAwait(false);
                    var page = document.ViewWithExternalMarks(pageNumber, display, cancellationToken);
                    return await Paint(page, 0, options).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    // Keep the original page readable even if the appearance
                    // or the mixed-page copy is malformed.
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
            return await Paint(document.Content, pageNumber - 1, renderOptions).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<ImageSource> RenderThumbnail(PdfEngineDocument document, int pageNumber, int targetWidth, CancellationToken cancellationToken = default)
    {
        ValidatePageNumber(document, pageNumber);

        if (targetWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWidth), targetWidth, "The thumbnail width must be greater than zero.");
        }

        // Thumbnail size is specified in pixels. Routing this through the page DPI
        // floor renders a full 612-pixel Letter page even for a 240-pixel preview.
        var options = new PdfRenderOptions
        {
            Width = targetWidth,
            WithAspectRatio = true,
            WithAnnotations = false,
            BackgroundColor = SKColors.White,
            AntiAliasing = PdfAntiAliasing.All,
        };
        return PdfRenderGate.ThumbnailAsync(
            ()=>RenderBitmapAsync(document,pageNumber,options,cancellationToken),cancellationToken);
    }

    public PdfEngineNativeTextResult GetNativeText(PdfEngineDocument document, int pageNumber)
    {
        ValidatePageNumber(document, pageNumber);

        if (!document.PageLayouts[pageNumber - 1].HasNativeText)
        {
            return new PdfEngineNativeTextResult(false, string.Empty, Array.Empty<Rect>());
        }

        using var reader = PdfReaders.Open(document.Content);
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
            return false;
        }
        catch (NativeTextFoundException)
        {
            return true;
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

    // iText's listener has no "stop" return value. This private signal unwinds
    // only this page's presence probe, including text inside nested form objects.
    // Actual text extraction still parses the complete page on demand.
    private sealed class NativeTextFoundException : Exception;

    private sealed class NativeTextPresenceListener : IEventListener
    {
        private static readonly ICollection<EventType> SupportedEvents = new[] { EventType.RENDER_TEXT };

        public void EventOccurred(IEventData data, EventType type)
        {
            if (type == EventType.RENDER_TEXT && data is TextRenderInfo textRenderInfo &&
                !string.IsNullOrWhiteSpace(textRenderInfo.GetText()))
            {
                throw new NativeTextFoundException();
            }
        }

        public ICollection<EventType> GetSupportedEvents() => SupportedEvents;
    }
}
