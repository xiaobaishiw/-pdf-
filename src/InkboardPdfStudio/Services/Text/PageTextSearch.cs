using System.Text;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Project matches back to the same character anchors as a drag selection. No PDF or raster copies.</summary>
internal static class PageTextSearch
{
    internal static string Normalize(string text) => string.Concat(
        text.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)));

    internal static (PageTextRange? Next, PageTextRange? Wrap) Search(PageTextIndex page, int number,
        string query, bool previous, PageTextRange? active, CancellationToken token)
    {
        var buffer = new StringBuilder();
        var positions = new List<TextAnchor>();
        var current = -1;
        var origin = active?.Atoms.FirstOrDefault();
        for (var i = 0; i < page.Lines.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var line = page.Lines[i];
            if (i > 0)
            {
                var prior = page.Lines[i - 1];
                // A column boundary or paragraph gap cannot be part of a single phrase.
                if (line.Bounds.Bottom < prior.Bounds.Top ||
                    line.Bounds.Top - prior.Bounds.Bottom > Math.Max(prior.Bounds.Height, line.Bounds.Height) * 1.2)
                {
                    buffer.Append('\0');
                    positions.Add(default);
                }
            }
            for (var j = 0; j < line.Atoms.Count; j++)
            {
                var atom = line.Atoms[j];
                if (atom.IsSpace) continue;
                var normalized = Normalize(atom.Value);
                if (origin != null && atom == origin) current = buffer.Length;
                buffer.Append(normalized);
                for (var k = 0; k < normalized.Length; k++) positions.Add(new(i, j));
            }
        }
        var text = buffer.ToString();
        if (text.Length < query.Length) return default;
        var first = previous ? text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase)
                             : text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (first < 0) return default;
        PageTextRange? Select(int start)
        {
            if (start < 0) return null;
            var end = positions[start + query.Length - 1];
            return page.Between(number, positions[start], new(end.Line, end.Offset + 1));
        }
        if (current < 0) return (Select(first), null);
        var next = previous ? current == 0 ? -1 :
                      text.LastIndexOf(query, current - 1, StringComparison.OrdinalIgnoreCase)
                    : text.IndexOf(query, current + 1, StringComparison.OrdinalIgnoreCase);
        return (Select(next), Select(first));
    }
}
