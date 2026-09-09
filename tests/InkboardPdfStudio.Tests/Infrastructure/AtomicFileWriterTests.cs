using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class AtomicFileWriterTests
{
    public static void Run()
    {
        WriteAllText_ShouldCreateAndReplaceCompleteContent();
        WriteAllText_ShouldNotLeaveTemporaryFiles();
    }

    private static void WriteAllText_ShouldCreateAndReplaceCompleteContent()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"atomic-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "state.json");
        try
        {
            AtomicFileWriter.WriteAllText(path, "{\"version\":1}");
            AtomicFileWriter.WriteAllText(path, "{\"version\":2,\"ready\":true}");

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            TestAssert.Equal(2, document.RootElement.GetProperty("version").GetInt32());
            TestAssert.True(document.RootElement.GetProperty("ready").GetBoolean());
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WriteAllText_ShouldNotLeaveTemporaryFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"atomic-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "state.json");
        try
        {
            AtomicFileWriter.WriteAllText(path, "ok");
            TestAssert.Equal(1, Directory.GetFiles(directory).Length);
            TestAssert.Equal(path, Directory.GetFiles(directory)[0]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
