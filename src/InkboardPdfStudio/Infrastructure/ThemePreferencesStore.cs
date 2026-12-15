using System.IO;
using System.Text.Json;

namespace InkboardPdfStudio.Infrastructure;

public sealed class ThemePreferencesStore
{
    private readonly string _filePath;

    public ThemePreferencesStore()
        : this(AppContext.GetData("Inkboard.ThemePreferencesPath") as string ?? GetDefaultPath())
    {
    }

    public ThemePreferencesStore(string filePath)
    {
        _filePath = filePath;
    }

    public AppThemeMode Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return AppThemeMode.System;
            }

            var snapshot = JsonSerializer.Deserialize<ThemePreferencesSnapshot>(File.ReadAllText(_filePath));
            return snapshot?.Mode switch
            {
                AppThemeMode.Light => AppThemeMode.Light,
                AppThemeMode.Dark => AppThemeMode.Dark,
                _ => AppThemeMode.System,
            };
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Loading theme preferences failed", exception);
            return AppThemeMode.System;
        }
    }

    public void Save(AppThemeMode mode)
    {
        try
        {
            var json = JsonSerializer.Serialize(new ThemePreferencesSnapshot(mode), new JsonSerializerOptions
            {
                WriteIndented = true,
            });
            AtomicFileWriter.WriteAllText(_filePath, json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Saving theme preferences failed", exception);
        }
    }

    private static string GetDefaultPath()
    {
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "theme-preferences.json");
    }

    private sealed record ThemePreferencesSnapshot(AppThemeMode Mode);
}
