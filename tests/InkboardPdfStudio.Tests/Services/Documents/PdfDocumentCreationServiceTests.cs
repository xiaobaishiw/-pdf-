using System.IO;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using FilePath = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfDocumentCreationServiceTests
{
    public static void Run()
    {
        Create_ShouldApplyBackgroundAndVisibleMarginGuide();
    }

    private static void Create_ShouldApplyBackgroundAndVisibleMarginGuide()
    {
        var path = FilePath.Combine(FilePath.GetTempPath(), $"inkboard-created-{Guid.NewGuid():N}.pdf");
        try
        {
            new PdfDocumentCreationService().Create(
                path,
                new PdfCreationOptions(320, 240, "#FFF9E6", 36));

            using var reader = new PdfReader(path);
            using var pdf = new PdfDocument(reader);
            var page = pdf.GetPage(1);
            var content = System.Text.Encoding.ASCII.GetString(page.GetContentBytes());

            TestAssert.Equal(1, pdf.GetNumberOfPages());
            TestAssert.Equal("36", pdf.GetDocumentInfo().GetMoreInfo("InkboardMarginPoints"));
            TestAssert.Equal("#FFF9E6", pdf.GetDocumentInfo().GetMoreInfo("InkboardBackgroundColor"));
            TestAssert.True(content.Contains("36 ", StringComparison.Ordinal) || content.Contains("36.", StringComparison.Ordinal),
                "Created PDFs should draw a visible page-margin guide rather than only storing the margin in metadata.");
            TestAssert.True(content.Contains(" re", StringComparison.Ordinal),
                "Created PDFs should include rectangle drawing commands for background and margin guide.");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }
}

