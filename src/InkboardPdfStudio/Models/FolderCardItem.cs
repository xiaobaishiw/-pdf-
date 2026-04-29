namespace InkboardPdfStudio.Models;

public sealed record FolderCardItem(string Title, int ItemCount)
{
    public string ItemCountLabel => FormattableString.Invariant($"{ItemCount} \u4E2A\u9879\u76EE");
}
