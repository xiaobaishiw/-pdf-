using System.Text;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static class PdfParagraphs
{
    private static bool FixedPitch(PdfTextStyle style) => style.Family is "Consolas" or "Courier New";

    // Combine only the original, fully removable PDF drawing operations whose
    // glyphs are actually selected. A bounding rectangle cannot identify a
    // column, a table cell, or the original owners of an existing Inkboard box.
    internal static PdfEditBlock? JoinSelection(IReadOnlyList<PdfEditBlock> blocks, PageTextRange range)
    {
        if (range.Atoms.Count > 100000) return null;
        var native = blocks.Where(b => b.Page == range.PageNumber && b.Kind == PdfBlockKind.Text &&
            b.Editable && b.SourceLines.Count != 0 && b.TextBox is { Rotation: 0, Replaces.Count: > 0, SourceFingerprint: not null })
            .ToArray();
        var parts = new List<PdfEditBlock>();
        foreach (var atom in range.Atoms)
        {
            if (atom.IsSpace) continue;
            var point = atom.Quad.Center;
            if (parts.Count > 0 && parts[^1].Covers(point)) continue;
            var owner = native.FirstOrDefault(b => b.Bounds.Contains(point) && b.Covers(point));
            if (owner == null || parts.Count >= 64 || parts.Contains(owner)) return null;
            parts.Add(owner);
        }
        if (parts.Count < 2) return null;
        var first = parts[0];
        var basis = first.TextBox!;
        var em = basis.Style.Size;
        if (parts.Any(b => b.SourceClip != first.SourceClip ||
            b.TextBox!.SourceFingerprint != basis.SourceFingerprint || FixedPitch(b.TextBox.Style) ||
            Math.Abs(b.TextBox.Style.Size - em) > em * .17)) return null;
        var lines = parts.SelectMany(b => b.SourceLines).ToArray();
        if (lines.Length > 64) return null;
        var pitch = (lines[^1].Bounds.Top - lines[0].Bounds.Top) / (lines.Length - 1);
        if (pitch < .92 * em || pitch > 1.92 * em) return null;
        for (int i = 1; i < lines.Length; i++)
        {
            var a = lines[i-1].Bounds;
            var b = lines[i].Bounds;
            if (Math.Abs(b.Top - a.Top - pitch) > .23 * em ||
                Math.Abs(b.Left - lines[0].Bounds.Left) > 2.2 * em ||
                Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) < Math.Min(a.Width, b.Width) * .55)
                return null;
        }
        var bounds = parts.Aggregate(Rect.Empty, (rect, part) => Rect.Union(rect, part.Bounds));
        var ids = parts.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        // Do not cross a separate caption, chart label or an intervening picture.
        foreach (var other in blocks)
        {
            if (ids.Contains(other.Id) || other.Page != first.Page || other.Kind == PdfBlockKind.Scan) continue;
            if (other.Kind == PdfBlockKind.Picture && !other.Editable && other.Bounds.Contains(bounds)) continue;
            if (other.Occupied.Any(area => Rect.Intersect(bounds, area) is { Width: > 1, Height: > 1 })) return null;
        }
        var text = new StringBuilder();
        var spans = new List<TextStyleSpan>();
        for (var i = 0; i < parts.Count; i++)
        {
            var box = parts[i].TextBox!;
            if (i > 0)
            {
                var prior = parts[i - 1].SourceLines[^1];
                text.Append(Separator(prior.Text, parts[i].SourceLines[0].Text, prior.Bounds.Width < bounds.Width * .75));
            }
            var offset = text.Length;
            text.Append(box.Text);
            if (text.Length > 100000) return null;
            int start = 0;
            foreach (var span in box.Formatting)
            {
                if (span.Start > start && box.Style != basis.Style)
                    spans.Add(new(offset + start, span.Start - start, box.Style));
                if (span.Style != basis.Style) spans.Add(span with { Start = offset + span.Start });
                start = span.Start + span.Length;
            }
            if (start < box.Text.Length && box.Style != basis.Style)
                spans.Add(new(offset + start, box.Text.Length - start, box.Style));
        }
        var operators = parts.SelectMany(p => p.TextBox!.Replaces).ToArray();
        if (operators.Distinct().Count() != operators.Length) return null;
        return first with
        {
            Bounds = bounds, SourceLines = lines, JoinedIds = ids,
            TextAreas = parts.SelectMany(p => p.Occupied).ToArray(),
            FontNote = parts.Select(p => p.FontNote).FirstOrDefault(note => note != null),
            TextBox = basis with
            {
                Text = text.ToString(), Formatting = spans, X = bounds.X, Y = bounds.Y,
                Width = bounds.Width, Height = bounds.Height, LineSpacing = pitch, Replaces = operators
            }
        };
    }

    internal static bool ListStart(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return false;
        if ("•▪●◦◆▶‣◇○".Contains(text[0])) return true;
        if (text.Length < 2) return false;
        if ("-*–—+".Contains(text[0]) && char.IsWhiteSpace(text[1])) return true;
        var start = text[0] is '(' or '（' ? 1 : 0;
        var i = start;
        while (i < text.Length && (char.IsDigit(text[i]) || "一二三四五六七八九十".Contains(text[i]))) i++;
        if (i == start && char.IsAsciiLetter(text[i])) i++;
        if (i == start || i > 6 || i == text.Length) return false;
        return "、)）".Contains(text[i]) || text[i] == '.' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]));
    }

    internal static string Separator(ReadOnlySpan<char> left, ReadOnlySpan<char> right, bool shortLine, bool explicitFlow = false)
    {
        var a = left.TrimEnd();
        var b = right.TrimStart();
        if (a.IsEmpty || b.IsEmpty || ListStart(b) || right.Length - b.Length >= 2 ||
            !explicitFlow && (shortLine || "。？！：.?!:".Contains(a[^1]))) return "\n";
        // Keep typed spaces, Latin word boundaries and hyphenated words. Do
        // not add gaps around CJK glyphs, quotes and closing punctuation.
        if (a.Length != left.Length || b.Length != right.Length || a[^1] >= 0x2e80 || b[0] >= 0x2e80 ||
            "-‐‑/([{“‘".Contains(a[^1]) || ".,;:!?)］]}”’".Contains(b[0])) return "";
        return " ";
    }

    internal static bool CanFlow(PdfTextBox box) => box.Text.Length <= 100000 && box.Text.Contains('\n') &&
        !box.Text.Contains('\t') && !FixedPitch(box.Style) && box.Formatting.All(span =>
            span.Start >= 0 && span.Length >= 0 && span.Start <= box.Text.Length - span.Length);

    // Translate UTF-16 offsets once so both run boundaries and the selection
    // survive a mix of CJK joins (zero characters) and English joins (one).
    internal static (PdfTextBox Box, int Start, int Length) Flow(PdfTextBox box, int start, int length)
    {
        if (!CanFlow(box)) return (box, start, length);
        var value = box.Text;
        var text = new StringBuilder(value.Length);
        var offsets = new int[value.Length + 1];
        start = Math.Clamp(start, 0, value.Length);
        int end = start + Math.Clamp(length, 0, value.Length - start);
        int line = 0;
        for (int i = 0; i < value.Length; i++)
        {
            offsets[i] = text.Length;
            if (value[i] != '\n') text.Append(value[i]);
            else
            {
                var next = value.IndexOf('\n', i + 1);
                if (next < 0) next = value.Length;
                if (length > 0 && (i < start || i >= end)) text.Append('\n');
                else text.Append(Separator(value.AsSpan(line, i - line), value.AsSpan(i + 1, next - i - 1),
                    shortLine: false, explicitFlow: true));
                line = i + 1;
            }
        }
        offsets[^1] = text.Length;
        var result = text.ToString();
        if (result == value) return (box, start, length);
        var spans = box.Formatting.Select(span => span with
        {
            Start = offsets[span.Start], Length = offsets[span.Start + span.Length] - offsets[span.Start]
        }).Where(span => span.Length > 0).ToArray();
        return (box with { Text = result, Formatting = spans, SplitAt = 0 }, offsets[start], offsets[end] - offsets[start]);
    }
}
