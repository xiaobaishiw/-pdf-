using System.Threading;

namespace InkboardPdfStudio.Services.Documents;

internal static class PdfRenderGate
{
    private static readonly SemaphoreSlim RenderSemaphore = new(1, 1);

    public static async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
    {
        await RenderSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            RenderSemaphore.Release();
        }
    }
}
