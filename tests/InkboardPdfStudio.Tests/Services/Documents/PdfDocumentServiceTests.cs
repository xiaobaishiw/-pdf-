using System.IO;
using System.Threading;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Layout;
using iText.Layout.Element;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfDocumentServiceTests
{
    public static void Run()
    {
        LoadDocument_ShouldCompleteEvenWhenSynchronizationContextIsPresent();
        LoadDocument_ShouldExposeRotationAwarePageLayouts();
        LoadDocument_ShouldExposePerPageNativeTextDetection();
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
            TestAssert.True(document.EngineDocument is not null, "Expected the loaded document to keep an engine handle.");
        }
        finally
        {
            TryDelete(samplePath);
        }
    }

    private static void LoadDocument_ShouldExposeRotationAwarePageLayouts()
    {
        var service = new PdfDocumentService();
        var pdfPath = CreateLayoutAwarePdfPath();

        try
        {
            var document = service.LoadDocument(pdfPath);

            TestAssert.Equal(2, document.PageCount);
            TestAssert.True(document.PageLayouts is not null, "Expected the document to expose per-page layout metrics.");
            TestAssert.Equal(2, document.PageLayouts!.Count);
            TestAssert.True(document.EngineDocument is not null, "Expected the loaded document to keep an engine handle.");
            TestAssert.True(Math.Abs(200d - document.PageLayouts[0].Width) < 0.001);
            TestAssert.True(Math.Abs(300d - document.PageLayouts[0].Height) < 0.001);
            TestAssert.True(Math.Abs(300d - document.PageLayouts[1].Width) < 0.001);
            TestAssert.True(Math.Abs(200d - document.PageLayouts[1].Height) < 0.001);
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void LoadDocument_ShouldExposePerPageNativeTextDetection()
    {
        var service = new PdfDocumentService();
        var pdfPath = CreateTextAwarePdfPath();

        try
        {
            var document = service.LoadDocument(pdfPath);

            TestAssert.Equal(2, document.PageCount);
            TestAssert.True(document.PageLayouts is not null, "Expected the document to expose per-page layout metrics.");
            TestAssert.Equal(2, document.PageLayouts!.Count);
            TestAssert.True(document.EngineDocument is not null, "Expected the loaded document to keep an engine handle.");
            TestAssert.True(document.PageLayouts[0].HasNativeText, "Expected the first page to report native text content.");
            TestAssert.True(!document.PageLayouts[1].HasNativeText, "Expected the blank second page to report no native text.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static string CreateSamplePdfPath()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-pdf-service-test-{Guid.NewGuid():N}.pdf");
        var generatorType = typeof(PdfDocumentService).Assembly.GetType("InkboardPdfStudio.Services.Documents.SamplePdfGenerator");
        var ensureMethod = generatorType?.GetMethod("EnsureSamplePdf", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        TestAssert.True(generatorType is not null, "Expected the sample PDF generator to exist.");
        TestAssert.True(ensureMethod is not null, "Expected the sample PDF generator to expose EnsureSamplePdf.");

        var createdPath = ensureMethod!.Invoke(null, new object[] { path }) as string;
        TestAssert.True(!string.IsNullOrWhiteSpace(createdPath), "Expected the sample PDF generator to return a file path.");
        return createdPath!;
    }

    private static string CreateLayoutAwarePdfPath()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-pdf-layout-test-{Guid.NewGuid():N}.pdf");

        using (var writer = new PdfWriter(path))
        using (var document = new PdfDocument(writer))
        {
            document.AddNewPage(new PageSize(200, 300));
            var rotated = document.AddNewPage(new PageSize(200, 300));
            rotated.SetRotation(90);
        }

        return path;
    }

    private static string CreateTextAwarePdfPath()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-pdf-text-test-{Guid.NewGuid():N}.pdf");

        using (var writer = new PdfWriter(path))
        using (var pdf = new PdfDocument(writer))
        using (var document = new Document(pdf))
        {
            document.Add(new Paragraph("Native text page"));
            pdf.AddNewPage(new PageSize(200, 300));
        }

        return path;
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
