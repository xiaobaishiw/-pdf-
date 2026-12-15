namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingDocumentState(
    string SourcePath,
    IReadOnlyList<HandwritingPageState> Pages,
    IReadOnlyList<HandwritingCommentState>? Comments = null,
    IReadOnlyList<HandwritingShapeState>? Shapes = null,
    IReadOnlyList<HandwritingImageState>? Images = null,
    IReadOnlyList<HandwritingLayerState>? Layers = null,
    PdfStudioState? TextStudio = null)
{
    // Neither the source bytes nor the file's concurrency stamp belong in the PDF attachment.
    [System.Text.Json.Serialization.JsonIgnore]
    internal Services.Documents.PdfFileRevision? FileRevision { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal Task<byte[]>? EditedContent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal IReadOnlyDictionary<string,System.Windows.Media.Imaging.BitmapSource>? PictureAssets { get; init; }
}
