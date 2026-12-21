using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

internal enum ReviewKind { Mark, Comment, Ink }

/// <summary>Navigation coordinates are fractions of the displayed, cropped and rotated page.</summary>
internal sealed record ReviewItem(int PageNumber, ReviewKind Kind, string Label, string Text,
    Point Fraction, Color? Accent = null, int Strokes = 0, bool External = false)
{
    internal TextQuad[] Quads { get; init; } = [];
    internal bool Partial { get; init; }
    internal bool Highlighter { get; init; }
    internal RecallMask? Mask { get; init; }
    internal bool IsArea => Mask?.IsArea == true;
    internal string Quote { get; init; } = "";
    public string Heading => $"第 {PageNumber} 页  ·  {Label}" + (External ? "  ·  原有" : "");
    public string Description => $"{Heading}  {DisplayText}";
    public string DisplayText
    {
        get
        {
            if (Strokes > 0) return Quote.Length > 0 ? Quote : $"{Strokes} 笔";
            if (Quote.Length == 0) return Text.Length > 0 ? Text : "查看原文位置";
            return Text.Length == 0 || Text == Quote ? Quote : $"{Quote}  ·  {Text}";
        }
    }
    public string Preview => DisplayText.Length <= 360 ? DisplayText : DisplayText[..(char.IsHighSurrogate(DisplayText[359]) ? 359 : 360)] + "…";
    public Brush Indicator
    {
        get
        {
            var color = Accent ?? Color.FromRgb(108, 136, 176);
            color.A = 255;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }

    internal static Point Relative(Point point, Size size) =>
        new(Math.Clamp(point.X / size.Width, 0, 1), Math.Clamp(point.Y / size.Height, 0, 1));
}

internal sealed record ReviewCollection(IReadOnlyList<ReviewItem> Items, int Unavailable, bool Limited)
{
    private const int MaxAnnotations = 100000;
    private const int MaxItems = 20000;

    // Read standard, visible PDF annotations. Inkboard's own saved appearance
    // may be stale after an edit or undo. The live document supplies those.
    internal static ReviewCollection FromPdf(PdfEngineDocument source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var reader = PdfReaders.Open(source.Content);
        using var pdf = new PdfDocument(reader);
        var attached = new Lazy<bool>(() => PdfHandwritingPersistenceService.HasEditableAttachment(pdf));
        var items = new List<ReviewItem>();
        var failures = 0;
        var remaining = MaxAnnotations;
        for (var number = 1; number <= source.PageCount; number++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var page = pdf.GetPage(number).GetPdfObject();
                if (page.GetAsArray(PdfName.Annots) is not { } list) continue;
                var space = source.PageLayouts[number - 1].Coordinates;
                ReviewItem? ink = null;
                for (var i = 0; i < list.Size(); i++)
                {
                    if ((i & 63) == 0) token.ThrowIfCancellationRequested();
                    if (--remaining < 0 || items.Count >= MaxItems) return new(items, failures, true);
                    try
                    {
                        if (source.PageLayouts[number - 1].Annotations.Legacy?.Contains(i) == true ||
                            list.GetAsDictionary(i) is not { } data || Parse(data, space, number, attached) is not { } note) continue;
                        if (note.Partial) failures++;
                        if (note.Kind != ReviewKind.Ink) items.Add(note);
                        else if (ink == null) ink = note;
                        else ink = (note.Fraction.Y < ink.Fraction.Y ? note : ink) with { Strokes = ink.Strokes + note.Strokes };
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException) { failures++; }
                }
                if (ink != null) items.Add(ink);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { failures++; }
        }
        return new(items, failures, false);
    }

    private static ReviewItem? Parse(PdfDictionary data, PageCoordinates space, int number, Lazy<bool> attached)
    {
        // Ignore invisible, hidden and NoView annotations, popups and replies.
        if (((data.GetAsNumber(PdfName.F)?.IntValue() ?? 0) & 35) != 0 || data.ContainsKey(PdfName.IRT)) return null;
        var type = data.GetAsName(PdfName.Subtype)?.GetValue();
        var kind = type switch
        {
            "Highlight" or "Underline" or "StrikeOut" or "Squiggly" => ReviewKind.Mark,
            "Text" or "FreeText" => ReviewKind.Comment,
            "Ink" => ReviewKind.Ink,
            _ => (ReviewKind?)null
        };
        if (kind == null) return null;
        if (AnnotationDisplay.Managed(data) && attached.Value) return null;

        if (data.GetAsArray(PdfName.Rect) is not { } box || box.Size() != 4) return null;
        var bounds = new Rect(PointAt(box, 0), PointAt(box, 2));
        bounds.Intersect(space.Bounds);
        if (bounds.IsEmpty) return null;
        var quads = new List<TextQuad>();
        var partial = false;
        if (kind == ReviewKind.Mark && data.GetAsArray(PdfName.QuadPoints) is { } points)
        {
            partial = points.Size() > 8192 || points.Size() % 8 != 0;
            for (var i = 0; i + 7 < Math.Min(points.Size(), 8192); i += 8)
            {
                var a = PointAt(points, i);
                var b = PointAt(points, i + 2);
                var c = PointAt(points, i + 4);
                var d = PointAt(points, i + 6);
                // Readers emit both counterclockwise and Z-order QuadPoints.
                if ((a - d).Length < (a - c).Length) (c, d) = (d, c);
                var quad = new TextQuad(a, b, c, d);
                if (quad.Width > 0 && quad.Height > 0 && space.Bounds.IntersectsWith(quad.Bounds)) quads.Add(quad);
            }
        }
        var label = type switch
        {
            "Highlight" => "高亮", "Underline" => "下划线", "StrikeOut" => "删除线", "Squiggly" => "波浪线",
            "Ink" => "笔迹", "FreeText" => "文字批注", _ => "批注"
        };
        var text = data.GetAsString(PdfName.Contents)?.ToUnicodeString()?.Trim() ?? "";
        if (text.Length > 8192)
        {
            partial = true;
            text = text[..(char.IsHighSurrogate(text[8191]) ? 8191 : 8192)] + "…";
        }
        var paths = kind == ReviewKind.Ink ? data.GetAsArray(PdfName.InkList) : null;
        var strokes = kind == ReviewKind.Ink ? Math.Clamp(paths?.Size() ?? 1, 1, 10000) : 0;
        var position = quads.Count > 0 ? quads[0].Center : bounds.TopLeft;
        // Ink rectangles often include a large empty margin. Use a real
        // contact point when the PDF supplies a usable first path.
        if (paths != null && paths.Size() > 0 && paths.GetAsArray(0) is { } path && path.Size() >= 2 &&
            path.GetAsNumber(0) is { } px && path.GetAsNumber(1) is { } py &&
            double.IsFinite(px.DoubleValue()) && double.IsFinite(py.DoubleValue()))
        {
            var start = space.FromPdf(px.DoubleValue(), py.DoubleValue());
            if (bounds.Contains(start)) position = start;
        }
        return new(number, kind.Value, label, text, ReviewItem.Relative(position, space.Size),
            ColorOf(data.GetAsArray(PdfName.C)), strokes, true) { Quads = quads.ToArray(), Partial = partial };

        Point PointAt(PdfArray values, int index)
        {
            var x = values.GetAsNumber(index).DoubleValue();
            var y = values.GetAsNumber(index + 1).DoubleValue();
            if (!double.IsFinite(x) || !double.IsFinite(y)) throw new System.IO.InvalidDataException();
            return space.FromPdf(x, y);
        }
    }

    private static Color? ColorOf(PdfArray? values)
    {
        if (values == null || values.Size() != 3) return null;
        byte Channel(int i) => (byte)Math.Clamp(Math.Round((values.GetAsNumber(i)?.DoubleValue() ?? 0) * 255), 0, 255);
        return Color.FromRgb(Channel(0), Channel(1), Channel(2));
    }
}
