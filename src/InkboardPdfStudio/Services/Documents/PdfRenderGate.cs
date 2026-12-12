using System.Threading;

namespace InkboardPdfStudio.Services.Documents;

internal static class PdfRenderGate
{
    private static readonly SemaphoreSlim RenderSemaphore = new(2, 2);

    public static async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
    {
        await RenderSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // An uncontended semaphore completes synchronously. PDFium setup
            // and iText parsing must not then run inside a WPF pointer event.
            return await Task.Run(action, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RenderSemaphore.Release();
        }
    }
}
