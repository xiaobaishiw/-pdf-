namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingDocumentState(
    string SourcePath,
    IReadOnlyList<HandwritingPageState> Pages,
    IReadOnlyList<HandwritingCommentState>? Comments = null,
    IReadOnlyList<HandwritingShapeState>? Shapes = null,
    IReadOnlyList<HandwritingImageState>? Images = null,
    IReadOnlyList<HandwritingLayerState>? Layers = null);
