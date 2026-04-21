using System.Collections.Generic;

namespace InkboardPdfStudio.Models;

public sealed class CommitPackageMetadata
{
    public string SourcePdfPath { get; set; } = string.Empty;

    public string OutputPdfPath { get; set; } = string.Empty;

    public string ExportMode { get; set; } = "FlattenedAnnotatedPdf";

    public int PageCount { get; set; }

    public int StrokeCount { get; set; }

    public DateTimeOffset CommittedAt { get; set; }

    public Dictionary<int, string> PageInkPayloads { get; set; } = new();
}
