namespace InkboardPdfStudio.Models;

public sealed record DocumentTabSessionSnapshot(IReadOnlyList<string> OpenDocumentPaths, string? ActiveDocumentPath);
