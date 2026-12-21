using System.Text;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Small result anchors. The full page index can be evicted while results stay visible.</summary>
internal sealed record TextSearchHit(int PageNumber, TextAnchor Start, TextAnchor End, TextAtom First, TextAtom Last,
    string Before, string Match, string After, string SourceLabel)
{
    public string Label => $"第 {PageNumber} 页  ·  {SourceLabel}";
    public string Description => $"{Label}  {Before}{Match}{After}";

    internal PageTextRange? Resolve(PageTextIndex page)
    {
        if (Start.Line < 0 || Start.Line > End.Line || End.Line >= page.Lines.Count ||
            Start.Offset < 0 || Start.Offset >= page.Lines[Start.Line].Atoms.Count ||
            End.Offset < 1 || End.Offset > page.Lines[End.Line].Atoms.Count ||
            page.Lines[Start.Line].Atoms[Start.Offset] != First || page.Lines[End.Line].Atoms[End.Offset - 1] != Last)
            return null;
        return page.Between(PageNumber, Start, End);
    }
}

/// <summary>Project matches back to the same character anchors as a drag selection. No PDF or raster copies.</summary>
internal static class PageTextSearch
{
    internal static string Normalize(string text) => string.Concat(
        text.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));

    private sealed record Projection(string Text, List<TextAnchor> Positions, int Current)
    {
        public (TextAnchor Start, TextAnchor End) Span(int start, int length)
        {
            var end = Positions[start + length - 1];
            return (Positions[start], new(end.Line, end.Offset + 1));
        }
    }

    private static Projection Project(PageTextIndex page, TextAtom? origin, CancellationToken token)
    {
        var buffer = new StringBuilder();
        var positions = new List<TextAnchor>();
        var current = -1;
        for (var i = 0; i < page.Lines.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var line = page.Lines[i];
            if (i > 0)
            {
                var prior = page.Lines[i - 1];
                // Preserve soft wraps. Never join unrelated columns or paragraphs.
                var unit = Math.Max(prior.Bounds.Height, line.Bounds.Height);
                if (line.Bounds.Bottom < prior.Bounds.Top || line.Bounds.Top - prior.Bounds.Bottom > unit * 1.2 ||
                    Math.Max(line.Bounds.Left - prior.Bounds.Right, prior.Bounds.Left - line.Bounds.Right) > unit * 2.5)
                {
                    buffer.Append('\0');
                    positions.Add(default);
                }
            }
            for (var j = 0; j < line.Atoms.Count; j++)
            {
                if ((j & 1023) == 0) token.ThrowIfCancellationRequested();
                var atom = line.Atoms[j];
                if (atom.IsSpace) continue;
                var normalized = atom.Value.Length == 1 && char.IsAscii(atom.Value[0]) ? atom.Value : Normalize(atom.Value);
                if (origin != null && atom == origin) current = buffer.Length;
                buffer.Append(normalized);
                for (var k = 0; k < normalized.Length; k++) positions.Add(new(i, j));
            }
        }
        return new(buffer.ToString(), positions, current);
    }

    internal static (PageTextRange? Next, PageTextRange? Wrap) Search(PageTextIndex page, int number,
        string query, bool previous, PageTextRange? active, CancellationToken token)
    {
        if (query.Length == 0 || query.Contains('\0')) return default;
        var map = Project(page, active?.Atoms.FirstOrDefault(), token);
        var text = map.Text;
        if (text.Length < query.Length) return default;
        var first = previous ? text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase)
                             : text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (first < 0) return default;
        PageTextRange? Select(int start)
        {
            if (start < 0) return null;
            var (from, to) = map.Span(start, query.Length);
            return page.Between(number, from, to);
        }
        if (map.Current < 0) return (Select(first), null);
        // Support overlapping phrases in both directions (e.g. "ana" in "banana").
        var next = previous ? map.Current == 0 ? -1 :
                      text.LastIndexOf(query, Math.Min(text.Length - 1, map.Current + query.Length - 2), StringComparison.OrdinalIgnoreCase)
                    : text.IndexOf(query, map.Current + 1, StringComparison.OrdinalIgnoreCase);
        return (Select(next), Select(first));
    }

    internal sealed record Batch(IReadOnlyList<TextSearchHit> Hits, int? NextOffset);

    internal static Batch FindAll(PageTextIndex page, int number, string query, int offset, int limit,
        bool imagesOnly, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (limit <= 0 || offset < 0) throw new ArgumentOutOfRangeException();
        if (query.Length == 0 || query.Contains('\0')) return new([], null);
        var map = Project(page, null, token);
        var results = new List<TextSearchHit>();
        (TextAnchor Start, TextAnchor End)? previous = null;
        while (offset <= map.Text.Length - query.Length)
        {
            token.ThrowIfCancellationRequested();
            var start = map.Text.IndexOf(query, offset, StringComparison.OrdinalIgnoreCase);
            if (start < 0) break;
            var span = map.Span(start, query.Length);
            offset = start + 1;
            if (span == previous) continue; // A ligature may expand to several identical characters.
            previous = span;
            var (from, to) = span;
            var first = page.Lines[from.Line].Atoms;
            var last = page.Lines[to.Line].Atoms;
            var image = false;
            var native = false;
            var excerpt = new StringBuilder();
            for (var row = from.Line; row <= to.Line; row++)
            {
                if (row != from.Line) excerpt.Append(' ');
                var line = page.Lines[row].Atoms;
                int end = row == to.Line ? to.Offset : line.Count;
                for (var j = row == from.Line ? from.Offset : 0; j < end; j++)
                {
                    var atom = line[j];
                    if (!atom.IsSpace)
                    {
                        if (atom.IsImageText) image = true;
                        else native = true;
                    }
                    if (excerpt.Length < 64) excerpt.Append(atom.IsSpace ? " " : atom.Value);
                }
            }
            if (imagesOnly && !image) continue;
            if (results.Count == limit) return new(results, start);
            var left = Math.Max(0, from.Offset - 14);
            var right = Math.Min(last.Count, to.Offset + 28);
            var before = (left > 0 ? "…" : "") + Context(first, left, from.Offset);
            var after = Context(last, to.Offset, right) + (right < last.Count ? "…" : "");
            var label = image ? native ? "混排" : "识别文字" : "原生文字";
            results.Add(new(number, from, to, first[from.Offset], last[to.Offset - 1],
                before, excerpt.Length >= 64 ? excerpt + "…" : excerpt.ToString(), after, label));
        }
        return new(results, null);

        static string Context(IReadOnlyList<TextAtom> atoms, int start, int stop) =>
            string.Concat(atoms.Skip(start).Take(stop - start).Select(a => a.IsSpace ? " " : a.Value));
    }
}
