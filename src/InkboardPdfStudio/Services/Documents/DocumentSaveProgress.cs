using System.Diagnostics;

namespace InkboardPdfStudio.Services.Documents;

internal enum DocumentSaveStep { Document, ApplyingText, Verifying, Versions }

// One instance per save. The dispatcher samples it while the toast is visible.
// No document contents, callbacks, or queued updates travel between tabs.
internal sealed class DocumentSaveProgress
{
    private readonly long _started = Stopwatch.GetTimestamp();
    internal volatile DocumentSaveStep Step;
    internal TimeSpan Duration => Stopwatch.GetElapsedTime(_started);
}
