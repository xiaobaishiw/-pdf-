using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class WhiteboardDocumentServiceTests
{
    public static void Run()
    {
        CreateSaveLoad_ShouldRoundTripAStandaloneWhiteboard();
        RecoveryService_ShouldRestoreOnlyNewerSnapshots();
    }

    private static void CreateSaveLoad_ShouldRoundTripAStandaloneWhiteboard()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inkboard-{Guid.NewGuid():N}.inkboard");
        try
        {
            var service = new WhiteboardDocumentService();
            var created = service.Create(path);

            TestAssert.True(File.Exists(path), "Creating a whiteboard should immediately create its standalone file.");
            TestAssert.Equal(WhiteboardDocument.CurrentFormatVersion, created.FormatVersion);
            TestAssert.Equal(1, created.Content.Pages.Count);
            TestAssert.Equal(WhiteboardDocument.DefaultCanvasWidth, created.CanvasWidth);
            TestAssert.Equal(WhiteboardDocument.DefaultCanvasHeight, created.CanvasHeight);
            TestAssert.Equal(1d, created.Viewport.Zoom);
            TestAssert.True(created.InitialViewportPending);

            var updated = created with
            {
                Title = "产品发散",
                Viewport = new WhiteboardViewportSnapshot(1.25, 8765, 4321),
                Resources = [new WhiteboardResource("img-1", ".png", Convert.ToBase64String([1, 2, 3]))],
                Appearance = new WhiteboardAppearance("#FFF9E8", WhiteboardBackgroundPattern.NarrowRuled),
                ExpansionRestrictions = new WhiteboardExpansionRestrictions(
                    TopBlocked: true,
                    BottomBlocked: false,
                    LeftBlocked: true,
                    RightBlocked: false),
            };
            service.Save(path, updated);
            var restored = service.Load(path);

            TestAssert.Equal("产品发散", restored.Title);
            TestAssert.Equal(1.25, restored.Viewport.Zoom);
            TestAssert.Equal(8765d, restored.Viewport.OffsetX);
            TestAssert.Equal(1, restored.Resources?.Count ?? 0);
            TestAssert.Equal("img-1", restored.Resources![0].Id);
            TestAssert.Equal(WhiteboardBackgroundPattern.NarrowRuled, restored.Appearance?.Pattern);
            TestAssert.Equal("#FFF9E8", restored.Appearance?.BackgroundColor);
            TestAssert.True(restored.ExpansionRestrictions?.TopBlocked == true);
            TestAssert.True(restored.ExpansionRestrictions?.LeftBlocked == true);
            TestAssert.True(restored.ExpansionRestrictions?.BottomBlocked == false);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void RecoveryService_ShouldRestoreOnlyNewerSnapshots()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-recovery-{Guid.NewGuid():N}");
        var sourcePath = Path.Combine(directory, "source.inkboard");
        try
        {
            var documentService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), documentService);
            var source = documentService.Create(sourcePath);
            var recovery = source with { Title = "Recovered work" };

            recoveryService.Save(sourcePath, recovery);
            File.SetLastWriteTimeUtc(recoveryService.GetRecoveryPath(sourcePath), DateTime.UtcNow.AddSeconds(1));
            var restored = recoveryService.LoadNewerThanSource(sourcePath);

            TestAssert.True(restored is not null);
            TestAssert.Equal("Recovered work", restored!.Title);

            recoveryService.Delete(sourcePath);
            TestAssert.True(recoveryService.LoadNewerThanSource(sourcePath) is null);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
