namespace InkboardPdfStudio.Models;

public sealed record FolderCardItem(
    string Title,
    int ItemCount,
    string FilePath = "",
    string ColorHex = "#E8F0FE")
{
    public string ItemCountLabel => FormattableString.Invariant($"{ItemCount} \u4E2A\u9879\u76EE");
}

public sealed record LibraryBreadcrumbItem(string Title, string FolderPath);

public sealed record FolderMoveTargetItem(string Title, string FolderPath);
