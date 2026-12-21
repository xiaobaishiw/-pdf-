using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Follow Inkboard's own quad annotations through a move or reflow. External annotations remain untouched.</summary>
internal static class PdfTextAnchors
{
    public static Point Map(Rect from, Rect to, Point point) =>
        new(to.Left + (point.X - from.Left) * to.Width / from.Width,
            to.Top + (point.Y - from.Top) * to.Height / from.Height);

    public static PdfStudioState Reposition(PdfStudioState state, PageCoordinates space, PdfEditBlock target,
        Rect destination, bool deleting, string? writtenBox, byte[] previous, byte[] current)
    {
        if (target.Image is null && target.TextBox is null && target.ScanChange is null) return state;
        // A scan has no source PDF glyphs. Anchor the highlighted fragment to
        // OCR atoms so moving a paragraph never expands a word to the whole box.
        Glyph[]? before = target.ScanChange == null ? null :
            target.SourceLines.SelectMany((line, row) => line.Atoms.Where(a => !a.IsSpace)
                .Select(a => new Glyph(row, a))).ToArray();
        Glyph[]? after = null;
        bool Affected(TextQuad quad)
        {
            if (target.TextBox is not { } box) return target.Bounds.Contains(quad.Center);
            if (!target.Bounds.IntersectsWith(quad.Bounds)) return false;
            // A neighbouring phrase may sit in the empty part of a wide text box.
            // Only move/delete markup that covers glyphs owned by this block.
            var owner = box.Modified || box.Replaces.Count == 0 ? box.Id : null;
            before ??= Read(previous, target.Page, target.Bounds, owner);
            return before.Any(g => quad.Contains(g.Atom.Quad.Center, .15));
        }
        var marks = new List<PdfTextMark>(state.Marks.Count);
        var changed = false;
        foreach (var mark in state.Marks)
        {
            if (mark.PageNumber != target.Page || mark.PictureId != null)
            {
                marks.Add(mark);
                continue;
            }
            var source = mark.Quads(space).ToArray();
            var affected = source.Where(Affected).ToArray();
            if (affected.Length == 0)
            {
                marks.Add(mark);
                continue;
            }

            changed = true;
            var result = source.Except(affected).ToList();
            // A single highlight can span both the selected word and the scanned
            // neighbours. Only reflow (or delete) its intersection with the word.
            if (target.ScanChange?.Fragment is { } fragment)
            {
                foreach (var line in fragment.Remaining())
                foreach (var quad in affected)
                {
                    var kept = line.Atoms.Where(a => !a.IsSpace && quad.Contains(a.Quad.Center, .15)).ToArray();
                    if (kept.Length == 0) continue;
                    var from = Math.Max(0, quad.Projection(kept[0].Quad.TopLeft));
                    var to = Math.Min(1, quad.Projection(kept[^1].Quad.TopRight));
                    if (to > from) result.Add(quad.Slice(from, to));
                }
            }
            if (!deleting)
            {
                if (target.Image != null)
                    result.AddRange(affected.Select(q => q.Map(p => Map(target.Bounds, destination, p))));
                else
                {
                    after ??= Read(current, target.Page, destination, writtenBox);
                    result.AddRange(Reflow(before!, after, affected));
                }
            }
            if (result.Count > 0)
            {
                var updated = PdfTextMark.Create(target.Page, mark.Kind, mark.Color, space, result);
                marks.Add(mark with { Points = updated.Points });
            }
        }
        return changed ? state with { Marks = marks } : state;
    }

    private sealed record Glyph(int Row, TextAtom Atom);

    private static Glyph[] Read(byte[] bytes, int page, Rect area, string? owner)
    {
        using var file = new PdfDocument(PdfReaders.Open(bytes));
        var analysis = PdfPageAnalysis.Read(file.GetPage(page), default);
        var program = PdfContentProgram.Read(file.GetPage(page), default);
        return PageTextIndex.Ordered(analysis.Lines).SelectMany((line, row) => line.Atoms
            .Where(a => !a.IsSpace && a.Origin != TextOrigin.EmbeddedOcr && a.Run >= 0 &&
                program.Owner(analysis.Runs[a.Run].Operator) == owner && (owner != null || area.Contains(a.Quad.Center)))
            .Select(a => new Glyph(row, a))).ToArray();
    }

    // Work in non-space glyph offsets, so font substitutions, soft breaks, and the PDF writer's
    // grouping of text runs do not affect the anchor. Keep common prefixes and suffixes exactly.
    private static IEnumerable<TextQuad> Reflow(Glyph[] before, Glyph[] after, TextQuad[] selected)
    {
        bool Same(int i, int j) => before[i].Atom.Value == after[j].Atom.Value;
        int left = 0, right = 0;
        var limit = Math.Min(before.Length, after.Length);
        while (left < limit && Same(left, left)) left++;
        while (right < limit - left && Same(before.Length - 1 - right, after.Length - 1 - right)) right++;
        var delta = after.Length - before.Length;
        bool Contains(Glyph g) => selected.Any(q => q.Contains(g.Atom.Quad.Center, .15));
        var first = Array.FindIndex(before, Contains);
        var end = Array.FindLastIndex(before, Contains) + 1;
        if (first < 0 || after.Length == 0)
            throw new InvalidDataException("无法定位原有标记。请先移除该处的高亮或划线后重试。");
        var start = first < left ? first : first >= before.Length - right ? first + delta : left;
        var stop = end <= left ? end : end > before.Length - right ? end + delta : after.Length - right;
        // A wholly removed phrase takes its markup with it. It comes back on undo.
        return Quadrilaterals(after.Skip(start).Take(stop - start));
    }

    private static IEnumerable<TextQuad> Quadrilaterals(IEnumerable<Glyph> glyphs)
    {
        foreach (var row in glyphs.GroupBy(g => g.Row))
        {
            var start = row.First().Atom.Quad;
            var end = row.Last().Atom.Quad;
            yield return new(start.TopLeft, end.TopRight, start.BottomLeft, end.BottomRight);
        }
    }
}
