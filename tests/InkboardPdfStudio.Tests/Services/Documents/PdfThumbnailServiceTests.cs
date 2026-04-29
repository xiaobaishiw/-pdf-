using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfThumbnailServiceTests
{
    public static void Run()
    {
        RenderThumbnailsAsync_ShouldCreateRealImageForEachPage();
    }

    private static void RenderThumbnailsAsync_ShouldCreateRealImageForEachPage()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfThumbnailService();

        var previews = service.RenderThumbnailsAsync(document).GetAwaiter().GetResult();

        TestAssert.Equal(document.PageCount, previews.Count);
        TestAssert.True(previews[0].PreviewImage is BitmapSource, "Expected the first thumbnail to be a rendered bitmap.");

        var bitmap = (BitmapSource)previews[0].PreviewImage;
        TestAssert.True(bitmap.PixelWidth > 0);
        TestAssert.True(bitmap.PixelHeight > 0);
    }
}
