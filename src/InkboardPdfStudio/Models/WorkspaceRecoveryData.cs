namespace InkboardPdfStudio.Models;

public sealed class WorkspaceRecoveryData
{
    public int Version { get; set; } = 1;

    public ShellMode ShellMode { get; set; } = ShellMode.Professional;

    public string? ActiveDocumentPath { get; set; }

    public List<EditorSessionData> OpenDocuments { get; set; } = [];
}
