using System.IO;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class ThemePreferencesStoreTests
{
    public static void Run()
    {
        AppThemeMode_ShouldCycleThroughSystemLightDark();
        ThemePreferencesStore_ShouldRoundTripTheSelectedMode();
    }

    private static void AppThemeMode_ShouldCycleThroughSystemLightDark()
    {
        TestAssert.Equal(AppThemeMode.Light, AppThemeMode.System.Cycle());
        TestAssert.Equal(AppThemeMode.Dark, AppThemeMode.Light.Cycle());
        TestAssert.Equal(AppThemeMode.System, AppThemeMode.Dark.Cycle());
        TestAssert.Equal("暗黑模式", AppThemeMode.Dark.ToDisplayName());
    }

    private static void ThemePreferencesStore_ShouldRoundTripTheSelectedMode()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"theme-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "appearance.json");
        try
        {
            var store = new ThemePreferencesStore(path);
            TestAssert.Equal(AppThemeMode.System, store.Load());

            store.Save(AppThemeMode.Dark);

            TestAssert.Equal(AppThemeMode.Dark, store.Load());
            TestAssert.Equal(1, Directory.GetFiles(directory).Length);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
