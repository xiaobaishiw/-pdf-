using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingLayerState(
    string Id,
    string Name,
    HandwritingDocumentState Content,
    double ViewportZoom = 1,
    double ViewportOffsetX = 0,
    double ViewportOffsetY = 0,
    int CurrentPageNumber = 1,
    double CanvasWidth = WhiteboardDocument.DefaultCanvasWidth,
    double CanvasHeight = WhiteboardDocument.DefaultCanvasHeight,
    WhiteboardAppearance? Appearance = null,
    WhiteboardExpansionRestrictions? ExpansionRestrictions = null,
    IReadOnlyList<WhiteboardResource>? Resources = null,
    EditorRibbonTab SelectedRibbonTab = EditorRibbonTab.Start,
    EditorToolKind SelectedTool = EditorToolKind.Pen,
    double BackgroundOriginX = 0,
    double BackgroundOriginY = 0);
