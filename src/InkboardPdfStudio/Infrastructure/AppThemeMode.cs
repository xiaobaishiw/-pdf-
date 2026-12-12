namespace InkboardPdfStudio.Infrastructure;

public enum AppThemeMode
{
    System,
    Light,
    Dark,
}

public static class AppThemeModeExtensions
{
    public static AppThemeMode Cycle(this AppThemeMode mode)
        => mode switch
        {
            AppThemeMode.System => AppThemeMode.Light,
            AppThemeMode.Light => AppThemeMode.Dark,
            _ => AppThemeMode.System,
        };

    public static string ToDisplayName(this AppThemeMode mode)
        => mode switch
        {
            AppThemeMode.System => "跟随系统",
            AppThemeMode.Light => "浅色模式",
            AppThemeMode.Dark => "暗黑模式",
            _ => "跟随系统",
        };
}
