using System.Windows;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using PdfVector = iText.Kernel.Geom.Vector;

namespace InkboardPdfStudio.Services.Text;

public sealed record TextRunInfo(int Operator, string Font, double FontSize, bool IsSimple, string Text)
{
    public System.Windows.Media.Color? Color { get; init; }
    public double Ascent { get; init; }
    internal bool CanReplaceHidden { get; init; }
    internal Rect Ink { get; init; } = Rect.Empty;
    internal double Advance { get; init; }
    // A reusable Form XObject may be drawn many times on this page.
    // Pair its local text address with one particular root Do invocation.
    internal int FormPlacement { get; init; } = -1;
    internal int FormString { get; init; } = -1;
    internal byte[] Encoded { get; init; } = [];
    internal bool Stroked { get; init; }
    internal string? Restriction { get; init; }
}
public sealed record PageImageInfo(TextQuad Quad, bool CanMove, int Operator, string Name);
public sealed record PdfPageAnalysis(PageCoordinates Space, IReadOnlyList<TextLine> Lines,
    IReadOnlyList<TextRunInfo> Runs, IReadOnlyList<PageImageInfo> Images, IReadOnlyList<Rect> ProtectedAreas)
{
    public static PdfPageAnalysis Read(PdfPage page, CancellationToken token)
    {
        var space = PageCoordinates.FromPage(page);
        var collector = new Collector(space, token);
        var processor = new Processor(collector);
        processor.ProcessPageContent(page);
        var protectedAreas = new List<Rect>();
        foreach (var annotation in page.GetAnnotations())
        {
            var rect = annotation.GetRectangle()?.ToRectangle();
            if (rect is null) continue;
            if (annotation.GetSubtype() == PdfName.Link || annotation.GetSubtype() == PdfName.Widget ||
                annotation.GetSubtype() == PdfName.Redact)
                protectedAreas.Add(new Rect(space.FromPdf(rect.GetLeft(), rect.GetBottom()), space.FromPdf(rect.GetRight(), rect.GetTop())));
        }

        var lines = Group(collector.Atoms.Where(a => a.Origin == TextOrigin.Native), token);
        if (collector.Atoms.Any(a => a.Origin == TextOrigin.EmbeddedOcr))
            lines = PageTextIndex.MergeRecognized(lines, Group(collector.Atoms.Where(a => a.Origin == TextOrigin.EmbeddedOcr), token)).ToList();
        return new(space, lines, collector.Runs, collector.Images, protectedAreas);
    }

    internal static List<TextLine> Group(IEnumerable<TextAtom> source, CancellationToken token)
    {
        var pending = new List<List<TextAtom>>();
        foreach (var atom in source)
        {
            token.ThrowIfCancellationRequested();
            var q = atom.Quad;
            var attached = false;
            for (var i = pending.Count - 1; i >= Math.Max(0, pending.Count - 32); i--)
            {
                var row = pending[i];
                var last = row[^1];
                var lastQ = last.Quad;
                var u = lastQ.Direction;
                u.Normalize();
                var advance = q.Center - lastQ.Center;
                var height = Math.Max(lastQ.Height, q.Height);
                var gap = Vector.Multiply(advance, u) - (q.Width + lastQ.Width) * .5;
                if (Math.Abs(Vector.CrossProduct(advance, u)) > height * .36 ||
                    Vector.Multiply(q.Direction, u) < q.Width * .96 || gap > height * 1.15) continue;
                if (last.Value == atom.Value && (q.Center - lastQ.Center).Length < Math.Min(q.Width, q.Height) * .24)
                {
                    attached = true;
                    break;
                }
                if (gap < -Math.Min(q.Width, lastQ.Width) * .68) continue;
                if (gap > height * .15 && !last.IsSpace && !atom.IsSpace &&
                    last.Value[^1] < 0x2e80 && atom.Value[0] < 0x2e80)
                    row.Add(new(" ", new(lastQ.TopRight, q.TopLeft, lastQ.BottomRight, q.BottomLeft), atom.Origin, Run: atom.Run));
                row.Add(atom);
                attached = true;
                break;
            }
            if (!attached) pending.Add([atom]);
        }
        return pending.Where(row => row.Any(a => !a.IsSpace)).Select(row => new TextLine(row)).ToList();
    }

    private sealed class Processor(Collector collector) : PdfCanvasProcessor(collector)
    {
        private int _depth;
        private int _text;
        private int _formText;
        private int _image;

        protected override void InvokeOperator(PdfLiteral op, IList<PdfObject> operands)
        {
            var code = op.ToString();
            if (_depth <= 1 && code is "Tj" or "TJ" or "'" or "\"")
            {
                // One address per encoded string. A TJ array can contain
                // several independent columns separated by positioning numbers.
                var count = code == "TJ" && operands[0] is PdfArray parts
                    ? parts.Count(part => part is PdfString) : 1;
                if (_depth == 0) { collector.Operator = _text; _text += count; }
                else { collector.Operator = _formText; _formText += count; }
            }
            if (code != "Do")
            {
                base.InvokeOperator(op, operands);
                return;
            }
            if (_depth++ == 0)
            {
                collector.ImageOperator = _image++;
                _formText = 0;
            }
            collector.Depth = _depth;
            try { base.InvokeOperator(op, operands); }
            finally { collector.Depth = --_depth; }
        }
    }

    private sealed class Collector(PageCoordinates space, CancellationToken token) : IEventListener
    {
        public readonly List<TextAtom> Atoms = [];
        public readonly List<TextRunInfo> Runs = [];
        public readonly List<PageImageInfo> Images = [];
        public int Operator = -1;
        public int ImageOperator = -1;
        public int Depth;

        public ICollection<EventType> GetSupportedEvents() => new[] { EventType.RENDER_TEXT, EventType.RENDER_IMAGE };
        private Point Position(PdfVector p) => space.FromPdf(p.Get(0), p.Get(1));

        public void EventOccurred(IEventData data, EventType type)
        {
            token.ThrowIfCancellationRequested();
            if (data is ImageRenderInfo image)
            {
                var matrix = image.GetImageCtm();
                Point At(float x, float y) => Position(new PdfVector(x, y, 1).Cross(matrix));
                var box = new TextQuad(At(0, 1), At(1, 1), At(0, 0), At(1, 0));
                if (box.Width > 0 && box.Height > 0 && box.Bounds.IntersectsWith(space.Bounds))
                    Images.Add(new(box, !image.IsInline() && Depth == 1, ImageOperator, image.GetImageResourceName()?.GetValue() ?? ""));
                return;
            }
            if (data is not TextRenderInfo text) return;

            var mode = text.GetTextRenderMode();
            var hidden = mode is 3 or 7;
            var origin = hidden ? TextOrigin.EmbeddedOcr : TextOrigin.Native;
            var fontName = text.GetFont()?.GetFontProgram()?.GetFontNames()?.GetFontName() ?? "";
            var run = Runs.Count;
            var first = Atoms.Count;
            var value = text.GetText();
            // Form runs use the high end of the address space. These IDs are
            // tied to this input snapshot and never read from PDF metadata.
            var local = Depth == 1 ? Operator++ : -1;
            var op = Depth switch { 0 => Operator++, 1 => int.MaxValue - run, _ => -1 };
            var stroke = mode == 2 && text.GetFillColor() is { } fill && text.GetStrokeColor() is { } edge &&
                fill.GetColorValue().SequenceEqual(edge.GetColorValue()) &&
                text.GetGraphicsState().GetLineWidth() <= Math.Abs(text.GetFontSize()) * .12;
            string? reason = op < 0 ? "文字位于嵌套的共享对象中" :
                mode is not (0 or 3) && !stroke ? "文字参与描边、蒙版或裁剪" :
                value.Contains('\uFFFD') ? "原字体的部分字形无法解码" :
                text.GetFont()?.GetPdfObject()?.GetAsName(PdfName.Subtype) == PdfName.Type3 ? "原文使用绘图字形" : null;
            var ink = Rect.Empty;
            var fontSize = Math.Abs(text.GetFontSize());
            var scale = text.GetHorizontalScaling() / 100d;
            var advance = 1000 * (double)text.GetUnscaledWidth() / (text.GetFontSize() * scale);
            foreach (var glyph in text.GetCharacterRenderInfos())
            {
                var str = glyph.GetText();
                if (string.IsNullOrEmpty(str) || str.Contains('\0'))
                {
                    reason ??= "原字体包含无法解码的字形";
                    continue;
                }
                var asc = glyph.GetAscentLine();
                var desc = glyph.GetDescentLine();
                var q = new TextQuad(Position(asc.GetStartPoint()), Position(asc.GetEndPoint()),
                    Position(desc.GetStartPoint()), Position(desc.GetEndPoint()));
                if (q.Width < .001 || q.Height < .001 || !space.Bounds.Contains(q.Center))
                {
                    if (!string.IsNullOrWhiteSpace(str)) reason ??= "原文字部分超出可见页面";
                    continue;
                }
                if (q.Direction.X <= 0 || Math.Abs(q.Direction.Y) > Math.Max(.02, q.Width * .002) ||
                    Math.Abs(q.BottomLeft.X - q.TopLeft.X) > Math.Max(.02, q.Height * .002))
                    reason ??= "原文字带有旋转或倾斜变换";
                if (!string.IsNullOrWhiteSpace(str))
                {
                    var painted = q.Bounds;
                    // A font's ascent/descent envelope often crosses a table
                    // border even though the printed letters are entirely inside.
                    if (reason == null && str.Length == 1 && scale > 0 && fontSize > 0 &&
                        glyph.GetFont()?.GetGlyph(str[0])?.GetBbox() is [var x0, var y0, var x1, var y1] &&
                        x1 > x0 && y1 > y0)
                    {
                        var anchor = Position(glyph.GetBaseline().GetStartPoint());
                        var m = glyph.GetTextMatrix().Multiply(glyph.GetGraphicsState().GetCtm());
                        var sx = Math.Abs(m.Get(iText.Kernel.Geom.Matrix.I11)) * fontSize * scale / 1000;
                        var sy = Math.Abs(m.Get(iText.Kernel.Geom.Matrix.I22)) * fontSize / 1000;
                        if (sx > 0 && sy > 0 && space.Rotation == 0)
                            painted = new Rect(anchor.X + x0 * sx, anchor.Y - y1 * sy, (x1 - x0) * sx, (y1 - y0) * sy);
                    }
                    if (stroke) painted.Inflate(text.GetGraphicsState().GetLineWidth() / 2, text.GetGraphicsState().GetLineWidth() / 2);
                    ink.Union(painted);
                }
                Atoms.Add(new(str, q, origin, 1, run));
            }
            var height = Atoms.Count > first ? Atoms[first].Quad.Height : 0;
            var size = (double)Math.Abs(text.GetFontSize());
            if (Depth == 1 && space.Rotation == 0)
            {
                var combined = text.GetTextMatrix().Multiply(text.GetGraphicsState().GetCtm());
                size *= Math.Abs(combined.Get(iText.Kernel.Geom.Matrix.I22));
            }
            if (size < height * .6 || size > height * 1.5) size = height;
            var channels = text.GetFillColor()?.GetColorValue();
            static byte Byte(float c) => (byte)Math.Clamp(Math.Round(c * 255), 0, 255);
            System.Windows.Media.Color? color = channels switch
            {
                [var gray] => System.Windows.Media.Color.FromRgb(Byte(gray), Byte(gray), Byte(gray)),
                [var r, var g, var b] => System.Windows.Media.Color.FromRgb(Byte(r), Byte(g), Byte(b)),
                [var c, var m, var y, var k] when text.GetFillColor() is iText.Kernel.Colors.DeviceCmyk =>
                    System.Windows.Media.Color.FromRgb(Byte((1-c)*(1-k)), Byte((1-m)*(1-k)), Byte((1-y)*(1-k))),
                _ => null
            };
            Runs.Add(new(op, fontName, size, reason == null && (mode == 0 || stroke), value)
            {
                Ink = ink, Advance = advance, Encoded = text.GetPdfString().GetValueBytes(),
                Stroked = stroke, Restriction = reason, Color = color,
                FormPlacement = Depth == 1 ? ImageOperator : -1, FormString = local,
                CanReplaceHidden = Depth == 0 && reason == null && mode == 3,
                Ascent = Position(text.GetBaseline().GetStartPoint()).Y - Position(text.GetAscentLine().GetStartPoint()).Y
            });
        }
    }
}
