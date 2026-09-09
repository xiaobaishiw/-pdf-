using System.IO;
using System.Text.Json;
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
        Load_ShouldDiscardMissingOrUnsupportedEntries();
    }

    private static void Load_ShouldDiscardMissingOrUnsupportedEntries()
    {
        var root = Path.Combine(Path.GetTempPath(), $"recent-load-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var persistencePath = Path.Combine(root, "recent.json");
        var validPath = Path.Combine(root, "valid.pdf");
        File.WriteAllText(validPath, "pdf");
        File.WriteAllText(
            persistencePath,
            JsonSerializer.Serialize(new
            {
                Entries = new[]
                {
                    new { FilePath = validPath, Title = "valid", LastAccessedAt = "" },
                    new { FilePath = Path.Combine(root, "missing.pdf"), Title = "missing", LastAccessedAt = "" },
                    new { FilePath = Path.Combine(root, "notes.txt"), Title = "notes", LastAccessedAt = "" },
                },
                Deleted = Array.Empty<string>(),
            }));

        try
        {
            var service = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>());

            TestAssert.Equal(1, service.RecentDocuments.Count);
            TestAssert.Equal(validPath, service.RecentDocuments[0].FilePath);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void RecordOpened_ShouldAddDocumentToTheTop()
    {
        var currentTime = new DateTimeOffset(2026, 4, 29, 9, 20, 0, TimeSpan.Zero);
        var persistencePath = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}.json");
        var service = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>(), () => currentTime);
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
        var persistencePath = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}.json");
        var service = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>(), () => times[Math.Min(index, times.Length - 1)]);
        var document = new PdfDocumentInfo("C:\\docs\\proposal.pdf", "proposal.pdf", 2, false);

        service.RecordOpened(document);
        index++;
        service.RecordClosed(document);

        TestAssert.Equal(1, service.RecentDocuments.Count);
        TestAssert.Equal("proposal.pdf", service.RecentDocuments[0].Title);
        TestAssert.Equal("今天 09:35", service.RecentDocuments[0].OpenedLabel);
    }
}
