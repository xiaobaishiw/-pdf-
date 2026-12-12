using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Models;

public sealed record FolderCardItem(
    string Title,
    int ItemCount,
    string FilePath = "",
    string ColorHex = "#E9EEF5",
    string? TextColorHex = null)
{
    public string ItemCountLabel => FormattableString.Invariant($"{ItemCount} 个项目");

    /// <summary>
    /// 卡片文字显示色：用户指定则用指定色，否则按背景亮度自动
    /// （亮色卡片保持黑字、暗色卡片用白字），主题切换不再失真。
    /// </summary>
    public string EffectiveTextColorHex
        => !string.IsNullOrWhiteSpace(TextColorHex)
            ? TextColorHex!
            : ThemeDisplayColor.ReadableTextColorHex(ColorHex);
}

public sealed record LibraryBreadcrumbItem(string Title, string FolderPath);

public sealed record FolderMoveTargetItem(
    string Title,
    string FolderPath,
    string Breadcrumb,
    int ItemCount = 0,
    int Depth = 0,
    bool IsRoot = false)
{
    public string ItemCountLabel => IsRoot 
        ? FormattableString.Invariant($"{ItemCount} 个项目") 
        : FormattableString.Invariant($"{ItemCount} 项");
    
    public string IndentMargin => FormattableString.Invariant($"{Depth * 20},0,0,0");
};
