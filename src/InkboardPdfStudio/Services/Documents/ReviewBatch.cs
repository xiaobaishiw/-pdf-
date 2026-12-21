using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>The questions the user started with. Additions belong to the next
/// round started from the list. A changed or removed question invalidates the batch.</summary>
internal sealed class ReviewBatch
{
    private readonly ReviewItem[] _original;
    private readonly int _available;
    private readonly IReadOnlyDictionary<int, HandwritingPageState> _ink;
    internal int Document { get; }
    internal IEnumerable<int> InkPages => _ink.Keys;

    internal ReviewBatch(int document, IReadOnlyList<ReviewItem> items,
        IReadOnlyDictionary<int, HandwritingPageState> ink, int? available = null)
    {
        Document = document;
        _original = items.ToArray();
        _available = available ?? items.Count;
        _ink = ink;
    }

    internal sealed record Match(Dictionary<ReviewItem, ReviewItem> Links, bool Added);

    internal static bool Grouped(ReviewItem item) =>
        item.Kind == ReviewKind.Ink && !item.External && item.Quote.Length == 0;

    // The first point and color of a page-level ink summary may change when
    // someone writes above existing notes. Prove the original strokes remain
    // before accepting such a group. Do not rely on a page number or count alone.
    private sealed class Identity : IEqualityComparer<ReviewItem>
    {
        internal static readonly Identity Instance = new();
        public int GetHashCode(ReviewItem item) => HashCode.Combine(item.PageNumber, item.Kind, item.External,
            item.Label, item.Text, item.Quote, item.Partial, Grouped(item) ? default : item.Fraction);

        public bool Equals(ReviewItem? a, ReviewItem? b) => ReferenceEquals(a, b) ||
            a != null && b != null && a.PageNumber == b.PageNumber && a.Kind == b.Kind &&
            a.Label == b.Label && a.External == b.External && a.Text == b.Text &&
            a.Quote == b.Quote && a.Partial == b.Partial && (Grouped(a) ||
                a.Fraction == b.Fraction && a.Accent == b.Accent &&
                a.Quads.AsSpan().SequenceEqual(b.Quads) && (a.Kind == ReviewKind.Ink && !a.External || a.Strokes == b.Strokes));
    }

    internal Match? Reconcile(IReadOnlyList<ReviewItem> current,
        IReadOnlyDictionary<int, HandwritingPageState> ink, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (current.Count < _original.Length) return null;
        foreach (var (page, before) in _ink)
        {
            if (!ink.TryGetValue(page, out var after) || !Retained(before, after, token)) return null;
        }
        var slots = new Dictionary<ReviewItem, Queue<ReviewItem>>(Identity.Instance);
        foreach (var item in current)
        {
            token.ThrowIfCancellationRequested();
            if (!slots.TryGetValue(item, out var queue)) slots[item] = queue = new();
            queue.Enqueue(item);
        }
        var added = current.Count > _available;
        var links = new Dictionary<ReviewItem, ReviewItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in _original)
        {
            token.ThrowIfCancellationRequested();
            if (!slots.TryGetValue(item, out var queue) || !queue.TryDequeue(out var live) ||
                live.Strokes < item.Strokes || Grouped(item) && !_ink.ContainsKey(item.PageNumber)) return null;
            if (live.Strokes > item.Strokes) added = true;
            links[item] = live;
        }
        return new(links, added);
    }

    // Existing application-owned snapshots share immutable points with save
    // and undo. Appending is safe. Erasing, moving or reordering is not.
    private static bool Retained(HandwritingPageState before, HandwritingPageState after, CancellationToken token)
    {
        if (ReferenceEquals(before, after)) return true;
        if (before.PageNumber != after.PageNumber || before.LayoutWidth != after.LayoutWidth ||
            before.LayoutHeight != after.LayoutHeight || before.Strokes.Count > after.Strokes.Count) return false;
        for (var i = 0; i < before.Strokes.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var old = before.Strokes[i];
            var live = after.Strokes[i];
            if (ReferenceEquals(old, live)) continue;
            if (old.Tool != live.Tool || old.Color != live.Color || old.SmoothLines != live.SmoothLines ||
                Math.Abs(old.Thickness - live.Thickness) > .04 || Math.Abs(old.Opacity - live.Opacity) > .001 ||
                old.Points.Count != live.Points.Count) return false;
            for (var n = 0; n < old.Points.Count; n++)
            {
                if ((n & 2047) == 0) token.ThrowIfCancellationRequested();
                var a = old.Points[n];
                var b = live.Points[n];
                // ISF can round WPF coordinates when an undo restores a page.
                if (!(Math.Abs(a.X - b.X) <= .04 && Math.Abs(a.Y - b.Y) <= .04 &&
                    Math.Abs(a.Pressure - b.Pressure) <= .002)) return false;
            }
        }
        return true;
    }
}
