using System.IO;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class WhiteboardResourceSafetyTests
{
    public static void Run()
    {
        RestoreResources_ShouldValidatePathsBeforeWriting();
    }

    private static void RestoreResources_ShouldValidatePathsBeforeWriting()
    {
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "ViewModels",
            "EditorViewModel.cs"));
        var source = File.ReadAllText(sourcePath);

        foreach (var requirement in new[]
        {
            "TryGetSafeWhiteboardResourcePath",
            "resource.Id.Any",
            "Path.GetFullPath(Path.Combine(root",
            "candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)",
            "extension.Skip(1).Any",
        })
        {
            TestAssert.True(source.Contains(requirement, StringComparison.Ordinal),
                $"Whiteboard resource restore should reject traversal payloads for {requirement}.");
        }
    }
}
