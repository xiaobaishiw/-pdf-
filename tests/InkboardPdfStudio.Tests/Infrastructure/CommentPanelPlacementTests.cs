using System.Windows;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class CommentPanelPlacementTests
{
    public static void Run()
    {
        PanelSize_ShouldStayCompactAndInsideTheWorkspace();
        Panel_ShouldOpenNextToTheBubble();
        Panel_ShouldFlipToTheLeftSideWhenItDoesNotFit();
        Panel_ShouldStayInsideTheWorkspaceForBubblesNearTheEdges();
    }

    private static void PanelSize_ShouldStayCompactAndInsideTheWorkspace()
    {
        var size = CommentPanelPlacement.FitPanelSize(new Size(1200, 800));

        TestAssert.Equal(CommentPanelPlacement.PreferredWidth, size.Width);
        TestAssert.Equal(CommentPanelPlacement.PreferredHeight, size.Height);

        // A short window (like a laptop-sized editor window) must not produce a panel that
        // is taller than the workspace, which is how the old popup ended up screen sized.
        var small = CommentPanelPlacement.FitPanelSize(new Size(900, 460));
        TestAssert.True(small.Width <= 900, "The panel must fit the workspace width.");
        TestAssert.True(small.Height <= 460, "The panel must fit the workspace height.");
        TestAssert.True(small.Height >= CommentPanelPlacement.MinimumHeight, "The panel keeps a usable minimum height.");
    }

    private static void Panel_ShouldOpenNextToTheBubble()
    {
        var position = CommentPanelPlacement.PlacePanel(
            new Point(100, 200),
            new Size(28, 28),
            new Size(360, 520),
            new Size(1200, 800));

        TestAssert.Equal(100 + 28 + CommentPanelPlacement.Gap, position.X);
        TestAssert.Equal(200d, position.Y);
    }

    private static void Panel_ShouldFlipToTheLeftSideWhenItDoesNotFit()
    {
        var position = CommentPanelPlacement.PlacePanel(
            new Point(900, 100),
            new Size(28, 28),
            new Size(360, 520),
            new Size(1000, 800));

        TestAssert.True(position.X < 900, "The panel should flip to the left of the bubble instead of running off the workspace.");
        TestAssert.True(position.X >= CommentPanelPlacement.ScreenMargin, "The panel must stay inside the workspace.");
        TestAssert.True(position.X + 360 <= 1000, "The panel must not overflow the workspace.");
    }

    private static void Panel_ShouldStayInsideTheWorkspaceForBubblesNearTheEdges()
    {
        var available = new Size(800, 500);
        var panelSize = CommentPanelPlacement.FitPanelSize(available);

        foreach (var anchor in new[]
                 {
                     new Point(0, 0),
                     new Point(780, 480),
                     new Point(400, 490),
                     new Point(790, 0),
                 })
        {
            var position = CommentPanelPlacement.PlacePanel(anchor, new Size(28, 28), panelSize, available);

            TestAssert.True(position.X >= CommentPanelPlacement.ScreenMargin, $"Panel X {position.X} must respect the margin.");
            TestAssert.True(position.Y >= CommentPanelPlacement.ScreenMargin, $"Panel Y {position.Y} must respect the margin.");
            TestAssert.True(
                position.X + panelSize.Width <= available.Width,
                $"Panel must not overflow the workspace horizontally for anchor {anchor}.");
            TestAssert.True(
                position.Y + panelSize.Height <= available.Height,
                $"Panel must not overflow the workspace vertically for anchor {anchor}.");
        }
    }
}
