using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace InkboardPdfStudio.Infrastructure;

public sealed record WindowPlacementSnapshot(double Left, double Top, double Width, double Height, WindowState State);

public static class WindowPlacementCalculator
{
    private const double StartupAreaCoverage = 0.70;

    public static WindowPlacementSnapshot CreateDefault(Rect workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return new WindowPlacementSnapshot(0, 0, 1440, 900, WindowState.Normal);
        }

        var scale = Math.Sqrt(StartupAreaCoverage);
        var width = Math.Round(workArea.Width * scale);
        var height = Math.Round(workArea.Height * scale);

        return CenterWithin(workArea, width, height, WindowState.Normal);
    }

    public static WindowPlacementSnapshot Normalize(WindowPlacementSnapshot placement, Rect workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return placement;
        }

        var bounds = ClampToWorkArea(placement.Left, placement.Top, placement.Width, placement.Height, workArea);
        return placement.State == WindowState.Maximized
            ? bounds with { State = WindowState.Maximized }
            : bounds;
    }

    public static WindowPlacementSnapshot Capture(Window window)
    {
        var bounds = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.Width, window.Height)
            : window.RestoreBounds;

        return new WindowPlacementSnapshot(bounds.Left, bounds.Top, bounds.Width, bounds.Height, window.WindowState);
    }

    private static WindowPlacementSnapshot ClampToWorkArea(double left, double top, double width, double height, Rect workArea)
    {
        width = SanitizeSize(width, workArea.Width);
        height = SanitizeSize(height, workArea.Height);

        var maxLeft = workArea.Right - width;
        var maxTop = workArea.Bottom - height;

        left = Math.Max(workArea.Left, Math.Min(left, maxLeft));
        top = Math.Max(workArea.Top, Math.Min(top, maxTop));

        return new WindowPlacementSnapshot(left, top, width, height, WindowState.Normal);
    }

    private static WindowPlacementSnapshot CenterWithin(Rect workArea, double width, double height, WindowState state)
    {
        width = SanitizeSize(width, workArea.Width);
        height = SanitizeSize(height, workArea.Height);

        var left = workArea.Left + ((workArea.Width - width) / 2.0);
        var top = workArea.Top + ((workArea.Height - height) / 2.0);
        return new WindowPlacementSnapshot(left, top, width, height, state);
    }

    private static double SanitizeSize(double size, double workAreaSize)
    {
        if (double.IsNaN(size) || double.IsInfinity(size) || size <= 0)
        {
            return workAreaSize;
        }

        return Math.Min(size, workAreaSize);
    }
}

public sealed class WindowPlacementStore
{
    private readonly string _filePath;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public WindowPlacementStore()
        : this(GetDefaultPath())
    {
    }

    public WindowPlacementStore(string filePath)
    {
        _filePath = filePath;
    }

    public WindowPlacementSnapshot? Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return null;
            }

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<WindowPlacementSnapshot>(json, JsonOptions);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Window placement load failed", exception);
            return null;
        }
    }

    public void Save(WindowPlacementSnapshot placement)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(placement, JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Window placement save failed", exception);
        }
    }

    private static string GetDefaultPath()
    {
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDirectory, "InkboardPdfStudio", "window-placement.json");
    }
}

internal static class WindowPlacementMonitor
{
    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public RectStruct Monitor;
        public RectStruct WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public static Rect GetCurrentWorkArea(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return SystemParameters.WorkArea;
            }

            var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
            {
                return SystemParameters.WorkArea;
            }

            var info = new MonitorInfo
            {
                Size = Marshal.SizeOf<MonitorInfo>(),
            };

            if (!GetMonitorInfo(monitor, ref info))
            {
                return SystemParameters.WorkArea;
            }

            var dpi = VisualTreeHelper.GetDpi(window);
            var left = info.WorkArea.Left / dpi.DpiScaleX;
            var top = info.WorkArea.Top / dpi.DpiScaleY;
            var width = (info.WorkArea.Right - info.WorkArea.Left) / dpi.DpiScaleX;
            var height = (info.WorkArea.Bottom - info.WorkArea.Top) / dpi.DpiScaleY;
            return new Rect(left, top, width, height);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Window work area detection failed", exception);
            return SystemParameters.WorkArea;
        }
    }
}
