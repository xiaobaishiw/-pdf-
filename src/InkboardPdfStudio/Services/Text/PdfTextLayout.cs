using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Ink;
using Color = System.Windows.Media.Color;

namespace InkboardPdfStudio.Services.Text;

internal sealed class PdfTextLayout
{
    private sealed record Glyph(string Text, PdfTextStyle Style, PdfEditFonts.Face Face, double Width);
    private sealed record Segment(string Text, PdfTextStyle Style, PdfEditFonts.Face Face, double X, double Width);
    private sealed record Row(double Top, double Height, double Baseline, IReadOnlyList<Segment> Segments);
    private readonly List<Row> _rows = [];
    private readonly List<Rect> _painted = [];
    internal IReadOnlyList<Rect> PaintedAreas => _painted;
    internal double Height { get; private set; }

    // Use the same origin, baseline and decorations as Draw. Line spacing advances the
    // next baseline but by itself paints nothing below the last character.
    private void MeasureInk(PdfTextBox box, Row row)
    {
        void Add(Rect area)
        {
            if (area.IsEmpty) return;
            Height = Math.Max(Height, area.Bottom);
            area.Offset(box.X, box.Y);
            _painted.Add(area);
        }

        foreach (var part in row.Segments)
        {
            var size = (float)part.Style.Size;
            if (part.Style.Background.A > 0) Add(new(part.X, row.Top, part.Width, row.Height));
            if (part.Style.Underline) Add(Underline(part, row));
            var font = part.Face.Font;
            var x = part.X;
            var word = Rect.Empty;
            foreach (var rune in part.Text.EnumerateRunes())
            {
                var width = font.GetWidth(rune.Value, size) * box.WidthScale;
                if (Rune.IsWhiteSpace(rune))
                {
                    Add(word);
                    word = Rect.Empty;
                }
                else
                {
                    var scale = size / 1000d;
                    var bounds = font.GetGlyph(rune.Value)?.GetBbox();
                    var area = bounds is { Length: 4 } && bounds[2] > bounds[0] && bounds[3] > bounds[1]
                        ? new Rect(x + bounds[0] * scale * box.WidthScale, row.Baseline - bounds[3] * scale,
                            (bounds[2] - bounds[0]) * scale * box.WidthScale, (bounds[3] - bounds[1]) * scale)
                        : new Rect(x, row.Baseline - font.GetAscent(rune.Value, size), width,
                            font.GetAscent(rune.Value, size) - font.GetDescent(rune.Value, size));
                    if (part.Face.Slant)
                    {
                        area.X += .21 * (row.Baseline - area.Bottom);
                        area.Width += .21 * area.Height;
                    }
                    if (part.Face.Stroke) area.Inflate(size * .0175, size * .0175);
                    word.Union(area);
                }
                x += width;
            }
            Add(word);
        }
    }

    private static Rect Underline(Segment part, Row row) => new(part.X,
        row.Baseline + part.Style.Size * .09, part.Width, Math.Max(.38, part.Style.Size * .054));

    internal void CheckPage(PageCoordinates page, PdfTextBox box)
    {
        var limits = page.Bounds;
        limits.Inflate(.05, .05);
        if (!limits.Contains(box.Bounds) || _painted.Any(area => !limits.Contains(area)))
            throw new InvalidDataException("内容超出本页。请移动或加宽文本框，或减小字号。");
    }

    internal static PdfTextLayout Create(PdfTextBox box, PdfEditFonts fonts)
    {
        if (string.IsNullOrWhiteSpace(box.Text))
            throw new InvalidDataException("文本框里还没有文字。");
        if (box.Text.Length > 100000)
            throw new InvalidDataException("单个文本框最多支持 100000 个字符，请拆成多个文本框。");
        if (!double.IsFinite(box.Width) || box.Width < 1)
            throw new InvalidDataException("文本框宽度无效，请拖动左右边框加宽。");
        var result = new PdfTextLayout();
        var row = new List<Glyph>();
        var length = 0d;
        var position = 0d;
        var breaks = StringInfo.ParseCombiningCharacters(box.Text);
        void Push(int count)
        {
            var items = row.Take(count).ToArray();
            var em = items.Select(i => i.Style.Size).DefaultIfEmpty(box.Style.Size).Max();
            var natural = Math.Max(em * 1.16, box.LineSpacing.GetValueOrDefault());
            var baseline = box.FirstBaseline is { } original && original >= em * .55 && original <= em * 1.18
                ? original : em * .91;
            var height = Math.Max(natural, baseline + em * .21);
            var parts = new List<Segment>();
            var left = 0d;
            for (var i = 0; i < items.Length;)
            {
                var start = items[i];
                var j = i + 1;
                while (j < items.Length && items[j].Style == start.Style && items[j].Face == start.Face) j++;
                var part = items[i..j];
                var width = part.Sum(g => g.Width);
                parts.Add(new(string.Concat(part.Select(g => g.Text)), start.Style, start.Face, left, width));
                left += width;
                i = j;
            }
            var line = new Row(position, height, position + baseline, parts);
            result._rows.Add(line);
            result.MeasureInk(box, line);
            position += height;
            row.RemoveRange(0, count);
            length = row.Sum(g => g.Width);
        }
        for (var n = 0; n < breaks.Length; n++)
        {
            var offset = breaks[n];
            var str = box.Text[offset..(n + 1 < breaks.Length ? breaks[n + 1] : box.Text.Length)];
            if (str is "\r\n" or "\n" or "\r") { Push(row.Count); continue; }
            var style = box.StyleAt(offset);
            if (str == "\t") str = "    ";
            var face = fonts.Resolve(style, str);
            var width = face.Font.GetWidth(str, (float)style.Size) * box.WidthScale;
            if (width > box.Width + .05) throw new InvalidDataException("单个字符已超出行宽，请加宽文本框或减小字号。");
            while (row.Count > 0 && length + width > box.Width + .05)
            {
                var count = row.Count;
                if (IsLatinWord(str) && IsLatinWord(row[^1].Text))
                {
                    var prior = row.FindLastIndex(g => !IsLatinWord(g.Text));
                    if (prior >= 0) count = prior + 1;
                }
                if (count > 1 && "、。？！：；，）】》」』…,.!?;:)]".Contains(str, StringComparison.Ordinal))
                    count--;
                if (count > 1 && "（《【「『([".Contains(row[count - 1].Text, StringComparison.Ordinal)) count--;
                Push(count);
            }
            row.Add(new(str, style, face, width));
            length += width;
        }
        Push(row.Count);
        return result;
    }

    private static bool IsLatinWord(string s) => s.Length == 1 && s[0] < 0x02ff && (char.IsLetterOrDigit(s[0]) || s[0] is '_' or '\'');

    internal void Draw(PdfCanvas canvas, PageCoordinates page, PdfTextBox box)
    {
        CheckPage(page, box);
        if (Height > box.Height + .15) throw new InvalidDataException("文字超出文本框，请增加高度或减小字号。");
        var origin = page.ToPdf(new Point(box.X, box.Y));
        var x = page.ToPdf(new Point(box.X + 1, box.Y)) - origin;
        var y = page.ToPdf(new Point(box.X, box.Y + 1)) - origin;
        canvas.SaveState().ConcatMatrix(x.X, x.Y, y.X, y.Y, origin.X, origin.Y);
        static float Unit(byte b) => b / 255f;
        void SetFill(Color c) => canvas.SetFillColorRgb(Unit(c.R), Unit(c.G), Unit(c.B));
        foreach (var row in _rows)
        {
            foreach (var segment in row.Segments)
            {
                var fill = segment.Style.Background;
                if (fill.A == 0) continue;
                SetFill(fill);
                canvas.Rectangle(segment.X, row.Top, segment.Width, row.Height).Fill();
            }
            foreach (var part in row.Segments)
            {
                var face = part.Face;
                var size = (float)part.Style.Size;
                var color = part.Style.Foreground;
                SetFill(color);
                canvas.SaveState();
                if (face.Stroke)
                    canvas.SetStrokeColorRgb(Unit(color.R), Unit(color.G), Unit(color.B)).SetLineWidth(size * .035f);
                canvas.BeginText().SetFontAndSize(face.Font, size).SetTextRenderingMode(face.Stroke ? 2 : 0)
                    .SetWordSpacing(0).SetCharacterSpacing(0).SetHorizontalScaling((float)(box.WidthScale * 100)).SetTextRise(0)
                    .SetTextMatrix(1, 0, face.Slant ? .21f : 0, -1, (float)part.X, (float)row.Baseline)
                    .ShowText(part.Text).EndText().RestoreState();
                if (part.Style.Underline)
                {
                    var line = Underline(part, row);
                    canvas.Rectangle(line.X, line.Y, line.Width, line.Height).Fill();
                }
            }
        }
        canvas.RestoreState().Release();
    }
}
