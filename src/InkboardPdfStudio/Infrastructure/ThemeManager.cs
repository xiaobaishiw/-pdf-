using Microsoft.Win32;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace InkboardPdfStudio.Infrastructure;

public sealed class ThemeManager : INotifyPropertyChanged, IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private readonly ThemePreferencesStore _preferencesStore;
    private AppThemeMode _mode = AppThemeMode.System;
    private bool _isDark;
    private bool _initialized;

    public ThemeManager()
        : this(new ThemePreferencesStore())
    {
    }

    public ThemeManager(ThemePreferencesStore preferencesStore)
    {
        _preferencesStore = preferencesStore;
    }

    public static ThemeManager Shared { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? ThemeChanged;

    public AppThemeMode Mode
    {
        get => _mode;
        private set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            RaisePropertyChanged(nameof(Mode));
            RaisePropertyChanged(nameof(ModeLabel));
            RaisePropertyChanged(nameof(ToggleGlyph));
        }
    }

    public bool IsDark
    {
        get => _isDark;
        private set
        {
            if (_isDark == value)
            {
                return;
            }

            _isDark = value;
            RaisePropertyChanged(nameof(IsDark));
            RaisePropertyChanged(nameof(ToggleGlyph));
        }
    }

    public string ModeLabel => Mode.ToDisplayName();
    public string ToggleGlyph => IsDark ? "☾" : "☀";

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        Mode = _preferencesStore.Load();
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void SetMode(AppThemeMode mode)
    {
        if (Mode == mode && _initialized)
        {
            ApplyTheme();
            return;
        }

        Mode = mode;
        _preferencesStore.Save(mode);
        ApplyTheme();
    }

    public void CycleMode()
        => SetMode(Mode.Cycle());

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    public void ApplyWindowTheme(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var useDarkMode = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref useDarkMode, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, DwmUseImmersiveDarkModeLegacy, ref useDarkMode, sizeof(int));
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Applying native window theme failed", exception);
        }
    }

    public static bool ReadSystemUsesDarkTheme()
    {
        try
        {
            using var personalizeKey = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            return personalizeKey?.GetValue(AppsUseLightThemeValue) is int value && value == 0;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Reading Windows theme preference failed", exception);
            return false;
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (Mode != AppThemeMode.System || Application.Current is not { } application)
        {
            return;
        }

        application.Dispatcher.BeginInvoke(new Action(ApplyTheme));
    }

    private void ApplyTheme()
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        var nextIsDark = Mode == AppThemeMode.Dark ||
                         (Mode == AppThemeMode.System && ReadSystemUsesDarkTheme());
        var dictionaries = application.Resources.MergedDictionaries;
        var themeIndex = -1;
        for (var index = 0; index < dictionaries.Count; index++)
        {
            var source = dictionaries[index].Source?.OriginalString;
            if (source?.Contains("ColorTokens.xaml", StringComparison.OrdinalIgnoreCase) == true)
            {
                themeIndex = index;
                break;
            }
        }

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(nextIsDark
                ? "/InkboardPdfStudio;component/Themes/DarkColorTokens.xaml"
                : "/InkboardPdfStudio;component/Themes/LightColorTokens.xaml", UriKind.Relative),
        };

        if (themeIndex >= 0)
        {
            dictionaries[themeIndex] = dictionary;
        }
        else
        {
            dictionaries.Insert(0, dictionary);
        }

        IsDark = nextIsDark;
        foreach (Window window in application.Windows)
        {
            ApplyWindowTheme(window);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaisePropertyChanged(string propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeLegacy = 19;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int value,
        int valueSize);
}
