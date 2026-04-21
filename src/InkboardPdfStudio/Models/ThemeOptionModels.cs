namespace InkboardPdfStudio.Models;

public sealed class ThemeModeOption
{
    public AppThemeMode Mode { get; init; }

    public string Label { get; init; } = string.Empty;
}

public sealed class ThemeTimeOption
{
    public int Minutes { get; init; }

    public string Label { get; init; } = string.Empty;
}
