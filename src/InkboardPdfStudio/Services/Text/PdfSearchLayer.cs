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
    private static PdfFont CreateSearchFont()
    {
        using var stream = typeof(PdfSearchLayer).Assembly.GetManifestResourceStream("InkboardSearch.ttf")
            ?? throw new InvalidDataException("缺少 PDF 搜索字体，请检查程序是否完整。");
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return PdfFontFactory.CreateFont(content.ToArray(), PdfEncodings.IDENTITY_H,
            PdfFontFactory.EmbeddingStrategy.FORCE_EMBEDDED);
    }

    internal static int Append(PdfDocument pdf, IReadOnlyDictionary<int, TextLine[]> results, CancellationToken token)
    {
        PdfFont? font = null;
        var written = 0;
        foreach (var (number, lines) in results)
        {
            token.ThrowIfCancellationRequested();
            if (!lines.Any(l => l.Atoms.Any(a => a.IsOcr && !a.IsSpace))) continue;
            font ??= CreateSearchFont();
            var page = pdf.GetPage(number);
            var space = PageCoordinates.FromPage(page);
            var canvas = new PdfCanvas(page, true);
            canvas.SaveState().BeginText().SetTextRenderingMode(3).SetFontAndSize(font, 1)
                .SetCharacterSpacing(0).SetWordSpacing(0).SetHorizontalScaling(100).SetTextRise(0);
            foreach (var line in lines)
            {
                token.ThrowIfCancellationRequested();
                foreach (var atom in line.Atoms)
                {
                    if (!atom.IsOcr || !space.Bounds.Contains(atom.Quad.Center)) continue;
                    var value = atom.Value.Normalize(NormalizationForm.FormC);
                    var glyphs = value.EnumerateRunes().ToArray();
                    if (glyphs.Length == 0) continue;
                    if (glyphs.Any(r => !font.ContainsGlyph(r.Value)))
                        throw new InvalidDataException($"第 {number} 页含有搜索字体不支持的字符“{value}”，请先校对。");
                    var q = atom.Quad;
                    var horizontal = (space.ToPdf(q.TopRight) - space.ToPdf(q.TopLeft)) / glyphs.Length;
                    var vertical = space.ToPdf(q.TopLeft) - space.ToPdf(q.BottomLeft);
                    var baseline = space.ToPdf(q.BottomLeft) + vertical * .2;
                    canvas.SetTextMatrix((float)horizontal.X, (float)horizontal.Y,
                        (float)vertical.X, (float)vertical.Y, (float)baseline.X, (float)baseline.Y).ShowText(value);
                    written++;
                }
            }
            canvas.EndText().RestoreState().Release();
        }
        return written;
    }
}
