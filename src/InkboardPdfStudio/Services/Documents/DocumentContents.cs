using System.Windows;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

internal sealed record ContentsEntry(string Title, int PageNumber, int Depth = 0, Point? Fraction = null)
{
    public string PageLabel => PageNumber == 0 ? "" : PageNumber.ToString();
    public Thickness Indent => new(Math.Min(Depth, 4) * 12, 0, 0, 0);
    public bool CanNavigate => PageNumber > 0;
    public string Description => CanNavigate ? $"{Title}  ·  第 {PageNumber} 页" : Title;
}

internal sealed record DocumentContents(IReadOnlyList<ContentsEntry> Entries, int Skipped, bool Limited)
{
    private const int ItemLimit = 8192;
    private const int MaxDepth = 32;

    // Follow only local PDF destinations. Never dispatch links, launch actions,
    // JavaScript, or additional actions attached to an outline item.
    internal static DocumentContents Read(PdfEngineDocument source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var reader = PdfReaders.Open(source.Content);
        using var pdf = new PdfDocument(reader);
        var catalog = pdf.GetCatalog().GetPdfObject();
        var root = catalog.GetAsDictionary(PdfName.Outlines)?.GetAsDictionary(PdfName.First);
        if (root == null) return new([], 0, false);
        var entries = new List<ContentsEntry>();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<(PdfDictionary Item, int Depth)>();
        var destinations = new LocalDestinations(pdf, source.PageLayouts, token);
        var skipped = 0;
        var limited = false;
        todo.Push((root, 0));
        while (todo.TryPop(out var node))
        {
            token.ThrowIfCancellationRequested();
            if (seen.Count >= ItemLimit) { limited = true; break; }
            var (item, depth) = node;
            if (!seen.Add(item)) { limited = true; continue; }
            try
            {
                if (item.GetAsDictionary(PdfName.Next) is { } next) todo.Push((next, depth));
                var child = item.GetAsDictionary(PdfName.First);
                if (child != null)
                {
                    if (depth < MaxDepth) todo.Push((child, depth + 1));
                    else limited = true;
                }
                var title = Clean(item.GetAsString(PdfName.Title)?.ToUnicodeString() ?? "", 240);
                if (destinations.Read(item, ref limited) is { } target)
                {
                    var number = target.Page;
                    entries.Add(new(title.Length == 0 ? $"第 {number} 页" : title, number, depth, target.Fraction));
                }
                else if (child != null && title.Length > 0) entries.Add(new(title, 0, depth));
                else skipped++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { skipped++; }
        }
        return new(entries, skipped, limited);
    }

    // "页首摘录" is explicitly a preview, never a synthesized PDF bookmark.
    internal static ContentsEntry PagePreview(int page, PageTextIndex? index)
    {
        if (index != null)
        {
            var bounds = index.Space.Bounds;
            double Rank(TextLine line)
            {
                // Measure the heading in its own reading direction so rotation
                // does not turn the height of a title into a column's width.
                var glyph = line.Atoms[0].Quad;
                var down = glyph.BottomLeft - glyph.TopLeft;
                if (down.Length < .001) return -1;
                down.Normalize();
                var height = Math.Abs(down.X) * bounds.Width + Math.Abs(down.Y) * bounds.Height;
                var corner = new Point(down.X < 0 ? bounds.Right : bounds.Left, down.Y < 0 ? bounds.Bottom : bounds.Top);
                var offset = Vector.Multiply(glyph.TopLeft - corner, down) / height;
                return offset > .5 ? -1 : Math.Min(.1, glyph.Height / height) - .038 * offset;
            }
            var best = index.Lines
                .Where(l => l.Atoms.Count is > 0 and <= 1024 && l.Confidence >= .72)
                .Select(l => (Text: Clean(l.Text, 85), Score: Rank(l)))
                .Where(x => x.Score > -1 && x.Text.Length > 1 && x.Text.Any(char.IsLetter))
                .OrderByDescending(x => x.Score).FirstOrDefault();
            if (!string.IsNullOrEmpty(best.Text)) return new(best.Text, page);
        }
        return new($"第 {page} 页", page);
    }

    private static string Clean(string text, int length)
    {
        var clean = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        clean = string.Concat(clean.Where(c => !char.IsControl(c)));
        if (clean.Length <= length) return clean;
        return clean[..(char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length)] + "…";
    }
}
