using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class CommercialPdfEngineSmokeTests
{
    public static void Run()
    {
        LoadInitialDocument_ShouldExposeOfflineCommercialEngineCapabilities();
    }

    private static void LoadInitialDocument_ShouldExposeOfflineCommercialEngineCapabilities()
    {
        var sampleDirectory = Path.Combine(Path.GetTempPath(), $"inkboard-pdf-engine-{Guid.NewGuid():N}");
        var samplePath = Path.Combine(sampleDirectory, "sample.pdf");

        try
        {
            var engine = new CommercialPdfEngine();
            var document = new PdfDocumentService(samplePath, engine).LoadInitialDocument();
            var engineDocument = document.EngineDocument ?? throw new InvalidOperationException("Expected the PDF document service to attach an engine document handle.");

            TestAssert.True(engine.Capabilities.IsOffline, "Expected the engine to advertise offline capability.");
            TestAssert.True(engine.Capabilities.SupportsPageLayout, "Expected page layout capability to be visible.");
            TestAssert.True(engine.Capabilities.SupportsRender, "Expected render capability to be visible.");
            TestAssert.True(engine.Capabilities.SupportsNativeText, "Expected native text capability to be visible.");
            TestAssert.True(document.PageCount > 0, "Expected the sample PDF to be readable.");
            TestAssert.True(engineDocument.PageCount > 0, "Expected the engine document to expose page count.");

            var pageLayout = engine.GetPageLayout(engineDocument, 1);
            TestAssert.True(pageLayout.Width > 0, "Expected the first page layout width to be available.");
            TestAssert.True(pageLayout.Height > 0, "Expected the first page layout height to be available.");

            var renderedPage = engine.RenderPage(engineDocument, 1).GetAwaiter().GetResult();
            TestAssert.True(renderedPage is BitmapSource, "Expected the first page to render to a bitmap.");

            var thumbnailPage = engine.RenderThumbnail(engineDocument, 1, 240).GetAwaiter().GetResult();
            TestAssert.True(thumbnailPage is BitmapSource, "Expected the first page thumbnail to render to a bitmap.");

            var preview = (BitmapSource)thumbnailPage;
            TestAssert.Equal(240, preview.PixelWidth, "The requested thumbnail size must bypass the full-page minimum DPI.");
            TestAssert.True(Math.Abs(preview.PixelHeight - 240 * pageLayout.Height / pageLayout.Width) <= 1.0,
                "Thumbnail aspect ratio changed.");
            TestAssert.True(preview.IsFrozen, "Thumbnails are delivered across dispatcher boundaries.");
            var smaller = (BitmapSource)engine.RenderThumbnail(engineDocument, 1, 120).GetAwaiter().GetResult();
            TestAssert.Equal(120, smaller.PixelWidth);

            File.Delete(document.FilePath);

            var pageImageService = new PdfPageImageService(engine);
            var renderedViaService = pageImageService.RenderPageAsync(document, 1).GetAwaiter().GetResult();
            TestAssert.True(renderedViaService is BitmapSource, "Expected the page image service to render a bitmap.");

            var thumbnailService = new PdfThumbnailService(engine);
            var thumbnails = thumbnailService.RenderThumbnailsAsync(document).GetAwaiter().GetResult();
            TestAssert.Equal(document.PageCount, thumbnails.Count);

            var selectionService = new PdfTextSelectionService();
            var selectedText = selectionService
                .ExtractTextAsync(
                    document,
                    1,
                    new Rect(0, 0, 240, 220),
                    new Size(595, 842))
                .GetAwaiter()
                .GetResult();
            TestAssert.True(
                !string.IsNullOrWhiteSpace(selectedText),
                "Expected the text selection service to reuse the attached engine document and extract text.");

            var nativeText = engine.GetNativeText(engineDocument, 1);
            TestAssert.True(!string.IsNullOrWhiteSpace(nativeText.Text), "Expected native text extraction to return text.");
            TestAssert.True(nativeText.IsAvailable, "Expected native text capability to be visible.");
        }
        finally
        {
            if (Directory.Exists(sampleDirectory))
            {
                Directory.Delete(sampleDirectory, recursive: true);
            }
        }
    }
}
