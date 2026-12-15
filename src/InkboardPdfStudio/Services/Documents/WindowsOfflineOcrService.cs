using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Compatibility adapter for region callers. The editor consumes the full per-character result.</summary>
public sealed class WindowsOfflineOcrService : IPdfOfflineOcrService, IPageOcrEngine
{
    public Task<OcrPageResult> ReadAsync(BitmapSource bitmap, OcrRequest request, IProgress<OcrProgress>? progress,
        CancellationToken cancellation) => NeuralOcrEngine.ReadAsync(bitmap, request, progress, cancellation);

    public async Task<PdfTextSelectionResult> RecognizeAsync(ImageSource pageImage, Rect selectionBounds, Size displaySize,
        CancellationToken cancellationToken = default)
    {
        if (pageImage is not BitmapSource bitmap || displaySize.Width <= 0 || displaySize.Height <= 0)
            return PdfTextSelectionResult.Empty;
        var coords = new PageCoordinates(0, 0, bitmap.PixelWidth, bitmap.PixelHeight, 0);
        var region = Rect.Intersect(coords.Bounds, coords.FromView(selectionBounds, displaySize));
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0) return PdfTextSelectionResult.Empty;
        var page = await ReadAsync(bitmap, new OcrRequest([region]), null, cancellationToken).ConfigureAwait(false);
        var lines = page.Lines;
        return new PdfTextSelectionResult(string.Join(Environment.NewLine, lines.Select(line => line.Text)),
            lines.Select(line => coords.ToView(line.Bounds, displaySize)).ToArray());
    }
}
