using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// 基于 WM_POINTER 的笔按键观察器（零驱动注册，纯消息读取）。
///
/// WinTab 上下文在这台机器的 Wacom 驱动上会造成系统指针输入卡死（已实测，
/// 默认关闭），因此“应用程序所定义”侧键改走另一条完全被动的通道：
/// 只观察窗口已有的 WM_POINTER，不注入或拦截消息。普通笔尖由 InkCanvas
/// 处理，PEN_FLAG_BARREL 与 SECONDBUTTON 代表同一侧键，不重复派发。
/// </summary>
public sealed class PointerButtonMonitor : IDisposable
{
    private const int WmPointerupdate = 0x0245;
    private const int WmPointerdown = 0x0246;
    private const int WmPointerup = 0x0247;
    private const int WmPointerenter = 0x0249;
    private const int WmPointerleave = 0x024A;
    private const int WmPointercapturechanged = 0x024C;
    private const uint InRange = 0x02, InContact = 0x04, Canceled = 0x8000;
    private const uint PenBarrel = 1, PressureMask = 1;
    private const uint PointerFlagSecondButton = 0x20;
    private const uint PointerFlagThirdButton = 0x40;
    private const uint PointerFlagFourthButton = 0x80;
    private const uint PointerFlagFifthButton = 0x100;
    private const uint SideButtons = PointerFlagSecondButton | PointerFlagThirdButton |
                                     PointerFlagFourthButton | PointerFlagFifthButton;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public int PointerType;
        public uint PointerId;
        public uint FrameId;
        public uint PointerFlags;
        public IntPtr SourceDevice;
        public IntPtr HwndTarget;
        public WinPoint PtPixelLocation;
        public WinPoint PtHimetricLocation;
        public WinPoint PtPixelLocationRaw;
        public WinPoint PtHimetricLocationRaw;
        public uint DwTime;
        public uint HistoryCount;
        public int InputData;
        public uint DwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerPenInfo
    {
        internal PointerInfo Pointer;
        internal uint Flags, Mask, Pressure, Rotation;
        internal int TiltX, TiltY;
    }

    [DllImport("user32.dll")]
    private static extern bool GetPointerInfo(uint pointerId, out PointerInfo pointerInfo);

    [DllImport("user32.dll")]
    private static extern bool GetPointerPenInfo(uint pointerId, out PointerPenInfo penInfo);

    [DllImport("user32.dll")]
    private static extern bool GetPointerPenInfoHistory(uint pointerId, ref uint count,
        [Out] PointerPenInfo[] history);

    private readonly Dictionary<uint, uint> _lastButtons = new();
    private PointerPenInfo[]? _history;
    private HwndSource? _hookTarget;
    private bool _stoppedLogged;
    private bool _reportedError;

    /// <summary>笔侧键状态变化（UI 线程触发），事件形状与 WinTab 通道一致。</summary>
    public event Action<WinTabButtonInput>? ButtonChanged;

    public bool IsRunning => _hookTarget is not null;

    public bool TryStart(HwndSource hwndSource)
    {
        if (_hookTarget is not null)
        {
            return true;
        }

        if (!IsPointerFeatureEnabled())
        {
            if (!_stoppedLogged)
            {
                _stoppedLogged = true;
                DebugLog.Write(
                    "[Pointer] disabled by wintab-settings.json (PointerEnabled=false); pen button observer not started.");
            }

            return false;
        }

        try
        {
            _hookTarget = hwndSource;
            _hookTarget.AddHook(WndHook);
            DebugLog.Write("[Pointer] pen button observer started (message-only, no driver context).");
            return true;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Pointer button observer start failed", exception);
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        if (_hookTarget is null)
        {
            return;
        }

        try
        {
            _hookTarget.RemoveHook(WndHook);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Pointer hook removal failed", exception);
        }

        _hookTarget = null;
        _lastButtons.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>同一开关文件、独立键：PointerEnabled=false 可单独关闭本通道（默认开启）。</summary>
    private static bool IsPointerFeatureEnabled()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkboardPdfStudio",
                "wintab-settings.json");
            if (!File.Exists(path))
            {
                return true;
            }

            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            return !(document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                      document.RootElement.TryGetProperty("PointerEnabled", out var enabled) &&
                      enabled.ValueKind == System.Text.Json.JsonValueKind.False);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Pointer settings read failed; assuming enabled", exception);
            return true;
        }
    }

    private IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is not (WmPointerupdate or WmPointerdown or WmPointerup or WmPointerenter
            or WmPointerleave or WmPointercapturechanged)) return IntPtr.Zero;

        uint id = (uint)(wParam.ToInt64() & 0xffff);
        var trace = PenSessionTrace.Current;
        var at = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (msg is WmPointerleave or WmPointercapturechanged)
            {
                UpdateButtons(id, 0);
                return IntPtr.Zero;
            }

            if (!GetPointerInfo(id, out var info))
            {
                trace?.PointerQueryFailure();
                return IntPtr.Zero;
            }
            if (info.PointerType != 3) return IntPtr.Zero; // PT_PEN
            if ((info.PointerFlags & Canceled) != 0)
            {
                UpdateButtons(id, 0);
                return IntPtr.Zero;
            }
            if (!GetPointerPenInfo(id, out var pen))
            {
                trace?.PointerQueryFailure();
                UpdateButtons(id, Buttons(info.PointerFlags, 0));
                return IntPtr.Zero;
            }

            var contact = (info.PointerFlags & InContact) != 0;
            uint entries = 1;
            bool hasHistory = false;
            // Windows returns the newest sample first, including the current sample.
            // Read it before the next message. Never send history to InkCanvas twice.
            if (trace is not null && contact && msg == WmPointerupdate && info.HistoryCount > 1)
            {
                _history ??= new PointerPenInfo[256];
                entries = (uint)_history.Length;
                hasHistory = GetPointerPenInfoHistory(id, ref entries, _history) && entries > 0;
                entries = hasHistory ? Math.Min(entries, (uint)_history.Length) : 1;
                trace.HistoryUnavailable((int)info.HistoryCount - (int)entries);
            }

            if (msg != WmPointerenter)
            {
                trace?.PointerPacket(at, msg == WmPointerdown, msg == WmPointerup, contact, (int)entries, pen.Flags);
                if (trace is not null && contact)
                {
                    for (int i = (int)entries - 1; i >= 0; i--)
                    {
                        var sample = hasHistory ? _history![i] : pen;
                        if ((sample.Pointer.PointerFlags & InContact) == 0) continue;
                        trace.PointerSample(at, sample.Pointer.PerformanceCount, Pressure(sample.Mask, sample.Pressure));
                    }
                }
            }
            UpdateButtons(id, Buttons(info.PointerFlags, pen.Flags));
        }
        catch (Exception exception)
        {
            if (!_reportedError)
            {
                _reportedError = true;
                DebugLog.WriteException("Pointer message handling failed", exception);
            }
        }
        return IntPtr.Zero;
    }

    internal static float? Pressure(uint mask, uint value)
        => (mask & PressureMask) != 0 && value <= 1024 ? value / 1024f : null;

    internal static uint Buttons(uint pointerFlags, uint penFlags)
        => (pointerFlags & (InRange | Canceled)) != InRange ? 0 :
            (pointerFlags & SideButtons) | ((penFlags & PenBarrel) != 0 ? PointerFlagSecondButton : 0);

    internal void UpdateButtons(uint id, uint current)
    {
        _lastButtons.TryGetValue(id, out var previous);
        if (previous == current) return;
        if (current == 0) _lastButtons.Remove(id);
        else _lastButtons[id] = current;
        EmitButtonTransitions(id, previous, current);
    }

    private void EmitButtonTransitions(uint pointerId, uint previous, uint current)
    {
        // FIRSTBUTTON=笔尖：由原生书写路径负责，这里永远忽略。
        const uint Tracked = PointerFlagSecondButton | PointerFlagThirdButton |
                            PointerFlagFourthButton | PointerFlagFifthButton;
        var changed = (previous ^ current) & Tracked;
        if (changed == 0)
        {
            return;
        }

        foreach (var (mask, rawName) in new[]
                 {
                     (PointerFlagSecondButton, "barrel"),
                     (PointerFlagThirdButton, "barrel 2"),
                     (PointerFlagFourthButton, "barrel 3"),
                     (PointerFlagFifthButton, "barrel 4"),
                 })
        {
            if ((changed & mask) == 0)
            {
                continue;
            }

            var pressed = (current & mask) != 0;
            var input = new WinTabButtonInput(
                PenButtonMapping.BuildWinTabButtonKey(rawName),
                rawName,
                "pointer:pen",
                pressed ? PenButtonPhase.Down : PenButtonPhase.Up,
                DateTimeOffset.UtcNow);
            ButtonChanged?.Invoke(input);
        }
    }
}
