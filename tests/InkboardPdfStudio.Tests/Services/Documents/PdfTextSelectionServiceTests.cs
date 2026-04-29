using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfTextSelectionServiceTests
{
    public static void Run()
    {
        ExtractTextAsync_ShouldReturnTextFromTheSelectedTopRegion();
        SelectTextAsync_ShouldReturnHighlightBoundsForTheSelectedText();
    }

    private static void ExtractTextAsync_ShouldReturnTextFromTheSelectedTopRegion()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfTextSelectionService();

        var extractedText = service
            .ExtractTextAsync(
                document,
                1,
                new Rect(0, 0, 240, 220),
                new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.True(
            !string.IsNullOrWhiteSpace(extractedText),
            "Expected the selected region to return text from the page.");
        TestAssert.True(
            extractedText.Contains("Inkboard PDF Studio", StringComparison.Ordinal),
            $"Expected the extracted text to include the page title, got '{extractedText}'.");
    }

    private static void SelectTextAsync_ShouldReturnHighlightBoundsForTheSelectedText()
    {
        var document = new PdfDocumentService().LoadInitialDocument();
        var service = new PdfTextSelectionService();

        var selection = service
            .SelectTextAsync(
                document,
                1,
                new Rect(0, 0, 240, 220),
                new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.True(
            !string.IsNullOrWhiteSpace(selection.Text),
            "Expected the selection result to include copied text.");

        TestAssert.True(
            selection.HighlightBounds.Count > 0,
            "Expected the selection result to include text highlight bounds.");

        TestAssert.True(
            selection.HighlightBounds.All(bounds => bounds.Width > 0 && bounds.Height > 0),
            "Expected every highlight bound to have a visible size.");
    }
}
