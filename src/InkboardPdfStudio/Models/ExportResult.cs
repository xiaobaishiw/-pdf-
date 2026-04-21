namespace InkboardPdfStudio.Models;

public sealed class ExportResult
{
    public bool Success { get; init; }

    public string? OutputPath { get; init; }

    public string Message { get; init; } = string.Empty;
}
