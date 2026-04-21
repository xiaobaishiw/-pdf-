namespace InkboardPdfStudio.Models;

public sealed class EmbeddedPdfStatePayload
{
    public bool HasEditableState { get; set; }

    public EditorSessionData? Session { get; set; }

    public byte[]? BasePdfBytes { get; set; }
}
