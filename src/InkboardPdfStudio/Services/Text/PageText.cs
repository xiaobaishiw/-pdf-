using System.Windows;

namespace InkboardPdfStudio.Services.Text;

public enum TextOrigin { Native, EmbeddedOcr, Recognized, InsertedImage, TextBox }

public sealed record TextAtom(string Value, TextQuad Quad, TextOrigin Origin, double Confidence = 1,
    int Run = -1, string? ObjectId = null)
{
    public bool IsOcr => Origin is TextOrigin.Recognized or TextOrigin.InsertedImage;
    public bool Corrected { get; init; }
    public bool IsSpace => string.IsNullOrWhiteSpace(Value);
}

public sealed record TextLine(IReadOnlyList<TextAtom> Atoms)
{
    public Rect Bounds { get; } = Atoms.Aggregate(Rect.Empty, (b, a) => Rect.Union(b, a.Quad.Bounds));
    public string Text => string.Concat(Atoms.Select(x => x.Value));
    public bool HasOcr => Atoms.Any(x => x.IsOcr);
    public double Confidence => Atoms.Count == 0 ? 0 : Atoms.Average(a => a.Confidence);
    public TextLine Map(Func<Point, Point> map) => new(Atoms.Select(a => a with { Quad = a.Quad.Map(map) }).ToArray());
}

public readonly record struct TextAnchor(int Line, int Offset);

public sealed record PageTextRange(int PageNumber, string Text, IReadOnlyList<TextQuad> Quads,
    IReadOnlyList<TextAtom> Atoms, IReadOnlyList<int> Lines)
{
    public bool HasOcr => Atoms.Any(a => a.IsOcr);
    public bool IsUncertain => Atoms.Any(a => a.IsOcr && a.Confidence < .78);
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
