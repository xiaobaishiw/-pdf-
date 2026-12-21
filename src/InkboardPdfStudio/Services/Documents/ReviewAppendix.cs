using System.Text;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Navigation;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Visible, selectable notes. Only explicitly selected rows reach these pages.</summary>
internal sealed class ReviewAppendix(PdfDocument pdf, ReviewSelection notes, CancellationToken token,
    HandoutNavigation? navigation)
{
    private const float Left = 44, Right = 551, Body = 144, Bottom = 69;
    private static readonly DeviceRgb Ink = new(22, 39, 64);
    private static readonly DeviceRgb Blue = new(34, 86, 162);
    private static readonly DeviceRgb Muted = new(78, 99, 124);
    private static readonly DeviceRgb Hairline = new(212, 223, 237);
    private static readonly DeviceRgb Band = new(236, 243, 252);
    private readonly PdfEditFonts _fonts = new();
    private readonly Dictionary<(int, bool), (PdfFont Font, string Text)> _glyphs = [];
    private PdfCanvas _canvas = null!;
    private PdfPage _page = null!;
    private int _pageIndex;
    private float _y;
    private bool _missing;

    internal static bool Append(PdfDocument pdf, ReviewSelection notes, CancellationToken token,
        HandoutNavigation? navigation = null)
    {
        var appendix = new ReviewAppendix(pdf, notes, token, navigation);
        appendix.Draw();
        return appendix._missing;
    }

    private void Draw()
    {
        NewPage();
        foreach (var group in notes.Items.GroupBy(i => i.PageNumber).OrderBy(g => g.Key))
        {
            if (_y < Bottom + 74) NewPage();
            Heading(group.Key, false);
            foreach (var item in group)
            {
                token.ThrowIfCancellationRequested();
                var label = item.Label;
                if (_y < Bottom + 22) { NewPage(); Heading(group.Key, true); }
                var accent = item.Accent is { } c ? new DeviceRgb(c.R, c.G, c.B) : Blue;
                Marker(label, accent);
                foreach (var line in Wrap(item.DisplayText))
                {
                    if (_y < Bottom)
                    {
                        NewPage();
                        Heading(group.Key, true);
                        Marker(label + " · 续", accent);
                    }
                    Print(line, Body, _y, 11, Ink);
                    _y -= 18;
                }
                _y -= 9;
            }
            _y -= 9;
        }
    }

    private void NewPage()
    {
        token.ThrowIfCancellationRequested();
        _page = pdf.AddNewPage(PageSize.A4);
        if (++_pageIndex == 1)
            pdf.GetOutlines(false).AddOutline("重点摘录").AddDestination(PdfExplicitDestination.CreateFit(_page));
        _canvas = new PdfCanvas(_page);
        Text("重点摘录", Left, 775, 22, Ink, true);
        Text((notes.Filtered ? "当前筛选" : "全部重点") + "  /  " + notes.Summary, 367, 779, 10, Muted);
        _canvas.SetStrokeColor(Hairline).SetLineWidth(.7f).MoveTo(Left, 754).LineTo(Right, 754).Stroke();
        _canvas.MoveTo(Left, 53).LineTo(Right, 53).Stroke();
        Text(notes.Incomplete ? "部分内容未能完整读取，请按原页码核对。" : "分组页码与原文件一致。", Left, 33, 9, Muted);
        Text($"摘录   {_pageIndex}", 492, 33, 9, Muted);
        _y = 726;
    }

    private void Heading(int page, bool continuation)
    {
        _canvas.SetFillColor(Band).RoundRectangle(Left, _y - 9, Right - Left, 27, 5).Fill();
        Text($"原第 {page} 页" + (continuation ? "  ·  续" : ""), Left + 11, _y, 11, Blue, true);
        if (navigation != null)
        {
            var label = navigation.Link(_page, page, Left, _y - 9, Right - Left, 27);
            var glyphs = Glyphs(label, 10).ToList();
            Print(glyphs, Right - 31 - glyphs.Sum(g => g.Width), _y, 10, Blue);
            var x = Right - 12;
            var y = _y + 3.6f;
            _canvas.SaveState().SetStrokeColor(Blue).SetLineWidth(1.1f)
                .MoveTo(x - 11, y).LineTo(x, y)
                .MoveTo(x - 4, y + 4).LineTo(x, y).LineTo(x - 4, y - 4).Stroke().RestoreState();
        }
        _y -= 31;
    }

    private void Marker(string label, DeviceRgb color)
    {
        _canvas.SetFillColor(color).SetStrokeColor(Hairline).SetLineWidth(.45f)
            .RoundRectangle(Left + 11, _y + 1, 7, 7, 2).FillStroke();
        Text(label, Left + 26, _y, 10, Muted);
    }

    private readonly record struct Glyph(PdfFont Font, string Value, float Width);

    private IEnumerable<Glyph> Glyphs(string text, float size, bool bold = false)
    {
        foreach (var code in text.EnumerateRunes())
        {
            token.ThrowIfCancellationRequested();
            if (Rune.IsControl(code) || code.Value is 0xfe0e or 0xfe0f or >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069)
                continue;
            if (!_glyphs.TryGetValue((code.Value, bold), out var glyph))
            {
                var style = PdfTextStyle.Default with
                {
                    Family = PdfEditFonts.Available.FirstOrDefault() ?? PdfTextStyle.Default.Family,
                    Bold = bold
                };
                var value = code.ToString();
                try { glyph = (_fonts.Resolve(style, value).Font, value); }
                catch (System.IO.InvalidDataException)
                {
                    _missing = true;
                    value = $"[U+{code.Value:X4}]";
                    glyph = (_fonts.Resolve(style, value).Font, value);
                }
                _glyphs[(code.Value, bold)] = glyph;
            }
            yield return new(glyph.Font, glyph.Text, glyph.Font.GetWidth(glyph.Text, size));
        }
    }

    private IEnumerable<List<Glyph>> Wrap(string value)
    {
        foreach (var paragraph in value.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = new List<Glyph>();
            float width = 0;
            foreach (var g in Glyphs(paragraph.Trim().Replace('\t', ' '), 11))
            {
                if (line.Count > 0 && width + g.Width > Right - Body - 8)
                {
                    var space = line.FindLastIndex(c => c.Value == " ");
                    if (space > line.Count / 2 && g.Value.Length == 1 && char.IsAsciiLetterOrDigit(g.Value[0]))
                    {
                        yield return line.GetRange(0, space);
                        line = line.GetRange(space + 1, line.Count - space - 1);
                        width = line.Sum(c => c.Width);
                    }
                    else
                    {
                        yield return line;
                        line = [];
                        width = 0;
                    }
                }
                if (line.Count == 0 && g.Value == " ") continue;
                line.Add(g);
                width += g.Width;
            }
            if (line.Count > 0) yield return line;
        }
    }

    private void Text(string text, float x, float y, float size, DeviceRgb color, bool bold = false)
        => Print(Glyphs(text, size, bold).ToList(), x, y, size, color);

    private void Print(List<Glyph> line, float x, float y, float size, DeviceRgb color)
    {
        _canvas.BeginText().SetFillColor(color).MoveText(x, y);
        var run = new StringBuilder();
        for (var i = 0; i < line.Count; i++)
        {
            run.Append(line[i].Value);
            if (i + 1 < line.Count && line[i].Font == line[i + 1].Font) continue;
            _canvas.SetFontAndSize(line[i].Font, size).ShowText(run.ToString());
            run.Clear();
        }
        _canvas.EndText();
    }
}
