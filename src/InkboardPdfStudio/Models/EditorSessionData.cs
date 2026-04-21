using System.Collections.Generic;

namespace InkboardPdfStudio.Models;

public sealed class EditorSessionData
{
    public string? DocumentPath { get; set; }

    public string? DocumentTitle { get; set; }

    public WorkspaceMode WorkspaceMode { get; set; }

    public ShellMode ShellMode { get; set; }

    public bool HasCommittedInk { get; set; }

    public bool HasUnsavedChanges { get; set; }

    public bool HasPendingSourcePdfEdits { get; set; }

    public double ZoomFactor { get; set; }

    public int CurrentPage { get; set; } = 1;

    public int PageCount { get; set; }

    public string? CurrentSessionPath { get; set; }

    public CanvasStateData WhiteboardState { get; set; } = new();

    public Dictionary<int, CanvasStateData> PdfPageStates { get; set; } = new();
}
