using System.Text.Json.Serialization;

namespace InkboardPdfStudio.Editor.Ink;

public enum PdfParagraphAlignment { Left, Center, Right, Justify }

// Lengths are relative to the base font size, except for the two paragraph
// spaces, which stay in points when the text is resized.
public sealed record PdfParagraphStyle(PdfParagraphAlignment Alignment = PdfParagraphAlignment.Left,
    double FirstLineEm = 0, double Before = 0, double After = 0, bool Wrap = false)
{
    internal static readonly PdfParagraphStyle Default = new();

    internal bool IsValid => Enum.IsDefined(Alignment) && FirstLineEm is >= 0 and <= 8 &&
        Before is >= 0 and <= 256 && After is >= 0 and <= 256;
}

public sealed partial record PdfTextBox
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PdfParagraphStyle? Paragraph { get; init; }

    [JsonIgnore] internal PdfParagraphStyle ParagraphStyle =>
        Paragraph is { IsValid:true } p ? p : PdfParagraphStyle.Default;
    // A split is a draft instruction. The document contains two regular
    // independent text frames after the user applies it.
    [JsonIgnore] internal int SplitAt { get; init; }
}
