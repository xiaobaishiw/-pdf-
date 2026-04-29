using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfPageImageServiceTests
{
    public static void Run()
    {
        RenderPageAsync_ShouldCreateRealImageForTheRequestedPage();
        RenderPageAsync_WithHigherScale_ShouldIncreaseTheRenderedBitmapSize();
        RenderPageAsync_WithHigherScale_ShouldIncreaseTheRenderedLayoutSize();
    }

    private static void RenderPageAsync_ShouldCreateRealImageForTheRequestedPage()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfPageImageService();

        var image = service.RenderPageAsync(document, 1).GetAwaiter().GetResult();

        TestAssert.True(image is BitmapSource, "Expected the requested page to be rendered into a bitmap.");

        var bitmap = (BitmapSource)image;
        TestAssert.True(bitmap.PixelWidth > 0);
        TestAssert.True(bitmap.PixelHeight > 0);
    }

    private static void RenderPageAsync_WithHigherScale_ShouldIncreaseTheRenderedBitmapSize()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfPageImageService();

        var baseImage = (BitmapSource)service.RenderPageAsync(document, 1).GetAwaiter().GetResult();
        var zoomedImage = (BitmapSource)service.RenderPageAsync(document, 1, 1.5).GetAwaiter().GetResult();

        TestAssert.True(zoomedImage.PixelWidth > baseImage.PixelWidth, "Expected higher-scale rendering to increase pixel width.");
        TestAssert.True(zoomedImage.PixelHeight > baseImage.PixelHeight, "Expected higher-scale rendering to increase pixel height.");
    }

    private static void RenderPageAsync_WithHigherScale_ShouldIncreaseTheRenderedLayoutSize()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfPageImageService();

        var baseImage = (BitmapSource)service.RenderPageAsync(document, 1).GetAwaiter().GetResult();
        var zoomedImage = (BitmapSource)service.RenderPageAsync(document, 1, 1.5).GetAwaiter().GetResult();

        TestAssert.True(zoomedImage.Width > baseImage.Width, "Expected higher-scale rendering to increase layout width.");
        TestAssert.True(zoomedImage.Height > baseImage.Height, "Expected higher-scale rendering to increase layout height.");
    }
}
