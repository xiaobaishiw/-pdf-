using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfThumbnailServiceTests
{
    public static void Run()
    {
        RenderThumbnailsAsync_ShouldCreateRealImageForEachPage();
        RenderThumbnailsIncrementalAsync_ShouldUseABoundedWorkerPool();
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

    private static void RenderThumbnailsIncrementalAsync_ShouldUseABoundedWorkerPool()
    {
        const int pageCount = 24;
        var layouts = Enumerable.Range(0, pageCount)
            .Select(_ => new PdfEnginePageLayout(612, 792, 0))
            .ToArray();
        var engineDocument = new PdfEngineDocument("C:\\docs\\large.pdf", "large.pdf", pageCount, Array.Empty<byte>(), layouts);
        var document = new PdfDocumentInfo(engineDocument.FilePath, engineDocument.Title, pageCount, false)
        {
            EngineDocument = engineDocument,
        };
        var engine = new TrackingPdfEngine();
        var renderedPages = new ConcurrentBag<int>();

        new PdfThumbnailService(engine)
            .RenderThumbnailsIncrementalAsync(document, (page, _) => renderedPages.Add(page))
            .GetAwaiter()
            .GetResult();

        TestAssert.Equal(pageCount, renderedPages.Count);
        TestAssert.Equal(pageCount, renderedPages.Distinct().Count());
        TestAssert.True(engine.MaximumConcurrency <= 3, "Thumbnail rendering should never exceed the fixed three-worker budget.");
        TestAssert.True(engine.MaximumConcurrency >= 2, "The bounded worker pool should still render independent pages concurrently.");
    }

    private sealed class TrackingPdfEngine : IPdfEngine
    {
        private int _activeRenders;
        private int _maximumConcurrency;

        public int MaximumConcurrency => Volatile.Read(ref _maximumConcurrency);

        public PdfEngineCapabilities Capabilities { get; } = new(true, true, true, true, false);

        public PdfEngineDocument OpenDocument(string path) => throw new NotSupportedException();

        public PdfEnginePageLayout GetPageLayout(PdfEngineDocument document, int pageNumber)
            => new(612, 792, 0);

        public Task<ImageSource> RenderPage(PdfEngineDocument document, int pageNumber, double scale = 1, CancellationToken cancellationToken = default)
            => RenderThumbnail(document, pageNumber, 240, cancellationToken);

        public async Task<ImageSource> RenderThumbnail(PdfEngineDocument document, int pageNumber, int targetWidth, CancellationToken cancellationToken = default)
        {
            var active = Interlocked.Increment(ref _activeRenders);
            UpdateMaximum(active);
            try
            {
                await Task.Delay(12, cancellationToken).ConfigureAwait(false);
                var pixels = new byte[] { (byte)pageNumber, 96, 180, 255 };
                var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                Interlocked.Decrement(ref _activeRenders);
            }
        }

        public PdfEngineNativeTextResult GetNativeText(PdfEngineDocument document, int pageNumber)
            => new(false, string.Empty, Array.Empty<Rect>());

        private void UpdateMaximum(int candidate)
        {
            while (true)
            {
                var current = Volatile.Read(ref _maximumConcurrency);
                if (candidate <= current || Interlocked.CompareExchange(ref _maximumConcurrency, candidate, current) == current)
                {
                    return;
                }
            }
        }
    }
}
