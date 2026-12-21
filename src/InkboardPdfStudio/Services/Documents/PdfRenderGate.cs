using System.Threading;

namespace InkboardPdfStudio.Services.Documents;

internal static class PdfRenderGate
{
    private static readonly SemaphoreSlim RenderSemaphore = new(2, 2);
    // Never allow background thumbnails to occupy both interactive render
    // slots. This only limits the shared PDFium renderer, not independent engines.
    private static readonly SemaphoreSlim Thumbnail = new(1,1);
    internal static async Task<T> ThumbnailAsync<T>(Func<Task<T>> render,CancellationToken token)
    {
        await Thumbnail.WaitAsync(token).ConfigureAwait(false);
        try { return await render().ConfigureAwait(false); }
        finally { Thumbnail.Release(); }
    }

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
