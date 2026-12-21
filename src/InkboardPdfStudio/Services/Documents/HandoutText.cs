using System.IO;
using System.Text;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Optional, page-local search layer for a newly rendered handout.</summary>
internal sealed class HandoutText(HandwritingDocumentState state, IReadOnlyDictionary<int, RecognizedPage> recognition)
{
    private readonly ILookup<int, HandwritingImageState> _pictures = (state.Images ?? []).ToLookup(x => x.PageNumber);
    private readonly ILookup<int, HandwritingShapeState> _shapes = (state.Shapes ?? []).ToLookup(x => x.PageNumber);
    private readonly SearchLayerProof _written = new();
    private readonly PositionedSearchRows _rows = new();
    private PdfFont? _font;
    internal void Complete(PdfDocument pdf, CancellationToken token) => _rows.Complete(pdf, token);
    internal void Verify(PdfPage page, int original, CancellationToken token) => _written.Verify(page, original, token);
    internal int SearchablePages => _written.Count;
    internal int SkippedLines { get; private set; }

    internal void Append(PdfPage source, int original, PdfPage target, HandwritingPageState? layout, CancellationToken token)
    {
        var analysis = PdfPageAnalysis.Read(source, token);
        var space = analysis.Space;
        var recognitionPage = recognition.GetValueOrDefault(original);
        if (recognitionPage != null && recognitionPage.Space != space)
            throw new InvalidDataException($"第 {original} 页的尺寸或方向已改变，请重新识别后再导出正文。");
        var images = _pictures[original].Select(p => new PageTextOverlays.Picture(p.ImageId,
            new Rect(p.X, p.Y, p.Width, p.Height), p.Rotation)).ToArray();
        var index = PageTextOverlays.Merge(new PageTextIndex(space, analysis.Lines), recognitionPage, images);
        var size = layout is { LayoutWidth: > 0, LayoutHeight: > 0 }
            ? new Size(layout.LayoutWidth, layout.LayoutHeight) : space.Size;
        var covers = _shapes[original].Where(s => s.FillColor is { A: 255 } && s.Width > 0 && s.Height > 0)
            .Select(s => space.FromView(new Rect(s.X, s.Y, s.Width, s.Height), size)).ToArray();

        // Display coordinates already incorporate the original rotation and
        // crop. The target is upright with a zero origin and physical point units.
        var bounds = target.GetPageSize();
        Point Map(Point p) => new(p.X * bounds.GetWidth() / space.Size.Width,
            bounds.GetHeight() - p.Y * bounds.GetHeight() / space.Size.Height);
        bool Eligible(TextAtom atom)
        {
            if (atom.IsUncertain && !atom.Corrected || atom.Value.Length == 0 ||
                atom.Value.Contains('\uFFFD') || atom.Value.Any(char.IsControl)) return false;
            var q = atom.Quad;
            if (!(q.Width > 0 && q.Height > 0) || !space.Bounds.Contains(q.Bounds) ||
                covers.Any(c => c.IntersectsWith(q.Bounds))) return false;
            if (atom.Origin != TextOrigin.EmbeddedOcr) return true;
            // Bare invisible text can be a discarded label or a clipping path.
            return atom.Run >= 0 && atom.Run < analysis.Runs.Count &&
                (analysis.Runs[atom.Run].CanReplaceHidden || analysis.Runs[atom.Run].IsPositionedSearch) &&
                analysis.Images.Any(img => img.Quad.Contains(q.Center));
        }

        PdfCanvas? canvas = null;
        var expected = new StringBuilder();
        var rows = new Dictionary<TextLine, List<(TextQuad Quad, string Value, int Glyphs)>>(ReferenceEqualityComparer.Instance);
        foreach (var line in index.Lines)
        {
            token.ThrowIfCancellationRequested();
            if (line.Excluded || line.Atoms.All(a => a.IsSpace)) continue;
            _font ??= PdfSearchLayer.CreateSearchFont();
            var prepared = new List<(TextQuad Quad, string Value, int Glyphs)>(line.Atoms.Count);
            foreach (var atom in line.Atoms)
            {
                if ((prepared.Count & 63) == 0) token.ThrowIfCancellationRequested();
                if (!Eligible(atom)) break;
                var value = atom.Value.Normalize(NormalizationForm.FormC);
                var count = 0;
                foreach (var rune in value.EnumerateRunes())
                {
                    if (!_font.ContainsGlyph(rune.Value)) { count = 0; break; }
                    count++;
                }
                if (count == 0) break;
                prepared.Add((atom.Quad.Map(Map), value, count));
            }
            // Do not join the surviving pieces of an incomplete line. That can
            // create a different searchable word, number, or formula.
            if (prepared.Count != line.Atoms.Count) { SkippedLines++; continue; }
            rows.TryAdd(line, prepared);
        }

        // The orientation of discarded rows must not determine the reading
        // order. Only hold the text of this one sheet in memory.
        foreach (var line in PageTextIndex.Ordered(rows.Keys))
        {
            token.ThrowIfCancellationRequested();
            var prepared = rows[line];
            canvas ??= PdfSearchLayer.OpenLayer(target, _font!);
            if (!_rows.Write(target, canvas, _font!, prepared, token)) { SkippedLines++; continue; }
            foreach (var atom in prepared) expected.Append(atom.Value);
        }
        if (canvas == null) return;
        canvas.EndText().RestoreState().Release();
        _written.Record(original, expected);
    }
}
