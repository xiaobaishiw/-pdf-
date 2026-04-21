using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Models;
using Microsoft.Win32;
using WpfApplication = System.Windows.Application;
using MediaColor = System.Windows.Media.Color;

namespace InkboardPdfStudio.Services;

public sealed class AppThemeService : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly Lazy<AppThemeService> LazyInstance = new(() => new AppThemeService());
    private static readonly string PreferencesDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkboardPdfStudio");
    private static readonly string PreferencesPath = Path.Combine(PreferencesDirectory, "theme-preferences.json");

    private readonly DispatcherTimer _scheduleTimer;
    private AppThemePreferenceData _preferences = new();
    private bool _isInitialized;
    private bool _isDarkThemeActive;

    private AppThemeService()
    {
        _scheduleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _scheduleTimer.Tick += ScheduleTimer_OnTick;
    }

    public static AppThemeService Instance => LazyInstance.Value;

    public event EventHandler? ThemeChanged;

    public AppThemeMode Mode
    {
        get
        {
            EnsureInitialized();
            return _preferences.Mode;
        }
    }

    public int DarkStartMinutes
    {
        get
        {
            EnsureInitialized();
            return _preferences.DarkStartMinutes;
        }
    }

    public int LightStartMinutes
    {
        get
        {
            EnsureInitialized();
            return _preferences.LightStartMinutes;
        }
    }

    public bool IsDarkThemeActive
    {
        get
        {
            EnsureInitialized();
            return _isDarkThemeActive;
        }
    }

    public string EffectiveThemeToken => IsDarkThemeActive ? "dark" : "light";

    public ThemePalette CurrentPalette => IsDarkThemeActive ? ThemePalette.Dark : ThemePalette.Light;

    public void Initialize()
    {
        if (_isInitialized)
        {
            return;
        }

        _preferences = LoadPreferences();
        _isInitialized = true;

        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        _scheduleTimer.Start();
        RefreshTheme(notifyIfSameVariant: false);
    }

    public bool SetMode(AppThemeMode mode)
    {
        EnsureInitialized();
        if (_preferences.Mode == mode)
        {
            return false;
        }

        _preferences.Mode = mode;
        SavePreferences();
        RefreshTheme(notifyIfSameVariant: true);
        return true;
    }

    public bool SetDarkStartMinutes(int minutes)
    {
        EnsureInitialized();
        var normalized = NormalizeMinutes(minutes);
        if (_preferences.DarkStartMinutes == normalized)
        {
            return false;
        }

        _preferences.DarkStartMinutes = normalized;
        SavePreferences();
        RefreshTheme(notifyIfSameVariant: true);
        return true;
    }

    public bool SetLightStartMinutes(int minutes)
    {
        EnsureInitialized();
        var normalized = NormalizeMinutes(minutes);
        if (_preferences.LightStartMinutes == normalized)
        {
            return false;
        }

        _preferences.LightStartMinutes = normalized;
        SavePreferences();
        RefreshTheme(notifyIfSameVariant: true);
        return true;
    }

    public void Dispose()
    {
        if (!_isInitialized)
        {
            return;
        }

        SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
        _scheduleTimer.Stop();
    }

    private void EnsureInitialized()
    {
        if (!_isInitialized)
        {
            Initialize();
        }
    }

    private void ScheduleTimer_OnTick(object? sender, EventArgs e)
    {
        if (_preferences.Mode == AppThemeMode.Scheduled)
        {
            RefreshTheme(notifyIfSameVariant: false);
        }
    }

    private void SystemEvents_UserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (_preferences.Mode != AppThemeMode.FollowSystem)
        {
            return;
        }

        if (WpfApplication.Current?.Dispatcher is not Dispatcher dispatcher)
        {
            RefreshTheme(notifyIfSameVariant: false);
            return;
        }

        _ = dispatcher.BeginInvoke(() => RefreshTheme(notifyIfSameVariant: false));
    }

    private void RefreshTheme(bool notifyIfSameVariant)
    {
        var nextIsDark = ResolveIsDarkTheme();
        var themeChanged = nextIsDark != _isDarkThemeActive;
        _isDarkThemeActive = nextIsDark;
        ApplyPaletteToApplication(CurrentPalette);

        if (themeChanged || notifyIfSameVariant)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool ResolveIsDarkTheme()
    {
        return _preferences.Mode switch
        {
            AppThemeMode.Light => false,
            AppThemeMode.Dark => true,
            AppThemeMode.FollowSystem => !IsSystemLightThemeEnabled(),
            AppThemeMode.Scheduled => IsWithinDarkWindow(DateTime.Now),
            _ => false
        };
    }

    private bool IsWithinDarkWindow(DateTime now)
    {
        var darkStart = NormalizeMinutes(_preferences.DarkStartMinutes);
        var lightStart = NormalizeMinutes(_preferences.LightStartMinutes);
        var nowMinutes = (now.Hour * 60) + now.Minute;

        if (darkStart == lightStart)
        {
            return false;
        }

        if (darkStart < lightStart)
        {
            return nowMinutes >= darkStart && nowMinutes < lightStart;
        }

        return nowMinutes >= darkStart || nowMinutes < lightStart;
    }

    private static bool IsSystemLightThemeEnabled()
    {
        try
        {
            using var personalizeKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var rawValue = personalizeKey?.GetValue("AppsUseLightTheme");
            if (rawValue is int intValue)
            {
                return intValue != 0;
            }
        }
        catch
        {
        }

        return true;
    }

    private static int NormalizeMinutes(int minutes)
    {
        var normalized = minutes % (24 * 60);
        if (normalized < 0)
        {
            normalized += 24 * 60;
        }

        return normalized;
    }

    private static AppThemePreferenceData LoadPreferences()
    {
        try
        {
            if (!File.Exists(PreferencesPath))
            {
                return new AppThemePreferenceData();
            }

            var json = File.ReadAllText(PreferencesPath);
            return JsonSerializer.Deserialize<AppThemePreferenceData>(json, SerializerOptions) ?? new AppThemePreferenceData();
        }
        catch
        {
            return new AppThemePreferenceData();
        }
    }

    private static void SavePreferences(AppThemePreferenceData preferences)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var json = JsonSerializer.Serialize(preferences, SerializerOptions);
        File.WriteAllText(PreferencesPath, json);
    }

    private void SavePreferences()
    {
        SavePreferences(_preferences);
    }

    private static void ApplyPaletteToApplication(ThemePalette palette)
    {
        if (WpfApplication.Current?.Resources is not ResourceDictionary resources)
        {
            return;
        }

        SetBrush(resources, "AppBackgroundBrush", palette.AppBackgroundColor);
        SetBrush(resources, "PanelBackgroundBrush", palette.PanelBackgroundColor);
        SetBrush(resources, "PanelAltBackgroundBrush", palette.PanelAltBackgroundColor);
        SetBrush(resources, "PanelSubtleBackgroundBrush", palette.PanelSubtleBackgroundColor);
        SetBrush(resources, "AccentBrush", palette.AccentColor);
        SetBrush(resources, "AccentSoftBrush", palette.AccentSoftColor);
        SetBrush(resources, "TextPrimaryBrush", palette.TextPrimaryColor);
        SetBrush(resources, "TextMutedBrush", palette.TextMutedColor);
        SetBrush(resources, "WorkspaceSurfaceBrush", palette.WorkspaceSurfaceColor);
        SetBrush(resources, "FloatingPanelBrush", palette.FloatingPanelColor);
        SetBrush(resources, "FloatingPanelAltBrush", palette.FloatingPanelAltColor);
        SetBrush(resources, "GlassPanelBrush", palette.GlassPanelColor);
        SetBrush(resources, "ToastBackgroundBrush", palette.ToastColor);
        SetBrush(resources, "FocusPanelBrush", palette.FocusPanelColor);
        SetBrush(resources, "FocusDetailPanelBrush", palette.FocusDetailPanelColor);
        SetBrush(resources, "ToolSettingsPanelBrush", palette.ToolSettingsPanelColor);
        SetBrush(resources, "InfoChipBrush", palette.InfoChipColor);
        SetBrush(resources, "GripBrush", palette.GripColor);
        SetBrush(resources, "PenIndicatorOuterBrush", palette.PenIndicatorOuterColor);
        SetBrush(resources, "PenIndicatorStrokeBrush", palette.AccentColor);
        SetBrush(resources, "PenIndicatorDotBrush", palette.AccentColor);
        SetBrush(resources, "WorkspaceChromePdfBrush", palette.WorkspaceChromePdfColor);
        SetBrush(resources, "WorkspaceChromeBoardBrush", palette.WorkspaceChromeBoardColor);
        SetBrush(resources, "EditingSurfacePdfBrush", palette.EditingSurfacePdfColor);
        SetBrush(resources, "EditingSurfaceBoardBrush", palette.EditingSurfaceBoardColor);
        SetBrush(resources, "EditingSurfacePdfBorderBrush", palette.EditingSurfacePdfBorderColor);
        SetBrush(resources, "EditingSurfaceBoardBorderBrush", palette.EditingSurfaceBoardBorderColor);
        SetBrush(resources, "ToolButtonBackgroundBrush", palette.ToolButtonBackgroundColor);
        SetBrush(resources, "ToolButtonForegroundBrush", palette.ToolButtonForegroundColor);
        SetBrush(resources, "ToolButtonSelectedForegroundBrush", palette.ToolButtonSelectedForegroundColor);
    }

    private static void SetBrush(ResourceDictionary resources, string key, MediaColor color)
    {
        resources[key] = new SolidColorBrush(color);
    }
}
