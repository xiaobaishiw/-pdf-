using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfOfflineOcrService
{
    Task<PdfTextSelectionResult> RecognizeAsync(ImageSource pageImage, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default);
}
