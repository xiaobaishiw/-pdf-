using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class WindowsOfflineOcrServiceTests
{
    public static void Run()
    {
        RecognizeAsync_ShouldReadClearRenderedText();
    }

    private static void RecognizeAsync_ShouldReadClearRenderedText()
    {
        var service = new WindowsOfflineOcrService();
        var pageImage = CreateTextBitmap("OCR TEST");

        var result = service
            .RecognizeAsync(pageImage, new Rect(0, 0, 800, 200), new Size(800, 200))
            .GetAwaiter()
            .GetResult();

        var normalizedText = result.Text.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

        TestAssert.True(
            normalizedText.Contains("OCR", StringComparison.Ordinal) || normalizedText.Contains("TEST", StringComparison.Ordinal),
            $"Expected offline OCR to read the generated text, got '{result.Text}'.");

        TestAssert.True(
            result.HighlightBounds.Count > 0,
            "Expected offline OCR to return highlight bounds for the recognized text.");
    }

    private static BitmapSource CreateTextBitmap(string text)
    {
        const int width = 800;
        const int height = 200;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));

            var formattedText = new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                56,
                Brushes.Black,
                VisualTreeHelper.GetDpi(visual).PixelsPerDip);

            context.DrawText(formattedText, new Point(24, 64));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
