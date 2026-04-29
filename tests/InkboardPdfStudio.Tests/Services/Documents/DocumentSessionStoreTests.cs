using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class DocumentSessionStoreTests
{
    public static void Run()
    {
        DocumentSessionStore_ShouldRoundTripSnapshot();
        DocumentSessionStore_ShouldReturnNullWhenFileDoesNotExist();
    }

    private static void DocumentSessionStore_ShouldRoundTripSnapshot()
    {
        var sessionFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");

        try
        {
            var store = new DocumentSessionStore(sessionFile);
            var snapshot = new DocumentTabSessionSnapshot(
                new[]
                {
                    @"C:\docs\alpha.pdf",
                    @"C:\docs\beta.pdf",
                },
                @"C:\docs\beta.pdf");

            store.Save(snapshot);

            var restored = store.Load();
            TestAssert.True(restored is not null, "The session store should load a snapshot that it just wrote.");
            TestAssert.Equal(2, restored!.OpenDocumentPaths.Count);
            TestAssert.Equal(@"C:\docs\alpha.pdf", restored.OpenDocumentPaths[0]);
            TestAssert.Equal(@"C:\docs\beta.pdf", restored.OpenDocumentPaths[1]);
            TestAssert.Equal(@"C:\docs\beta.pdf", restored.ActiveDocumentPath);
        }
        finally
        {
            if (File.Exists(sessionFile))
            {
                File.Delete(sessionFile);
            }
        }
    }

    private static void DocumentSessionStore_ShouldReturnNullWhenFileDoesNotExist()
    {
        var sessionFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        var store = new DocumentSessionStore(sessionFile);

        TestAssert.True(store.Load() is null, "The session store should return null when there is no prior session file.");
    }
}
