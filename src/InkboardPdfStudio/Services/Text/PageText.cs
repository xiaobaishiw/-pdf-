using System.Windows;

namespace InkboardPdfStudio.Services.Text;

public enum TextOrigin { Native, EmbeddedOcr, Recognized, InsertedImage, TextBox }

public sealed record TextAtom(string Value, TextQuad Quad, TextOrigin Origin, double Confidence = 1,
    int Run = -1, string? ObjectId = null)
{
    public bool IsOcr => Origin is TextOrigin.Recognized or TextOrigin.InsertedImage;
    public bool IsUncertain => IsOcr && Confidence < .82;
    // Embedded search glyphs have detector margins too, but must never
    // enter the local OCR cache or trigger a new recognition job.
    internal bool IsImageText => IsOcr || Origin == TextOrigin.EmbeddedOcr;
    public bool Corrected { get; init; }
    // Explicit Tc belongs to letter spacing, not a token boundary.
    internal double TrackingAdvance { get; init; }
    public bool IsSpace => string.IsNullOrWhiteSpace(Value);
}

public sealed record TextLine(IReadOnlyList<TextAtom> Atoms)
{
    public Rect Bounds { get; } = Atoms.Aggregate(Rect.Empty, (b, a) => Rect.Union(b, a.Quad.Bounds));
    public string Text => string.Concat(Atoms.Select(x => x.Value));
    public bool HasOcr => Atoms.Any(x => x.IsOcr);
    public double Confidence => Atoms.Count == 0 ? 0 : Atoms.Average(a => a.Confidence);
    // Hidden OCR rows still protect the underlying pixels during separation.
    internal bool Excluded { get; init; }
    public TextLine Map(Func<Point, Point> map) =>
        new(Atoms.Select(a => a with { Quad = a.Quad.Map(map) }).ToArray()) { Excluded = Excluded };
}

public readonly record struct TextAnchor(int Line, int Offset);

public sealed record PageTextRange(int PageNumber, string Text, IReadOnlyList<TextQuad> Quads,
    IReadOnlyList<TextAtom> Atoms, IReadOnlyList<int> Lines)
{
    public bool HasOcr => Atoms.Any(a => a.IsOcr);
    public bool IsUncertain => Atoms.Any(a => a.IsUncertain);
    public bool OnInsertedImage => Atoms.Any(a => a.Origin == TextOrigin.InsertedImage);
}

public sealed record OcrProgress(int Completed, int Total, string Stage);
public sealed record OcrRequest(IReadOnlyList<Rect>? Regions = null, int Orientation = -1);
public sealed record OcrPageResult(IReadOnlyList<TextLine> Lines, int DetectionCount = 0)
{
    public static OcrPageResult Empty { get; } = new(Array.Empty<TextLine>());
}

public interface IPageOcrEngine
{
    Task<OcrPageResult> ReadAsync(System.Windows.Media.Imaging.BitmapSource bitmap,
        OcrRequest request, IProgress<OcrProgress>? progress, CancellationToken cancellation);
}
