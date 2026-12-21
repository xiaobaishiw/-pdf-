using System.IO;
using System.Security.Cryptography;
using System.Text;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Owned by one open document. The review list can be closed and rebuilt.</summary>
internal sealed class ReviewAgain
{
    private HashSet<string> _keys = new(StringComparer.Ordinal);
    private HashSet<string>? _cleared;
    internal bool CanRestore => _cleared != null;
    internal int Count => _keys.Count;
    internal event Action? Changed;
    internal string[] Snapshot() => _keys.ToArray();

    internal void Load(IEnumerable<string> saved)
    {
        _cleared = null;
        _keys = new(saved, StringComparer.Ordinal);
    }

    internal bool Contains(string key) => _keys.Contains(key);

    internal bool Set(string key, bool present)
    {
        _cleared = null;
        var before = _keys.Contains(key);
        if (present == before) return before;
        if (present) _keys.Add(key);
        else _keys.Remove(key);
        Changed?.Invoke();
        return before;
    }

    internal void ClearOrRestore()
    {
        if (_cleared != null)
        {
            _keys = _cleared;
            _cleared = null;
        }
        else if (_keys.Count > 0)
        {
            _cleared = _keys;
            _keys = new(StringComparer.Ordinal);
        }
        else return;
        Changed?.Invoke();
    }
}

/// <summary>Membership uses the full list, never indices in a filtered view.
/// A changed quote, geometry, stroke pattern, or duplicate count invalidates
/// the match. Undoing that change can restore the original entry.</summary>
internal sealed class ReviewAgainIndex
{
    private readonly Dictionary<ReviewItem, string> _keys = new(ReferenceEqualityComparer.Instance);
    internal ReviewAgain List { get; }
    private ReviewAgainIndex(ReviewAgain list) => List = list;
    internal bool Contains(ReviewItem item) => _keys.TryGetValue(item, out var key) && List.Contains(key);
    internal bool Set(ReviewItem item, bool value) => List.Set(_keys[item], value);
    internal HashSet<object> Selected()
    {
        var result = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var (row, id) in _keys)
            if (List.Contains(id)) result.Add(row);
        return result;
    }

    internal static ReviewAgainIndex Build(ReviewAgain list, IReadOnlyList<ReviewItem> items,
        IReadOnlyDictionary<int, HandwritingPageState> ink, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = new ReviewAgainIndex(list);
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Flush()
        {
            writer.Flush();
            hash.AppendData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)));
            buffer.SetLength(0);
        }
        void Point(System.Windows.Point p)
        {
            writer.Write(p.X);
            writer.Write(p.Y);
        }
        byte[] InkKey(HandwritingPageState page, bool marker)
        {
            writer.Write(page.PageNumber);
            writer.Write(page.LayoutWidth);
            writer.Write(page.LayoutHeight);
            writer.Write(marker);
            foreach (var stroke in page.Strokes)
            {
                token.ThrowIfCancellationRequested();
                if ((stroke.Tool == EditorToolKind.Highlighter) != marker) continue;
                writer.Write((int)stroke.Tool);
                writer.Write(stroke.Color.R);
                writer.Write(stroke.Color.G);
                writer.Write(stroke.Color.B);
                writer.Write(stroke.Thickness);
                writer.Write(stroke.Opacity);
                writer.Write(stroke.SmoothLines);
                writer.Write(stroke.Points.Count);
                for (var i = 0; i < stroke.Points.Count; i++)
                {
                    if ((i & 1023) == 0) { token.ThrowIfCancellationRequested(); Flush(); }
                    var p = stroke.Points[i];
                    writer.Write(p.X);
                    writer.Write(p.Y);
                    writer.Write(p.Pressure);
                }
            }
            Flush();
            return hash.GetHashAndReset();
        }

        // A resolved quote is identified by its text and quads. Unresolved
        // ink has no text, so compare its pen group on that page. A handwritten
        // margin note must not displace an unrelated highlighted sentence.
        var pages = new Dictionary<(int PageNumber, bool Highlighter), byte[]>();
        foreach (var group in items.Where(ReviewBatch.Grouped).Select(x => (x.PageNumber, x.Highlighter)).Distinct())
            if (ink.TryGetValue(group.PageNumber, out var page))
                pages[group] = InkKey(page, group.Highlighter);
        var groups = new Dictionary<string, List<ReviewItem>>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            writer.Write(item.PageNumber);
            writer.Write((int)item.Kind);
            writer.Write(item.External);
            writer.Write(item.Label);
            writer.Write(item.Text);
            writer.Write(item.Quote);
            writer.Write(item.Partial);
            writer.Write(item.Strokes);
            writer.Write(item.Highlighter);
            // The cue for an ink group comes from WPF's ISF preview, which
            // rounds coordinates. Its authored points and colors are already
            // fully checked below. Never key a group by that lossy cue.
            if (!ReviewBatch.Grouped(item))
            {
                Point(item.Fraction);
                writer.Write(item.Accent.HasValue);
                if (item.Accent is { } color)
                {
                    writer.Write(color.A);
                    writer.Write(color.R);
                    writer.Write(color.G);
                    writer.Write(color.B);
                }
            }
            writer.Write(item.Quads.Length);
            foreach (var q in item.Quads)
            {
                Point(q.TopLeft);
                Point(q.TopRight);
                Point(q.BottomRight);
                Point(q.BottomLeft);
            }
            if (ReviewBatch.Grouped(item))
            {
                // Never match a count alone if a page could not be captured.
                writer.Write(pages.TryGetValue((item.PageNumber, item.Highlighter), out var digest)
                    ? digest : Guid.NewGuid().ToByteArray());
            }
            Flush();
            var id = Convert.ToHexString(hash.GetHashAndReset());
            if (!groups.TryGetValue(id, out var group)) groups[id] = group = [];
            group.Add(item);
        }
        foreach (var (id, rows) in groups)
        {
            token.ThrowIfCancellationRequested();
            for (int n = 0; n < rows.Count; n++)
            {
                var key = rows.Count == 1 ? id : Convert.ToHexString(SHA256.HashData(
                    Encoding.ASCII.GetBytes(FormattableString.Invariant($"{id}.{rows.Count}.{n}"))));
                result._keys.Add(rows[n], key);
            }
        }
        return result;
    }
}
