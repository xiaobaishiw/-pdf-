using System.IO;
using System.Text;
using iText.IO.Font;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Export-only, invisible, position-preserving Unicode. No copied pixels, re-encoding or page flattening.</summary>
internal static class PdfSearchLayer
{
    internal static PdfFont CreateSearchFont()
    {
        using var stream = typeof(PdfSearchLayer).Assembly.GetManifestResourceStream("InkboardSearch.ttf")
            ?? throw new InvalidDataException("缺少 PDF 搜索字体，请检查程序是否完整。");
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return PdfFontFactory.CreateFont(content.ToArray(), PdfEncodings.IDENTITY_H,
            PdfFontFactory.EmbeddingStrategy.FORCE_EMBEDDED);
    }

    // The embedded search font has a one-em advance and 0.8/0.2 vertical
    // metrics. Coordinates here are already in the output page's PDF space.
    internal static void ShowAtom(PdfCanvas canvas, TextQuad quad, string value, int glyphs)
    {
        var horizontal = quad.Direction / glyphs;
        var vertical = quad.TopLeft - quad.BottomLeft;
        var baseline = quad.BottomLeft + vertical * .2;
        canvas.SetTextMatrix((float)horizontal.X, (float)horizontal.Y,
            (float)vertical.X, (float)vertical.Y, (float)baseline.X, (float)baseline.Y).ShowText(value);
    }

    // A Redact annotation is an unapplied instruction. Never turn the text
    // it protects into a portable hidden layer, even if it has no appearance.
    internal static void CheckPage(PdfPage source, int number, CancellationToken token)
    {
        if (source.GetPdfObject().GetAsArray(PdfName.Annots) is not { } annotations) return;
        for (int i = 0; i < annotations.Size(); i++)
        {
            if ((i & 63) == 0) token.ThrowIfCancellationRequested();
            if (PdfName.Redact.Equals(annotations.GetAsDictionary(i)?.GetAsName(PdfName.Subtype)))
                throw new InvalidDataException($"第 {number} 页有待处理的密文标记。请先核对原文，暂不导出可搜索正文。");
        }
    }

    internal static PdfCanvas OpenLayer(PdfPage page, PdfFont font) =>
        new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), page.GetDocument())
            .SaveState().BeginText().SetTextRenderingMode(3).SetFontAndSize(font, 1)
            .SetCharacterSpacing(0).SetWordSpacing(0).SetHorizontalScaling(100).SetTextRise(0);

    internal static int Append(PdfDocument pdf, IReadOnlyDictionary<int, TextLine[]> results, CancellationToken token,
        SearchLayerProof? proof = null)
    {
        PdfFont? font = null;
        var rows = new PositionedSearchRows();
        var written = 0;
        foreach (var (number, lines) in results)
        {
            token.ThrowIfCancellationRequested();
            if (!lines.Any(l => !l.Excluded && l.Atoms.Any(a => a.IsOcr && !a.IsSpace))) continue;
            font ??= CreateSearchFont();
            var page = pdf.GetPage(number);
            CheckPage(page, number, token);
            var space = PageCoordinates.FromPage(page);
            // Preserve the original graphics state, keeping the new layer in
            // a stream of its own so verification cannot read original content.
            new PdfCanvas(page, true).Release();
            var canvas = OpenLayer(page, font);
            var expected = new StringBuilder();
            var part = new List<(TextQuad Quad, string Value, int Glyphs)>();
            bool leftward = false;
            void WritePart()
            {
                if (part.Count == 0) return;
                if (!rows.Write(page, canvas, font, part, token, leftward))
                    throw new InvalidDataException($"第 {number} 页有一行文字的位置无法核对，请先校对或重新识别。");
                foreach (var atom in part)
                {
                    written += atom.Glyphs;
                    expected.Append(atom.Value);
                }
                part.Clear();
            }
            foreach (var line in lines)
            {
                token.ThrowIfCancellationRequested();
                if (line.Excluded) continue;
                foreach (var atom in line.Atoms)
                {
                    if (!atom.IsOcr || !space.Bounds.Contains(atom.Quad.Center))
                    {
                        WritePart();
                        continue;
                    }
                    var value = atom.Value.Normalize(NormalizationForm.FormC);
                    var glyphs = value.EnumerateRunes().ToArray();
                    if (glyphs.Length == 0) continue;
                    if (glyphs.Any(r => !font.ContainsGlyph(r.Value)))
                        throw new InvalidDataException($"第 {number} 页含有搜索字体不支持的字符“{value}”，请先校对。");
                    var axis = atom.Quad.Direction;
                    if (part.Count == 0) leftward = axis.X < -Math.Abs(axis.Y);
                    part.Add((atom.Quad.Map(space.ToPdf), value, glyphs.Length));
                }
                WritePart();
            }
            canvas.EndText().RestoreState().Release();
            proof?.Record(number, expected);
        }
        rows.Complete(pdf, token);
        return written;
    }
}
