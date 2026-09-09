namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingLayerState(
    string Id,
    string Name,
    HandwritingDocumentState Content,
    double ViewportZoom = 1,
    double ViewportOffsetX = 0,
    double ViewportOffsetY = 0,
    int CurrentPageNumber = 1);
