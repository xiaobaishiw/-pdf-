using System.IO;
using System.Text;

namespace InkboardPdfStudio.Infrastructure;

public static class DebugLog
{
    private static readonly object Sync = new();
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "inkboard-debug.log");

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    public static void WriteException(string title, Exception exception)
    {
        Write($"{title}: {exception.GetType().Name}: {exception.Message}");
        Write(exception.ToString());
    }
}
