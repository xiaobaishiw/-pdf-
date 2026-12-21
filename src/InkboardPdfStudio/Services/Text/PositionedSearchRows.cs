using System.IO;
using System.Text;
using System.Windows;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Services.Text;

internal sealed class PositionedSearchRows
{
    // PDFium sorts separate text objects by display x. A leftward line
    // needs one TJ operation. A set of zero-ink glyphs supplies measured
    // advances for proportional text without copying the original font.
    internal const string FontName = "InkboardReverseSearch";
    private const int SlotCount = 95; // Named slots from space to tilde.

    private sealed class Profile(PdfDocument pdf)
    {
        internal PdfType3Font Font { get; } =
            PdfFontFactory.CreateType3Font(pdf, FontName, "Inkboard Search", false);
        internal Dictionary<char, int> Widths { get; } = [];
        internal Dictionary<char, byte> Ids { get; } = [];
    }
    private readonly List<Profile> _profiles = [];

    internal bool Write(PdfPage page, PdfCanvas canvas, PdfFont standard,
        List<(TextQuad Quad, string Value, int Glyphs)> line, CancellationToken token, bool? leftward = null)
    {
        var first = line[0].Quad;
        var axis = first.Direction;
        // A searchable copy can have a rotated page tree. Resolve reading
        // direction in display space, then position glyphs in PDF space.
        var keepTogether = leftward ?? axis.X < -Math.Abs(axis.Y);
        if (line.Count < 2 || !keepTogether)
        {
            foreach (var (quad, value, count) in line)
            {
                token.ThrowIfCancellationRequested();
                PdfSearchLayer.ShowAtom(canvas, quad, value, count);
            }
            return true;
        }
        axis.Normalize();
        var vertical = first.TopLeft - first.BottomLeft;
        var glyphs = new List<(char Code, double Center, int Width)>();
        foreach (var (q, value, width) in line)
        {
            token.ThrowIfCancellationRequested();
            if (value.Length != width || Math.Abs(q.Height - first.Height) > .15 * first.Height) return false;
            for (var n = 0; n < width; n++)
            {
                var point = q.Center + q.Direction * ((n + .5) / width - .5);
                var delta = point - first.Center;
                double center = Vector.Multiply(delta, axis);
                int units = (int)Math.Round(1000 * q.Width / (first.Height * width));
                if (Math.Abs(Vector.CrossProduct(axis, delta)) > .2 * first.Height ||
                    units is < 1 or > 8000 || glyphs.Count > 0 && center <= glyphs[^1].Center) return false;
                glyphs.Add((value[n], center, units));
            }
        }
        if (glyphs.Max(g => g.Width) - glyphs.Min(g => g.Width) <= 1)
        {
            var start = first.BottomLeft + vertical * .2;
            var step = first.Width / line[0].Glyphs;
            var row = new PdfArray();
            for (var i = 0; i < glyphs.Count; i++)
            {
                if (i > 0)
                {
                    double adjust = 1000 * (1 - (glyphs[i].Center - glyphs[i - 1].Center) / step);
                    if (Math.Abs(adjust) > .01) row.Add(new PdfNumber(adjust));
                }
                row.Add(new PdfString(standard.ConvertToBytes(glyphs[i].Code.ToString())));
            }
            canvas.SetTextMatrix((float)(axis.X * step), (float)(axis.Y * step),
                (float)vertical.X, (float)vertical.Y, (float)start.X, (float)start.Y).ShowText(row);
            return true;
        }
        var widths = glyphs.GroupBy(g => g.Code).ToDictionary(group => group.Key, group =>
            (int)Math.Round(group.Average(g => g.Width)));
        if (widths.Count > SlotCount) return false;
        var profile = _profiles.FirstOrDefault(p => widths.All(pair =>
            !p.Widths.TryGetValue(pair.Key, out int old) || Math.Abs(pair.Value - old) <= 2) &&
            p.Widths.Count + widths.Keys.Count(c => !p.Widths.ContainsKey(c)) <= SlotCount);
        if (profile == null)
        {
            profile = new(page.GetDocument());
            _profiles.Add(profile);
        }
        foreach (var (ch, width) in widths)
        {
            if (!profile.Widths.TryAdd(ch, width)) continue;
            // Reserve a code with a name in the Adobe Glyph List, then map
            // its name and Unicode explicitly. CJK has no built-in 8-bit ID.
            var slot = (char)(32 + profile.Ids.Count);
            profile.Font.AddGlyph(slot, width, 0, -200, width, 800);
            var id = profile.Font.ConvertToBytes(slot.ToString());
            if (id.Length != 1) throw new InvalidDataException("可搜索文字映射不完整。");
            profile.Ids.Add(ch, id[0]);
            profile.Font.GetFontEncoding().SetDifference(id[0], $"uni{(int)ch:X4}");
        }
        var horizontal = axis * first.Height;
        var baseline = first.Center + axis * glyphs[0].Center
            - horizontal * (profile.Widths[glyphs[0].Code] / 2000d) - vertical * .3;
        var parts = new PdfArray();
        double previousEnd = 0;
        for (var i = 0; i < glyphs.Count; i++)
        {
            var (code, center, _) = glyphs[i];
            var width = profile.Widths[code];
            var left = 1000 * center / first.Height - width / 2d;
            if (i > 0 && Math.Abs(previousEnd - left) > .01)
                parts.Add(new PdfNumber(previousEnd - left));
            parts.Add(new PdfString(new byte[] { profile.Ids[code] }).SetHexWriting(true));
            previousEnd = left + width;
        }
        canvas.SetFontAndSize(profile.Font, 1).SetTextMatrix((float)horizontal.X, (float)horizontal.Y,
            (float)vertical.X, (float)vertical.Y, (float)baseline.X, (float)baseline.Y).ShowText(parts);
        canvas.SetFontAndSize(standard, 1);
        return true;
    }

    // Type 3 glyph names alone are not a portable character mapping. In
    // particular, readers using PDFium will otherwise copy the raw 8-bit IDs.
    internal void Complete(PdfDocument pdf, CancellationToken token)
    {
        foreach (var profile in _profiles)
        {
            var font = profile.Font;
            token.ThrowIfCancellationRequested();
            var cmap = new StringBuilder("""
                /CIDInit /ProcSet findresource begin
                12 dict begin
                begincmap
                /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
                /CMapName /Adobe-Identity-UCS def
                /CMapType 2 def
                1 begincodespacerange
                <00> <FF>
                endcodespacerange
                """).AppendLine();
            cmap.AppendLine($"{profile.Ids.Count} beginbfchar");
            foreach (var (ch, id) in profile.Ids)
                cmap.AppendLine($"<{id:X2}> <{(int)ch:X4}>");
            cmap.AppendLine("endbfchar");
            cmap.AppendLine("endcmap").AppendLine("CMapName currentdict /CMap defineresource pop")
                .AppendLine("end").AppendLine("end");
            var stream = new PdfStream(Encoding.ASCII.GetBytes(cmap.ToString()));
            stream.MakeIndirect(pdf);
            font.GetPdfObject().Put(PdfName.ToUnicode, stream);
        }
    }
}
