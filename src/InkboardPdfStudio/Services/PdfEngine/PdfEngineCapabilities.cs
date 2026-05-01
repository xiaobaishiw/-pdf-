namespace InkboardPdfStudio.Services.PdfEngine;

public sealed record PdfEngineCapabilities(
    bool IsOffline,
    bool SupportsPageLayout,
    bool SupportsRender,
    bool SupportsNativeText,
    bool SupportsAnnotationWriteback);
