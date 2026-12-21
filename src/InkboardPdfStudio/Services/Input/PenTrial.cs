using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Services.Input;

/// <summary>Launch the actual editor on a disposable blank PDF without restoring
/// a user's session. Normal launches do not create files or enable tracing here.</summary>
internal static class PenTrial
{
    private static string? _profile;
    private static string? _report;
    private static DispatcherTimer? _timer;

    internal static void Configure(string? isolatedRoot = null)
    {
        var local = isolatedRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio");
        _profile = Path.Combine(local, "PenTrial", $"{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}");
        Directory.CreateDirectory(_profile);
        var toolSettings = Path.Combine(_profile, "tools.json");
        var source = Path.Combine(local, "tool-settings.json");
        try
        {
            if (File.Exists(source)) File.Copy(source, toolSettings, false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            DebugLog.Write("Pen trial uses default tools because settings could not be copied.");
        }
        Environment.SetEnvironmentVariable("INKBOARD_TOOL_SETTINGS_PATH", toolSettings);
        AppContext.SetData("Inkboard.RecentDocumentsPath", Path.Combine(_profile,"recent.json"));
        AppContext.SetData("Inkboard.ThemePreferencesPath", Path.Combine(_profile,"theme.json"));
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(_profile,"ocr"));
        AppContext.SetData("Inkboard.VersionsPath", Path.Combine(_profile,"versions"));
    }

    internal static void Open(Application app, Action<MainWindow>? prepareWindow = null)
    {
        var path = _profile ?? throw new InvalidOperationException("Missing pen trial directory.");
        var library = new DocumentLibraryService(Path.Combine(path,"library"), Path.Combine(path,"library.json"));
        var home = new HomeViewModel(libraryService: library);
        var editor = new EditorViewModel();
        var shell = new MainWindowViewModel(home, editor,
            sessionStore: new DocumentSessionStore(Path.Combine(path,"session.json")));
        var window = new MainWindow(shell, new WindowPlacementStore(Path.Combine(path,"window.json")));
        app.MainWindow = window;
        prepareWindow?.Invoke(window);
        var name = Path.Combine(library.RootPath, "远程笔实测.pdf");
        new PdfDocumentCreationService().Create(name, new(842, 595, "#FFFFFF", 0));
        window.Show();
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(async () =>
        {
            try
            {
                await shell.OpenExternalFilesAsync([name]);
                if (shell.ActiveTab?.Editor is not { HasDocument: true } opened)
                    throw new InvalidOperationException("测试页未能打开。");
                if (RemotePenMode.Enabled && PreviousTrialWidths(path) is { } widths)
                    opened.ImportThicknessPresets(widths);
                opened.SelectTool(EditorToolKind.Pen);
                Start();
            }
            catch (Exception error)
            {
                DebugLog.WriteException("Pen trial startup", error);
                MessageBox.Show(window, error.Message, "无法开始测量", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }));
    }

    // Each trial gets a new disposable PDF and settings file. Bring forward
    // only the width slots, never a prior trial's shortcuts, colours or session.
    internal static Dictionary<string, ToolSettingsEntry>? PreviousTrialWidths(string current)
    {
        try
        {
            var parent = Path.GetDirectoryName(current)!;
            var prior = Directory.EnumerateDirectories(parent, "20??????-??????-*")
                .Where(dir => !string.Equals(dir, current, StringComparison.OrdinalIgnoreCase))
                .OrderDescending(StringComparer.Ordinal)
                .Select(dir => Path.Combine(dir, "tools.json")).Where(File.Exists);
            foreach (var file in prior.Take(12))
            {
                try
                {
                    var entries = JsonSerializer.Deserialize<ToolSettingsSnapshot>(File.ReadAllText(file))?.ToolSettings;
                    if (entries?.Values.Any(e => e?.ThicknessPresets is { Length: 4 }) == true) return entries;
                }
                catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return null;
    }

    internal static bool HasResult => _report is not null;
    internal static bool Recording => PenSessionTrace.Current is not null;
    internal static event Action? Changed;

    internal static void Reset()
    {
        _timer?.Stop();
        _timer = null;
        PenSessionTrace.Current?.Dispose();
        _report = null;
        Changed?.Invoke();
    }

    internal static void Start()
    {
        _timer?.Stop();
        _report = null;
        PenSessionTrace.Start();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(RemotePenMode.VoidLinkKeys ? 20 : 3) };
        _timer.Tick += (_, _) => Finish();
        _timer.Start();
        Changed?.Invoke();
    }

    internal static void Finish()
    {
        _timer?.Stop();
        _timer = null;
        if (PenSessionTrace.Current is not { } trace) return;
        trace.Dispose();
        _report = $"Inkboard · {RemotePenMode.Label} · {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" + trace.Report();
        if (_profile is not null)
        {
            var file = Path.Combine(_profile, $"笔迹诊断-{DateTime.Now:HHmmssfff}.txt");
            try
            {
                File.WriteAllText(file, _report);
                _report += $"\n本机报告已保存到 {file}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _report += "\n文件未能写入，可在这里选中并复制。";
            }
        }
        Changed?.Invoke();
    }

    internal static void ShowReport(Window? owner)
    {
        Finish();
        if (_report is null) return;
        var box = new TextBox
        {
            Text = _report, IsReadOnly = true, FontSize = 14, Padding = new Thickness(18),
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var report = new Window
        {
            Title = "本机笔迹诊断 · 可选中复制", Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Width = Math.Min(800, SystemParameters.WorkArea.Width * 0.9),
            Height = Math.Min(740, SystemParameters.WorkArea.Height * 0.9), Content = box
        };
        report.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) report.Close(); };
        report.ShowDialog();
    }
}
