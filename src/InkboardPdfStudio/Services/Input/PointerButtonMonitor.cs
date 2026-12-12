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
/// 只读取**本窗口本来就会收到**的 WM_POINTER 消息，经 GetPointerInfo 取回
/// 笔的按键标志位——不打开任何驱动上下文、不轮询、不注册原始输入，
/// 对系统输入的影响为零。按键位含义按 WinUser.h：
/// FIRSTBUTTON(0x10)=笔尖（忽略，原生书写负责）、SECONDBUTTON(0x20)=侧键1、
/// THIRDBUTTON(0x40)=侧键2。事件汇入与 StylusButton/WinTab 相同的分发链，
/// 由事件门做跨源去重。
/// </summary>
public sealed class PointerButtonMonitor : IDisposable
{
    private const int WmPointerupdate = 0x0245;
    private const int WmPointerdown = 0x0246;
    private const int WmPointerup = 0x0247;
    private const int WmPointerenter = 0x0249;

    private const int PtPen = 3;

    private const uint PointerFlagInRange = 0x00000002;
    private const uint PointerFlagFirstButton = 0x00000010;
    private const uint PointerFlagSecondButton = 0x00000020;
    private const uint PointerFlagThirdButton = 0x00000040;
    private const uint PointerFlagFourthButton = 0x00000080;
    private const uint PointerFlagFifthButton = 0x00000100;

    private const int ArrivalLogLimit = 40;
    private const int QueryFailLogLimit = 10;
    private const int ButtonsLogLimit = 16;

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

    [DllImport("user32.dll")]
    private static extern bool GetPointerInfo(uint pointerId, out PointerInfo pointerInfo);

    private readonly Dictionary<uint, uint> _lastButtons = new();
    private HwndSource? _hookTarget;
    private bool _stoppedLogged;
    private int _arrivalsLogged;
    private int _queryFailsLogged;
    private int _buttonsLogged;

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
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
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
        // 只观察，不标记 handled：指针消息继续交给 WPF/系统原样处理。
        if (msg is not (WmPointerupdate or WmPointerdown or WmPointerup or WmPointerenter))
        {
            return IntPtr.Zero;
        }

        try
        {
            // GET_POINTERID_WPARAM：指针 ID 位于 wParam 低字。
            var pointerId = (uint)((ulong)wParam.ToInt64() & 0xFFFF);
            // 先记“到达”再查询：区分“窗口没收到消息”和“GetPointerInfo 查询失败”两类问题。
            if (_arrivalsLogged < ArrivalLogLimit)
            {
                _arrivalsLogged++;
                DebugLog.Write(
                    $"[Pointer] arrival msg=0x{msg:X} id={pointerId} (arrival #{_arrivalsLogged}/{ArrivalLogLimit})");
            }

            if (!GetPointerInfo(pointerId, out var info))
            {
                if (_queryFailsLogged < QueryFailLogLimit)
                {
                    _queryFailsLogged++;
                    DebugLog.Write(
                        $"[Pointer] GetPointerInfo FAILED msg=0x{msg:X} id={pointerId} (fail #{_queryFailsLogged}/{QueryFailLogLimit})");
                }

                return IntPtr.Zero;
            }

            if (info.PointerType != PtPen)
            {
                return IntPtr.Zero;
            }

            var flags = info.PointerFlags;
            if ((flags & PointerFlagInRange) == 0)
            {
                _lastButtons.Remove(pointerId);
                return IntPtr.Zero;
            }

            var buttons = flags & (PointerFlagFirstButton | PointerFlagSecondButton | PointerFlagThirdButton |
                                  PointerFlagFourthButton | PointerFlagFifthButton);
            if (_buttonsLogged < ButtonsLogLimit)
            {
                _buttonsLogged++;
                DebugLog.Write(
                    $"[Pointer] flags msg=0x{msg:X} id={pointerId} flags=0x{flags:X8} buttons=0x{buttons:X8} (flags #{_buttonsLogged}/{ButtonsLogLimit})");
            }

            if (!_lastButtons.TryGetValue(pointerId, out var previous))
            {
                // 首见登记基线；若按键已按下（在窗口外按下后移入），
                // 必须立即上报一次按下沿，否则这次按键会被整段吞掉、侧键永远识别不到。
                _lastButtons[pointerId] = buttons;
                if (buttons != 0)
                {
                    EmitButtonTransitions(pointerId, 0, buttons);
                }

                return IntPtr.Zero;
            }

            _lastButtons[pointerId] = buttons;
            if (previous == buttons)
            {
                return IntPtr.Zero;
            }

            EmitButtonTransitions(pointerId, previous, buttons);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Pointer message handling failed", exception);
        }

        return IntPtr.Zero;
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
            DebugLog.Write(
                $"[Pointer] id={pointerId} buttons=0x{previous:X8}->0x{current:X8} " +
                $"name='{rawName}' phase={input.Phase} key={input.Key}");
            ButtonChanged?.Invoke(input);
        }
    }
}
