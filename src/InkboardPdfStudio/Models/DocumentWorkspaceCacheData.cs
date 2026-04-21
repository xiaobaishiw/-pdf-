namespace InkboardPdfStudio.Models;

public sealed class DocumentWorkspaceCacheData
{
    public string? DocumentPath { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public bool IsSyncedToSource { get; set; }

    public Dictionary<int, CanvasStateData> PdfPageStates { get; set; } = new();
}
