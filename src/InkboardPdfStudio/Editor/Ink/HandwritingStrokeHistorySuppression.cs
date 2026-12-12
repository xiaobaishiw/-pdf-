using System.Windows.Ink;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingStrokeHistorySuppression
{
    private static readonly object SyncRoot = new();
    private static readonly HashSet<StrokeCollection> SuppressedCollections = new();

    public static IDisposable Begin(StrokeCollection strokes)
    {
        lock (SyncRoot)
        {
            SuppressedCollections.Add(strokes);
        }

        return new Scope(strokes);
    }

    public static bool IsSuppressed(StrokeCollection strokes)
    {
        lock (SyncRoot)
        {
            return SuppressedCollections.Contains(strokes);
        }
    }

    private sealed class Scope(StrokeCollection strokes) : IDisposable
    {
        public void Dispose()
        {
            lock (SyncRoot)
            {
                SuppressedCollections.Remove(strokes);
            }
        }
    }
}
