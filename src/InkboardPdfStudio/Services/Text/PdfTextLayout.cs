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
    internal double Width { get; private set; }
    internal double FirstBaseline => _rows[0].Baseline;
    internal int RowCount => _rows.Count;
    internal IEnumerable<string> RowText => _rows.Select(r => string.Concat(r.Segments.Select(s => s.Text)));

    // Use the same origin, baseline and decorations as Draw. Line spacing advances the
    // next baseline but by itself paints nothing below the last character.
    private void MeasureInk(PdfTextBox box, Row row)
    {
        void Add(Rect area)
        {
            if (area.IsEmpty) return;
            Height = Math.Max(Height, area.Bottom);
            _painted.Add(box.PageArea(area));
        }

        foreach (var part in row.Segments)
        {
            var size = (float)part.Style.Size;
            if (part.Style.Background.A > 0) Add(new(part.X, row.Top, part.Width, row.Height));
            if (part.Style.Underline) Add(Underline(part, row));
            if (part.Style.Strike) Add(Strike(part,row));
            var font = part.Face.Font;
            var x = part.X;
            var word = Rect.Empty;
            foreach (var rune in part.Text.EnumerateRunes())
            {
                var width = (font.GetWidth(rune.Value, size) + size * box.Tracking) * box.WidthScale;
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
                    if (box.IsOblique) Add(area);
                    else word.Union(area);
                }
                x += width;
            }
            Add(word);
        }
    }

    private static Rect Strike(Segment part, Row row) => new(part.X,
        row.Baseline - part.Style.Size * .32,part.Width,Math.Max(.38,part.Style.Size*.057));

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
        if (!double.IsFinite(box.Rotation) || Math.Abs(box.Rotation) > 180)
            throw new InvalidDataException("文本方向无效，已保留原版。");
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
        if (box.Paragraph is { IsValid:false }) throw new InvalidDataException("段落设置超出了可用范围。");
        var format = box.ParagraphStyle;
        bool first = true;
        double Indent() => first ? format.FirstLineEm * box.Style.Size : 0;
        double Room() => box.Width - Indent();
        void Push(int count, bool last = false)
        {
            var items = row.Take(count).ToArray();
            var em = items.Select(i => i.Style.Size).DefaultIfEmpty(box.Style.Size).Max();
            var natural = Math.Max(em * 1.16, box.LineSpacing.GetValueOrDefault());
            var baseline = box.FirstBaseline is { } original && original >= em * .55 && original <= em * 1.18
                ? original : em * .91;
            var height = Math.Max(natural, baseline + em * .21);
            if (first) position += format.Before;
            var parts = new List<Segment>();
            var extra = Math.Max(0, Room()-items.Sum(g=>g.Width));
            var left = Indent() + (format.Alignment switch
            {
                PdfParagraphAlignment.Center => extra/2,
                PdfParagraphAlignment.Right => extra,
                _ => 0
            });
            // Only soft-wrapped rows stretch. Keep paragraph endings, typed
            // spaces and non-breaking runs intact in the PDF text stream.
            var gaps = new HashSet<int>();
            var spread = 0d;
            if (!last && format.Alignment==PdfParagraphAlignment.Justify && extra>.01 && count>1)
            {
                for(int j=1;j<count-1;j++)
                    if(items[j].Text==" " && !string.IsNullOrWhiteSpace(items[j-1].Text) &&
                        !string.IsNullOrWhiteSpace(items[j+1].Text)) gaps.Add(j+1);
                bool words=gaps.Count>0;
                if (!words)
                    for(int j=1;j<count;j++)
                        if (items[j-1].Text[0] is >= '⺀' and <= '퟿' &&
                            items[j].Text[0] is >= '⺀' and <= '퟿') gaps.Add(j);
                if(gaps.Count>0) spread=Math.Min(extra/gaps.Count,em*(words ? .72:.32));
            }
            for (var i = 0; i < items.Length;)
            {
                var start = items[i];
                var j = i + 1;
                while (j < items.Length && !gaps.Contains(j) && items[j].Style == start.Style && items[j].Face == start.Face) j++;
                var part = items[i..j];
                var width = part.Sum(g => g.Width) + (gaps.Contains(j) ? spread : 0);
                parts.Add(new(string.Concat(part.Select(g => g.Text)), start.Style, start.Face, left, width));
                left += width;
                i = j;
            }
            var line = new Row(position, height, position + baseline, parts);
            result.Width = Math.Max(result.Width, left);
            result._rows.Add(line);
            result.MeasureInk(box, line);
            position += height + (last ? format.After : 0);
            if (format.Before > 0 || format.After > 0)
                result.Height = Math.Max(result.Height, position);
            first = last;
            row.RemoveRange(0, count);
            length = row.Sum(g => g.Width);
        }
        for (var n = 0; n < breaks.Length; n++)
        {
            var offset = breaks[n];
            var str = box.Text[offset..(n + 1 < breaks.Length ? breaks[n + 1] : box.Text.Length)];
            if (str is "\r\n" or "\n" or "\r") { Push(row.Count, true); continue; }
            var style = box.StyleAt(offset);
            if (str == "\t") str = "    ";
            var face = fonts.Resolve(style, str);
            var width = (face.Font.GetWidth(str, (float)style.Size) +
                style.Size * box.Tracking * str.EnumerateRunes().Count()) * box.WidthScale;
            if (width > box.Width + .05 || row.Count == 0 && width > Room()+.05) throw new InvalidDataException("单个字符已超出行宽，请加宽文本框或减小字号。");
            // An ordinary separator that overflows the previous line is a
            // soft wrap, not indentation on the next line. Preserve deliberate
            // spaces, tabs, blank lines and nonbreaking spaces.
            if (str == " " && row.Count > 0 && !string.IsNullOrWhiteSpace(row[^1].Text) &&
                n + 1 < breaks.Length && !char.IsWhiteSpace(box.Text[breaks[n + 1]]) && length + width > Room() + .05)
            {
                Push(row.Count);
                continue;
            }
            while (row.Count > 0 && length + width > Room() + .05)
                Push(WrapAt(row, str));
            row.Add(new(str, style, face, width));
            length += width;
        }
        Push(row.Count, true);
        return result;
    }

    private static int WrapAt(List<Glyph> row, string next)
    {
        // Walk grapheme boundaries. Moving a whole Latin word and its trailing
        // punctuation prevents a single letter or comma starting a new row.
        static bool Word(string text) => text[0] < 0x2e80 &&
            (char.IsLetterOrDigit(text[0]) || text[0] is '_' or '\'' or '’' or '‑' or '\u00a0');
        static bool Opening(string text) => "（《【「『〈〔〖“‘([{".Contains(text, StringComparison.Ordinal);
        static bool Closing(string text) => "、。？！：；，）】》」』〉〕〗…％”’.,!?;:)]}%".Contains(text, StringComparison.Ordinal);
        int fallback = 0;
        for (int i = row.Count; i > 0; i--)
        {
            var left = row[i - 1].Text;
            var right = i == row.Count ? next : row[i].Text;
            if (Opening(left) || Closing(right) || right == " ") continue;
            if (fallback == 0) fallback = i;
            if (Word(left) && Word(right)) continue;
            if (left == "." && i >= 2 && char.IsDigit(row[i - 2].Text[0]) && char.IsDigit(right[0])) continue;
            return i;
        }
        // One unbreakable token wider than the frame must still make progress.
        return fallback == 0 ? row.Count : fallback;
    }

    internal void Draw(PdfCanvas canvas, PageCoordinates page, PdfTextBox box)
    {
        CheckPage(page, box);
        if (Height > box.Height + .15) throw new InvalidDataException("文字超出文本框，请增加高度或减小字号。");
        var origin = page.ToPdf(box.Origin);
        var x = page.ToPdf(box.PagePoint(new Point(1,0))) - origin;
        var y = page.ToPdf(box.PagePoint(new Point(0,1))) - origin;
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
                    .SetWordSpacing(0).SetCharacterSpacing((float)(box.Tracking * size))
                    .SetHorizontalScaling((float)(box.WidthScale * 100)).SetTextRise(0)
                    .SetTextMatrix(1, 0, face.Slant ? .21f : 0, -1, (float)part.X, (float)row.Baseline)
                    .ShowText(part.Text).EndText().RestoreState();
                if (part.Style.Strike)
                {
                    var line=Strike(part,row);
                    canvas.Rectangle(line.X,line.Y,line.Width,line.Height).Fill();
                }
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
