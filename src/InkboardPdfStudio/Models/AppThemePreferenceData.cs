namespace InkboardPdfStudio.Models;

public sealed class AppThemePreferenceData
{
    public AppThemeMode Mode { get; set; } = AppThemeMode.FollowSystem;

    public int DarkStartMinutes { get; set; } = 19 * 60;

    public int LightStartMinutes { get; set; } = 7 * 60;
}
