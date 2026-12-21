using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>One tab's recently rendered bitmaps. Visible pages keep their own reference.</summary>
internal sealed class PageImageCache(int capacity = 8, long byteLimit = PageImageCache.DefaultByteLimit)
{
    internal const long DefaultByteLimit = 128L * 1024 * 1024;

    private sealed record Entry((int Page, int Bucket) Key, ImageSource Image, long Bytes);
    private readonly Dictionary<(int Page, int Bucket), LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _recency = new();
    private readonly object _sync = new();
    internal long Bytes { get; private set; }
    internal int Count => _entries.Count;

    internal bool TryGet((int Page, int Bucket) key, out ImageSource image)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out var node))
            {
                image = null!;
                return false;
            }

            _recency.Remove(node);
            _recency.AddFirst(node);
            image = node.Value.Image;
            return true;
        }
    }

    internal void Store((int Page, int Bucket) key, ImageSource image)
    {
        var bytes = image is BitmapSource bitmap
            ? ((long)bitmap.PixelWidth * Math.Max(32, bitmap.Format.BitsPerPixel) + 31) / 32 * 4 * bitmap.PixelHeight
            : 0;
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var previous)) Remove(previous);
            if (bytes > byteLimit) return;
            _entries.Add(key, _recency.AddFirst(new Entry(key, image, bytes)));
            Bytes += bytes;
            while ((_entries.Count > capacity || Bytes > byteLimit) && _recency.Last is { } last)
                Remove(last);
        }
    }

    internal void Invalidate(IEnumerable<int> pages)
    {
        var affected = pages.ToHashSet();
        lock (_sync)
        {
            foreach (var node in _entries.Values.Where(n => affected.Contains(n.Value.Key.Page)).ToArray())
                Remove(node);
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        Bytes -= node.Value.Bytes;
        _entries.Remove(node.Value.Key);
        _recency.Remove(node);
    }

    internal void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            _recency.Clear();
            Bytes = 0;
        }
    }
}
