using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

internal static class TestEditorViewModelFactory
{
    public static EditorViewModel Create()
        => new(new StubPdfDocumentService(), new StubPdfFileDialogService(null), new StubPdfThumbnailService(), new StubPdfPageImageService());

    private sealed class StubPdfDocumentService : IPdfDocumentService
    {
        public PdfDocumentInfo LoadInitialDocument()
            => new("C:\\samples\\acceptance-sample.pdf", "acceptance-sample.pdf", 3, true);

        public PdfDocumentInfo LoadDocument(string path)
            => new(path, Path.GetFileName(path), 3, false);
    }

    private sealed class StubPdfFileDialogService : IPdfFileDialogService
    {
        private readonly string? _path;

        public StubPdfFileDialogService(string? path)
        {
            _path = path;
        }

        public string? PickPdfFile() => _path;
    }

    private sealed class StubPdfThumbnailService : IPdfThumbnailService
    {
        public Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default)
        {
            var previews = Enumerable.Range(1, document.PageCount)
                .Select(pageNumber => new PdfThumbnailPreview(pageNumber, CreateBitmap(pageNumber)))
                .ToList();

            return Task.FromResult<IReadOnlyList<PdfThumbnailPreview>>(previews);
        }

        public Task RenderThumbnailsIncrementalAsync(PdfDocumentInfo document, Action<int, ImageSource> onPageRendered, CancellationToken cancellationToken = default)
        {
            for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
            {
                onPageRendered(pageNumber, CreateBitmap(pageNumber));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class StubPdfPageImageService : IPdfPageImageService
    {
        public Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
            => Task.FromResult<ImageSource>(CreateBitmap(pageNumber));
    }

    private static BitmapSource CreateBitmap(int pageNumber)
    {
        var pixels = new byte[4]
        {
            (byte)(40 + (pageNumber * 37) % 180),
            (byte)(120 + (pageNumber * 29) % 100),
            (byte)(220 - (pageNumber * 19) % 120),
            255,
        };

        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        bitmap.Freeze();
        return bitmap;
    }
}
