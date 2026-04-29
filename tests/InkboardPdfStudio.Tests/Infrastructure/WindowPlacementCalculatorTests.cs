using System.IO;
using System.Windows;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class WindowPlacementCalculatorTests
{
    public static void Run()
    {
        CreateDefault_ShouldCenterTheWindowInsideTheWorkArea();
        Normalize_ShouldClampOffScreenBoundsIntoView();
        Normalize_ShouldPreserveMaximizedState();
        WindowPlacementStore_ShouldRoundTripPlacement();
    }

    private static void CreateDefault_ShouldCenterTheWindowInsideTheWorkArea()
    {
        var workArea = new Rect(0, 0, 1920, 1080);

        var placement = WindowPlacementCalculator.CreateDefault(workArea);

        TestAssert.Equal(WindowState.Normal, placement.State);
        TestAssert.True(placement.Width > 1500 && placement.Width < 1700);
        TestAssert.True(placement.Height > 850 && placement.Height < 950);
        TestAssert.True(placement.Left > 100 && placement.Left < 200);
        TestAssert.True(placement.Top > 80 && placement.Top < 130);
    }

    private static void Normalize_ShouldClampOffScreenBoundsIntoView()
    {
        var workArea = new Rect(0, 0, 1366, 768);
        var placement = new WindowPlacementSnapshot(-240, -120, 1800, 1200, WindowState.Normal);

        var normalized = WindowPlacementCalculator.Normalize(placement, workArea);

        TestAssert.Equal(WindowState.Normal, normalized.State);
        TestAssert.True(normalized.Left >= 0);
        TestAssert.True(normalized.Top >= 0);
        TestAssert.True(normalized.Left + normalized.Width <= 1366);
        TestAssert.True(normalized.Top + normalized.Height <= 768);
    }

    private static void Normalize_ShouldPreserveMaximizedState()
    {
        var workArea = new Rect(0, 0, 1920, 1080);
        var placement = new WindowPlacementSnapshot(-40, -30, 2200, 1400, WindowState.Maximized);

        var normalized = WindowPlacementCalculator.Normalize(placement, workArea);

        TestAssert.Equal(WindowState.Maximized, normalized.State);
        TestAssert.True(normalized.Left >= 0);
        TestAssert.True(normalized.Top >= 0);
        TestAssert.True(normalized.Left + normalized.Width <= 1920);
        TestAssert.True(normalized.Top + normalized.Height <= 1080);
    }

    private static void WindowPlacementStore_ShouldRoundTripPlacement()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"inkboard-placement-{Guid.NewGuid():N}.json");
        var store = new WindowPlacementStore(filePath);
        var placement = new WindowPlacementSnapshot(120, 80, 1600, 920, WindowState.Maximized);

        store.Save(placement);
        var loaded = store.Load();

        TestAssert.True(loaded is not null);
        TestAssert.Equal(placement.Left, loaded!.Left);
        TestAssert.Equal(placement.Top, loaded.Top);
        TestAssert.Equal(placement.Width, loaded.Width);
        TestAssert.Equal(placement.Height, loaded.Height);
        TestAssert.Equal(placement.State, loaded.State);

        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
