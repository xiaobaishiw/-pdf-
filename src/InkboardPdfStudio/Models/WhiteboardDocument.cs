using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Models;

public sealed record WhiteboardDocument(
    int FormatVersion,
    string Title,
    double CanvasWidth,
    double CanvasHeight,
    WhiteboardViewportSnapshot Viewport,
    HandwritingDocumentState Content,
    IReadOnlyList<WhiteboardResource>? Resources = null,
    WhiteboardAppearance? Appearance = null,
    WhiteboardExpansionRestrictions? ExpansionRestrictions = null,
    bool InitialViewportPending = false,
    double BackgroundOriginX = 0,
    double BackgroundOriginY = 0)
{
    public const int CurrentFormatVersion = 1;
    public const double DefaultCanvasWidth = 1_600;
    public const double DefaultCanvasHeight = 1_000;
    public const double MinimumCanvasWidth = 640;
    public const double MinimumCanvasHeight = 480;
    public const double ExtensionChunk = 512;
    public const double ContentMargin = 192;
    public const double EdgeGrowthThreshold = 96;

    // Source-compatible alias for older call sites and serialized documents.
    public const double DefaultCanvasExtent = DefaultCanvasWidth;
}

public sealed record WhiteboardExpansionRestrictions(
    bool TopBlocked,
    bool BottomBlocked,
    bool LeftBlocked,
    bool RightBlocked)
{
    public static WhiteboardExpansionRestrictions None { get; } = new(false, false, false, false);
}

public sealed record WhiteboardViewportSnapshot(
    double Zoom,
    double OffsetX,
    double OffsetY,
    int CoordinateSpaceVersion = 1)
{
    public const int CurrentCoordinateSpaceVersion = 2;
}

public sealed record WhiteboardResource(string Id, string Extension, string DataBase64);
