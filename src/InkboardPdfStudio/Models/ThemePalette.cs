using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace InkboardPdfStudio.Models;

public sealed class ThemePalette
{
    public MediaColor AppBackgroundColor { get; init; }

    public MediaColor PanelBackgroundColor { get; init; }

    public MediaColor PanelAltBackgroundColor { get; init; }

    public MediaColor PanelSubtleBackgroundColor { get; init; }

    public MediaColor AccentColor { get; init; }

    public MediaColor AccentSoftColor { get; init; }

    public MediaColor TextPrimaryColor { get; init; }

    public MediaColor TextMutedColor { get; init; }

    public MediaColor WorkspaceSurfaceColor { get; init; }

    public MediaColor FloatingPanelColor { get; init; }

    public MediaColor FloatingPanelAltColor { get; init; }

    public MediaColor GlassPanelColor { get; init; }

    public MediaColor ToastColor { get; init; }

    public MediaColor FocusPanelColor { get; init; }

    public MediaColor FocusDetailPanelColor { get; init; }

    public MediaColor ToolSettingsPanelColor { get; init; }

    public MediaColor InfoChipColor { get; init; }

    public MediaColor GripColor { get; init; }

    public MediaColor PenIndicatorOuterColor { get; init; }

    public MediaColor WorkspaceChromePdfColor { get; init; }

    public MediaColor WorkspaceChromeBoardColor { get; init; }

    public MediaColor EditingSurfacePdfColor { get; init; }

    public MediaColor EditingSurfaceBoardColor { get; init; }

    public MediaColor EditingSurfacePdfBorderColor { get; init; }

    public MediaColor EditingSurfaceBoardBorderColor { get; init; }

    public MediaColor ToolButtonBackgroundColor { get; init; }

    public MediaColor ToolButtonForegroundColor { get; init; }

    public MediaColor ToolButtonSelectedForegroundColor { get; init; }

    public static ThemePalette Light { get; } = new()
    {
        AppBackgroundColor = FromHex("#FFF3F0E8"),
        PanelBackgroundColor = FromHex("#FFF9F6EF"),
        PanelAltBackgroundColor = FromHex("#FFEAE4D5"),
        PanelSubtleBackgroundColor = FromHex("#FFF9F5EB"),
        AccentColor = FromHex("#FF1E5C4E"),
        AccentSoftColor = FromHex("#FFD6E4DF"),
        TextPrimaryColor = FromHex("#FF1E2421"),
        TextMutedColor = FromHex("#FF59615C"),
        WorkspaceSurfaceColor = FromHex("#FFFFFFFF"),
        FloatingPanelColor = FromHex("#FFF7FCF6"),
        FloatingPanelAltColor = FromHex("#FFF6F1E5"),
        GlassPanelColor = FromHex("#EFFFFFFF"),
        ToastColor = FromHex("#FFF9FCF7"),
        FocusPanelColor = FromHex("#FFF5FCF7"),
        FocusDetailPanelColor = FromHex("#FFFBFDF8"),
        ToolSettingsPanelColor = FromHex("#FFFDFBF6"),
        InfoChipColor = FromHex("#FFF1ECE0"),
        GripColor = FromHex("#FFE6E0D2"),
        PenIndicatorOuterColor = FromHex("#22FFFFFF"),
        WorkspaceChromePdfColor = FromHex("#FFE7E4DC"),
        WorkspaceChromeBoardColor = FromHex("#FFF6F2E9"),
        EditingSurfacePdfColor = FromHex("#FFFFFFFF"),
        EditingSurfaceBoardColor = FromHex("#FFFFFCF4"),
        EditingSurfacePdfBorderColor = FromHex("#FFC8C1B5"),
        EditingSurfaceBoardBorderColor = FromHex("#FFDED6C6"),
        ToolButtonBackgroundColor = FromHex("#E6FFFFFF"),
        ToolButtonForegroundColor = FromHex("#FF1E2421"),
        ToolButtonSelectedForegroundColor = FromHex("#FFFFFFFF")
    };

    public static ThemePalette Dark { get; } = new()
    {
        AppBackgroundColor = FromHex("#FF101617"),
        PanelBackgroundColor = FromHex("#FF172021"),
        PanelAltBackgroundColor = FromHex("#FF233032"),
        PanelSubtleBackgroundColor = FromHex("#FF1A2325"),
        AccentColor = FromHex("#FF4DB39C"),
        AccentSoftColor = FromHex("#FF33534C"),
        TextPrimaryColor = FromHex("#FFF2F6F4"),
        TextMutedColor = FromHex("#FFB4C0BC"),
        WorkspaceSurfaceColor = FromHex("#FF101617"),
        FloatingPanelColor = FromHex("#FF182325"),
        FloatingPanelAltColor = FromHex("#FF1F2B2D"),
        GlassPanelColor = FromHex("#E61A2325"),
        ToastColor = FromHex("#FF182325"),
        FocusPanelColor = FromHex("#FF182123"),
        FocusDetailPanelColor = FromHex("#FF1B2527"),
        ToolSettingsPanelColor = FromHex("#FF1A2425"),
        InfoChipColor = FromHex("#FF273335"),
        GripColor = FromHex("#FF2B383A"),
        PenIndicatorOuterColor = FromHex("#334DB39C"),
        WorkspaceChromePdfColor = FromHex("#FF1B2527"),
        WorkspaceChromeBoardColor = FromHex("#FF162022"),
        EditingSurfacePdfColor = FromHex("#FF101617"),
        EditingSurfaceBoardColor = FromHex("#FF162022"),
        EditingSurfacePdfBorderColor = FromHex("#FF304043"),
        EditingSurfaceBoardBorderColor = FromHex("#FF2B3A3C"),
        ToolButtonBackgroundColor = FromHex("#FF243032"),
        ToolButtonForegroundColor = FromHex("#FFF2F6F4"),
        ToolButtonSelectedForegroundColor = FromHex("#FF071110")
    };

    private static MediaColor FromHex(string value) => (MediaColor)MediaColorConverter.ConvertFromString(value);
}
