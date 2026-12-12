using System.Windows;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// Places the inline comment editor next to its bubble while keeping the panel inside the
/// visible workspace. Keeping the panel in the workspace (instead of a top-level popup
/// window) is what stops it from turning into a screen-sized window whose clicks fall
/// outside its own hit area.
/// </summary>
public static class CommentPanelPlacement
{
    public const double Gap = 10;
    public const double ScreenMargin = 12;
    public const double PreferredWidth = 360;
    public const double PreferredHeight = 520;
    public const double MinimumWidth = 280;
    public const double MinimumHeight = 300;

    public static Size FitPanelSize(Size available)
        => new(
            Fit(available.Width - (ScreenMargin * 2), MinimumWidth, PreferredWidth),
            Fit(available.Height - (ScreenMargin * 2), MinimumHeight, PreferredHeight));

    public static Point PlacePanel(Point anchor, Size anchorSize, Size panelSize, Size available)
    {
        var maxX = Math.Max(ScreenMargin, available.Width - panelSize.Width - ScreenMargin);
        var maxY = Math.Max(ScreenMargin, available.Height - panelSize.Height - ScreenMargin);

        var right = anchor.X + anchorSize.Width + Gap;
        var x = right;
        if (right > maxX)
        {
            var left = anchor.X - panelSize.Width - Gap;
            x = left >= ScreenMargin ? left : maxX;
        }

        return new Point(
            Math.Clamp(x, ScreenMargin, maxX),
            Math.Clamp(anchor.Y, ScreenMargin, maxY));
    }

    private static double Fit(double available, double minimum, double preferred)
    {
        var max = Math.Max(minimum, preferred);
        return Math.Clamp(available, minimum, max);
    }
}
