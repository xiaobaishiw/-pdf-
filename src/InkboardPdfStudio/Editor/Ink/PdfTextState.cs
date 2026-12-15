using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Editor.Ink;

public enum PdfTextMarkKind { Highlight, Underline, StrikeOut }

/// <summary>Standard QuadPoints order, in unrotated PDF user space. Never depends on OCR availability.</summary>
public sealed record PdfTextMark(string Id, int PageNumber, PdfTextMarkKind Kind, Color Color, double[] Points)
{
    public string? PictureId { get; init; }
    public double[]? LocalPoints { get; init; }

    internal static Matrix ImageTransform(Rect bounds, double rotation)
    {
        var matrix = Matrix.Identity;
        matrix.Scale(bounds.Width, bounds.Height);
        matrix.Translate(bounds.Left, bounds.Top);
        matrix.RotateAt(rotation, bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        return matrix;
    }

    internal PdfTextMark Attach(string id, Rect box, double rotation, PageCoordinates space)
    {
        var inverse = ImageTransform(box, rotation);
        inverse.Invert();
        return this with { PictureId = id, LocalPoints = TransformPoints(Points, p => inverse.Transform(space.FromPdf(p.X, p.Y))) };
    }

    internal PdfTextMark Reposition(Rect box, double rotation, PageCoordinates space)
    {
        if (LocalPoints is null || LocalPoints.Length != Points.Length) return this;
        var matrix = ImageTransform(box, rotation);
        return this with { Points = TransformPoints(LocalPoints, p => space.ToPdf(matrix.Transform(p))) };
    }

    private static double[] TransformPoints(double[] source, Func<Point, Point> map)
    {
        var result = new double[source.Length];
        for (var i = 0; i + 1 < source.Length; i += 2)
        {
            var p = map(new Point(source[i], source[i + 1]));
            result[i] = p.X;
            result[i + 1] = p.Y;
        }
        return result;
    }

    public static PdfTextMark Create(int page, PdfTextMarkKind kind, Color color, PageCoordinates space, IEnumerable<TextQuad> quads)
    {
        var data = quads.SelectMany(q => new[] { q.TopLeft, q.TopRight, q.BottomLeft, q.BottomRight })
            .Select(space.ToPdf).SelectMany(p => new[] { p.X, p.Y }).ToArray();
        return new(Guid.NewGuid().ToString("N"), page, kind, color, data);
    }

    public IEnumerable<TextQuad> Quads(PageCoordinates page)
    {
        for (var i = 0; i + 7 < Points.Length; i += 8)
            yield return new(page.FromPdf(Points[i], Points[i + 1]), page.FromPdf(Points[i + 2], Points[i + 3]),
                page.FromPdf(Points[i + 4], Points[i + 5]), page.FromPdf(Points[i + 6], Points[i + 7]));
    }
}

public sealed record PdfTextStyle(string Family, double Size, bool Bold, bool Italic, Color Foreground, Color Background,
    bool Underline = false)
{
    public static PdfTextStyle Default { get; } = new("Microsoft YaHei", 14, false, false, Color.FromRgb(24, 32, 44), Colors.Transparent);
}

public sealed record TextStyleSpan(int Start, int Length, PdfTextStyle Style);

internal sealed record NativeTextRemoval(int Page, string Fingerprint, IReadOnlyList<int> Operators);
internal sealed record NativeImagePlacement(int Page, string Fingerprint, int Operator, Rect Original, Rect Destination);
// The mask lives in the source image grid, never in zoomed screen units.
// Adjacent tiles share one immutable map and have their own local offsets.
internal sealed record ScanRestoration(Rect Area, int Width, int Height, byte[] Mask,
    Color TL, Color TR, Color BL, Color BR)
{
    // Mask values: 0 untouched, 1 stroke, 2 antialiasing, 4 recovered rule.
    internal Color[]? RuleColors { get; init; }
    internal bool HasShadow { get; init; }
    internal bool IsSolid => TL == TR && TL == BL && TL == BR;
    internal Color At(int x, int y)
    {
        if (RuleColors != null && Mask[y*Width+x]==4) return RuleColors[y];
        if (IsSolid) return TL;
        var u = (double)x / (Width-1);
        var v = (double)y / (Height-1);
        byte Mix(byte a, byte b, byte c, byte d) =>
            (byte)Math.Round((a+(b-a)*u)*(1-v) + (c+(d-c)*u)*v);
        return Color.FromRgb(Mix(TL.R,TR.R,BL.R,BR.R), Mix(TL.G,TR.G,BL.G,BR.G), Mix(TL.B,TR.B,BL.B,BR.B));
    }
}

internal sealed record ScanLineChange(int Page, string Fingerprint, int Operator, string Name, Rect Region, Int32Rect Pixels, Color Paper)
{
    internal Rect Visible { get; init; } = Region;
    internal ScanRestoration? Restore { get; init; }
    internal int OffsetX { get; init; }
    internal int OffsetY { get; init; }
}

public sealed record PdfTextBox(string Id, int PageNumber, string Text, double X, double Y, double Width,
    double Height, PdfTextStyle Style)
{
    [JsonIgnore] public Rect Bounds => new(X, Y, Width, Height);
    // An edit targets the immutable input snapshot only. Never accept PDF operator numbers from embedded JSON.
    [JsonIgnore] public IReadOnlyList<int> Replaces { get; init; } = [];
    [JsonIgnore] public string? SourceFingerprint { get; init; }
    [JsonIgnore] public bool Modified { get; init; }
    public IReadOnlyList<TextStyleSpan> Formatting { get; init; } = [];
    public double? FirstBaseline { get; init; }
    public double? LineSpacing { get; init; }
    // A substitute font rarely has both the exact width and height of the
    // scan. Store its horizontal scale so reopening keeps the same geometry.
    public double HorizontalScale { get; init; } = 1;
    [JsonIgnore] internal double WidthScale => HorizontalScale is >= .70 and <= 1.45 ? HorizontalScale : 1;
    public PdfTextStyle StyleAt(int offset) => Formatting.FirstOrDefault(f => f.Start <= offset && offset < f.Start + f.Length)?.Style ?? Style;
}

public sealed record PdfStudioState(IReadOnlyList<PdfTextMark> Marks, IReadOnlyList<PdfTextBox> Boxes)
{
    public static PdfStudioState Empty { get; } = new([], []);
    [JsonIgnore] public bool HasContent => Marks.Count > 0 || Boxes.Count > 0;
    [JsonIgnore] internal IReadOnlyList<NativeTextRemoval> RemovedText { get; init; } = [];
    [JsonIgnore] internal IReadOnlyList<NativeImagePlacement> ImagePlacements { get; init; } = [];
    [JsonIgnore] internal IReadOnlyList<ScanLineChange> ScanChanges { get; init; } = [];
    [JsonIgnore] internal IReadOnlyList<(int Page, string Id)> DeletedBoxes { get; init; } = [];
    internal bool SamePageContent(PdfStudioState other) => ReferenceEquals(Boxes, other.Boxes) &&
        ReferenceEquals(DeletedBoxes, other.DeletedBoxes) && ReferenceEquals(RemovedText, other.RemovedText) &&
        ReferenceEquals(ImagePlacements, other.ImagePlacements) && ReferenceEquals(ScanChanges, other.ScanChanges);
}
