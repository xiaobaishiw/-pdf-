using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class RecentDocumentsServiceTests
{
    public static void Run()
    {
        RecordOpened_ShouldAddDocumentToTheTop();
        RecordClosed_ShouldRefreshTheSameDocumentWithoutDuplicates();
    }

    private static void RecordOpened_ShouldAddDocumentToTheTop()
    {
        var currentTime = new DateTimeOffset(2026, 4, 29, 9, 20, 0, TimeSpan.Zero);
        var service = new RecentDocumentsService(Array.Empty<DocumentCardItem>(), () => currentTime);
        var document = new PdfDocumentInfo("C:\\docs\\proposal.pdf", "proposal.pdf", 2, false);

        service.RecordOpened(document);

        TestAssert.Equal(1, service.RecentDocuments.Count);
        TestAssert.Equal("proposal.pdf", service.RecentDocuments[0].Title);
        TestAssert.Equal("今天 09:20", service.RecentDocuments[0].OpenedLabel);
    }

    private static void RecordClosed_ShouldRefreshTheSameDocumentWithoutDuplicates()
    {
        var times = new[]
        {
            new DateTimeOffset(2026, 4, 29, 9, 20, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 4, 29, 9, 35, 0, TimeSpan.Zero),
        };
        var index = 0;
        var service = new RecentDocumentsService(Array.Empty<DocumentCardItem>(), () => times[Math.Min(index, times.Length - 1)]);
        var document = new PdfDocumentInfo("C:\\docs\\proposal.pdf", "proposal.pdf", 2, false);

        service.RecordOpened(document);
        index++;
        service.RecordClosed(document);

        TestAssert.Equal(1, service.RecentDocuments.Count);
        TestAssert.Equal("proposal.pdf", service.RecentDocuments[0].Title);
        TestAssert.Equal("今天 09:35", service.RecentDocuments[0].OpenedLabel);
    }
}
