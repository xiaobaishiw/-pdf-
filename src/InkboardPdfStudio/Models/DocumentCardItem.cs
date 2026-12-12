namespace InkboardPdfStudio.Models;

public sealed record DocumentCardItem(
    string Title,
    string OpenedLabel,
    string Badge,
    string FilePath,
    string CardColorHex = "#FFFFFF")
{
    /// <summary>文档卡文字自适配：按卡片背景亮度自动选深/浅字。</summary>
    public string EffectiveTextColorHex
        => InkboardPdfStudio.Infrastructure.ThemeDisplayColor.ReadableTextColorHex(CardColorHex);
}
