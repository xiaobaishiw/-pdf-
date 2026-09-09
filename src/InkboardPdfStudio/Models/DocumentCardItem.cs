namespace InkboardPdfStudio.Models;

public sealed record DocumentCardItem(
    string Title,
    string OpenedLabel,
    string Badge,
    string FilePath,
    string CardColorHex = "#FFFFFF");
