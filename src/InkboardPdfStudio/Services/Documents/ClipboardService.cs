using System.Windows;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Documents;

public sealed class ClipboardService : IClipboardService
{
    public void CopyText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Clipboard copy failed", exception);
        }
    }
}
