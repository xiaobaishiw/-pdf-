using System.IO;
using System.Threading;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfDocumentServiceTests
{
    public static void Run()
    {
        LoadDocument_ShouldCompleteEvenWhenSynchronizationContextIsPresent();
    }

    private static void LoadDocument_ShouldCompleteEvenWhenSynchronizationContextIsPresent()
    {
        var service = new PdfDocumentService();
        var samplePath = CreateSamplePdfPath();
        InkPdfDocumentInfo? document = null;
        Exception? failure = null;

        try
        {
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new BlockingSynchronizationContext());

                try
                {
                    document = service.LoadDocument(samplePath);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            })
            {
                IsBackground = true,
            };

            thread.Start();

            TestAssert.True(
                thread.Join(TimeSpan.FromSeconds(2)),
                "LoadDocument should not wait on the caller's synchronization context.");
            TestAssert.True(failure is null, failure?.ToString());
            TestAssert.True(document is not null, "Expected the PDF document to be loaded.");
            TestAssert.Equal(4, document!.PageCount);
        }
        finally
        {
            TryDelete(samplePath);
        }
    }

    private static string CreateSamplePdfPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inkboard-pdf-service-test-{Guid.NewGuid():N}.pdf");
        var generatorType = typeof(PdfDocumentService).Assembly.GetType("InkboardPdfStudio.Services.Documents.SamplePdfGenerator");
        var ensureMethod = generatorType?.GetMethod("EnsureSamplePdf", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        TestAssert.True(generatorType is not null, "Expected the sample PDF generator to exist.");
        TestAssert.True(ensureMethod is not null, "Expected the sample PDF generator to expose EnsureSamplePdf.");

        var createdPath = ensureMethod!.Invoke(null, new object[] { path }) as string;
        TestAssert.True(!string.IsNullOrWhiteSpace(createdPath), "Expected the sample PDF generator to return a file path.");
        return createdPath!;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best effort only.
        }
    }

    private sealed class BlockingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Intentionally do nothing so sync-over-async code will stall here.
        }
    }
}
