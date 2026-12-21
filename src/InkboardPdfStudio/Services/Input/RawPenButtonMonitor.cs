using System.Runtime.InteropServices;
using System.Windows.Interop;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// 被动 Raw HID 笔按键观察器（WM_INPUT，零驱动上下文、零输入钩子）。
///
/// 本机实测：WPF/WISP 层只暴露 Tip Switch，WM_POINTER 按钮位恒为 0，
/// 而 WinTab 上下文（含独立侧车进程）会冻结系统笔输入。HID 层是侧键
/// 尚未被验证过的最后一条被动通道：RawInput 只复制指针栈已经在消费的
/// HID 报文，不注册驱动、不装钩子、不排队，不可能造成输入冻结。
///
/// 按键位按 HID Button 用法号映射（1=笔尖跳过、2=barrel、3=barrel 2 …）；
/// 事件形状与 WinTab 通道一致，汇入同一条解析/分发链并由事件门跨源去重。
/// 开关：wintab-settings.json 的 RawInputEnabled（缺失/非 false=开启）。
/// </summary>
public sealed class RawPenButtonMonitor : IDisposable
{
    private const int WmInput = 0x00FF;
    private const uint RimTypeHid = 2;
    private const uint RidInput = 0x10000003;
    private const uint RidiPreparsedData = 0x20000005;
    private const uint RidevInputSink = 0x00000100;

    private const ushort UsagePageDigitizer = 0x0D;
    private const ushort UsageDigitizer = 0x01;
    private const ushort UsagePen = 0x02;
    private const ushort UsagePageButton = 0x09;

    private const int HidpInput = 0;
    private const int HidpStatusSuccess = 0x00110000;

    private const int MaxButtonsPerReport = 32;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr Param;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        RawInputDevice[] devices,
        uint deviceCount,
        uint deviceSize);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(
        IntPtr rawInput,
        uint command,
        IntPtr data,
        ref uint size,
        uint headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(
        IntPtr device,
        uint command,
        IntPtr data,
        ref uint size);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(
        int reportType,
        ushort usagePage,
        ushort linkCollection,
        [Out] ushort[] usageList,
        ref uint usageLength,
        IntPtr preparsedData,
        IntPtr report,
        uint reportLength);

    private readonly Dictionary<IntPtr, uint> _lastButtons = new();
    private readonly ushort[] _usages = new ushort[MaxButtonsPerReport];
    private readonly Dictionary<IntPtr, IntPtr> _preparsed = new();
    private HwndSource? _hookTarget;
    private bool _stoppedLogged;

    /// <summary>笔侧键状态变化（UI 线程触发），事件形状与 WinTab 通道一致。</summary>
    public event Action<WinTabButtonInput>? ButtonChanged;

    public bool IsRunning => _hookTarget is not null;

    public void TryStart(HwndSource hwndSource)
    {
        if (_hookTarget is not null)
        {
            return;
        }

        if (!IsFeatureEnabled())
        {
            if (!_stoppedLogged)
            {
                _stoppedLogged = true;
                DebugLog.Write(
                    "[RawHID] disabled by wintab-settings.json (RawInputEnabled=false); pen button observer not started.");
            }

            return;
        }

        try
        {
            var devices = new[]
            {
                new RawInputDevice { UsagePage = UsagePageDigitizer, Usage = UsageDigitizer, Flags = RidevInputSink, Target = hwndSource.Handle },
                new RawInputDevice { UsagePage = UsagePageDigitizer, Usage = UsagePen, Flags = RidevInputSink, Target = hwndSource.Handle },
            };
            if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RawInputDevice>()))
            {
                DebugLog.Write("[RawHID] RegisterRawInputDevices failed; pen button observer not started.");
                return;
            }

            _hookTarget = hwndSource;
            _hookTarget.AddHook(WndHook);
            DebugLog.Write("[RawHID] pen button observer started (passive WM_INPUT; no driver context).");
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Raw HID pen button observer start failed", exception);
            Stop();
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
            DebugLog.WriteException("Raw HID hook removal failed", exception);
        }

        _hookTarget = null;
        foreach (var ptr in _preparsed.Values)
        {
            Marshal.FreeHGlobal(ptr);
        }

        _preparsed.Clear();
        _lastButtons.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>HID Button 用法号 → 按键名（与 WinTab/Pointer 通道同名同义）；1=笔尖返回 null。</summary>
    public static string? GetButtonName(ushort usage)
        => usage switch
        {
            1 => null,
            2 => "barrel",
            >= 3 and <= 8 => $"barrel {usage - 1}",
            _ => null,
        };

    /// <summary>开关：缺失/空白/损坏/未写键=开启；显式 RawInputEnabled:false 才停用。</summary>
    public static bool IsEnabledFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("RawInputEnabled", out var enabled))
            {
                return true;
            }

            return enabled.ValueKind != System.Text.Json.JsonValueKind.False;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool IsFeatureEnabled()
    {
        try
        {
            var path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkboardPdfStudio",
                "wintab-settings.json");
            return !System.IO.File.Exists(path) || IsEnabledFromJson(System.IO.File.ReadAllText(path));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Raw HID settings read failed; assuming enabled", exception);
            return true;
        }
    }

    private IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 只观察，不标记 handled：WM_INPUT 原样继续给系统/其它消费者。
        if (msg != WmInput)
        {
            return IntPtr.Zero;
        }

        try
        {
            ProcessRawInput(lParam);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Raw HID message handling failed", exception);
        }

        return IntPtr.Zero;
    }

    private void ProcessRawInput(IntPtr rawInput)
    {
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        var size = 0u;
        GetRawInputData(rawInput, RidInput, IntPtr.Zero, ref size, headerSize);
        if (size < headerSize + 8 || size > headerSize + 8 + 4096 * 64) return;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var bytes = GetRawInputData(rawInput, RidInput, buffer, ref size, headerSize);
            if (bytes == uint.MaxValue || bytes < headerSize + 8 || bytes > size) return;

            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            if (header.Type != RimTypeHid)
            {
                return;
            }

            var offset = (int)headerSize;
            var reportSize = (uint)Marshal.ReadInt32(buffer, offset);
            var reportCount = (uint)Marshal.ReadInt32(buffer, offset + 4);
            if (reportSize is 0 or > 4096 || reportCount is 0 or > 64 ||
                reportSize * reportCount > bytes - headerSize - 8)
            {
                return;
            }

            var preparsed = GetPreparsedData(header.Device);
            if (preparsed == IntPtr.Zero)
            {
                return;
            }

            var reportPtr = IntPtr.Add(buffer, offset + 8);
            for (uint index = 0; index < reportCount; index++)
            {
                ProcessReport(
                    header.Device,
                    preparsed,
                    IntPtr.Add(reportPtr, (int)(index * reportSize)),
                    reportSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ProcessReport(IntPtr device, IntPtr preparsed, IntPtr report, uint reportSize)
    {
        var usageLength = (uint)_usages.Length;
        if (HidP_GetUsages(
                HidpInput,
                UsagePageButton,
                0,
                _usages,
                ref usageLength,
                preparsed,
                report,
                reportSize) != HidpStatusSuccess)
        {
            return;
        }

        UpdateUsages(device, _usages.AsSpan(0, (int)Math.Min(usageLength, (uint)_usages.Length)));
    }

    // Only Button-page usages 2..8 have actions. Build the mask before calling
    // any callback, so another input message may safely reuse the scratch array.
    internal void UpdateUsages(IntPtr device, ReadOnlySpan<ushort> usages)
    {
        uint pressed = 0;
        foreach (var usage in usages)
            if (usage is >= 2 and <= 8) pressed |= 1u << usage;
        _lastButtons.TryGetValue(device, out var previous);
        if (previous == pressed) return;
        if (pressed == 0) _lastButtons.Remove(device);
        else _lastButtons[device] = pressed;
        uint changed = previous ^ pressed;
        for (ushort usage = 2; usage <= 8; usage++)
            if ((changed & previous & (1u << usage)) != 0) Emit(device, usage, pressed: false);
        for (ushort usage = 2; usage <= 8; usage++)
            if ((changed & pressed & (1u << usage)) != 0) Emit(device, usage, pressed: true);
    }

    private void Emit(IntPtr device, ushort usage, bool pressed)
    {
        var rawName = GetButtonName(usage);
        if (rawName is null)
        {
            // 1=笔尖位由原生书写路径负责；无名按键不上报。
            return;
        }

        var input = new WinTabButtonInput(
            PenButtonMapping.BuildWinTabButtonKey(rawName),
            rawName,
            $"raw:{device.ToInt64()}",
            pressed ? PenButtonPhase.Down : PenButtonPhase.Up,
            DateTimeOffset.UtcNow);
        ButtonChanged?.Invoke(input);
    }

    private IntPtr GetPreparsedData(IntPtr device)
    {
        if (_preparsed.TryGetValue(device, out var cached))
        {
            return cached;
        }

        var size = 0u;
        GetRawInputDeviceInfo(device, RidiPreparsedData, IntPtr.Zero, ref size);
        if (size == 0)
        {
            return IntPtr.Zero;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(device, RidiPreparsedData, buffer, ref size) == uint.MaxValue)
        {
            Marshal.FreeHGlobal(buffer);
            return IntPtr.Zero;
        }

        _preparsed[device] = buffer;
        return buffer;
    }
}
