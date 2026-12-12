using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows.Threading;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Input;

/// <summary>WinTab 侧键数据（由独立侧车进程经命名管道上报）。</summary>
public sealed record WinTabButtonInput(
    string Key,
    string RawName,
    string DeviceId,
    PenButtonPhase Phase,
    DateTimeOffset Timestamp);

/// <summary>
/// WinTab 侧键通道的主程序端（只收管道，不碰 WinTab）。
///
/// 实测定论：WPF 进程内同时持有“WPF 笔栈 + WinTab 上下文”时，本机的 Wacom
/// 驱动会卡死系统指针输入（轮询与消息两种实现均复现，触控板与笔一起失灵，
/// 关闭应用立即恢复）。而 WinTab 客户端存在于【另一个】进程是与系统输入共存的
/// 标准形态。因此 pkButtons 由独立的 InkboardWinTabSidecar.exe 读取，经命名管道
/// 上报，本进程（WPF）永不打开任何 WinTab 上下文。
///
/// 开关是 %LOCALAPPDATA%\InkboardPdfStudio\wintab-settings.json 的 Enabled，
/// 默认关闭（实测本机驱动下 WinTab 上下文冻结系统笔输入，独立侧车进程同样触发）。
/// 显式 Enabled:true 才启用。WPF 主进程本身永远不打开任何 WinTab 上下文；
/// 主程序退出时会连带结束侧车进程。
/// </summary>
public sealed class WinTabButtonMonitor : IDisposable
{
    private const string PipeName = "InkboardPdfStudio.PenButtons";

    private readonly object _sync = new();
    private NamedPipeServerStream? _server;
    private CancellationTokenSource? _cancellation;
    private Process? _sidecar;
    private bool _started;
    private bool _disabledLogged;
    private bool _exitHooked;

    /// <summary>驱动侧键状态变化（已在 UI 线程派发）。</summary>
    public event Action<WinTabButtonInput>? ButtonChanged;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _started;
            }
        }
    }

    public bool TryStart()
    {
        lock (_sync)
        {
            if (_started)
            {
                return true;
            }

            if (!IsFeatureEnabled())
            {
                if (!_disabledLogged)
                {
                    _disabledLogged = true;
                    DebugLog.Write(
                        "[WinTab] disabled (wintab-settings.json Enabled=false); sidecar not started.");
                }

                return false;
            }

            try
            {
                var exePath = Path.Combine(AppContext.BaseDirectory, "InkboardWinTabSidecar.exe");
                if (!File.Exists(exePath))
                {
                    DebugLog.Write($"[WinTab] sidecar executable missing: {exePath}");
                    return false;
                }

                _cancellation = new CancellationTokenSource();
                _server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                _sidecar = Process.Start(new ProcessStartInfo(exePath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });

                var server = _server;
                var token = _cancellation.Token;
                _ = Task.Run(() => ReadPipeAsync(server, token));

                if (!_exitHooked)
                {
                    _exitHooked = true;
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
                }

                _started = true;
                DebugLog.Write(
                    "[WinTab] sidecar channel started (WinTab context lives in InkboardWinTabSidecar.exe; " +
                    "this process opens no WinTab context).");
                return true;
            }
            catch (Exception exception)
            {
                DebugLog.WriteException("WinTab sidecar channel start failed", exception);
                StopLocked();
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            StopLocked();
        }
    }

    public void Dispose() => Stop();

    private void StopLocked()
    {
        _started = false;
        try
        {
            _cancellation?.Cancel();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("WinTab sidecar cancel failed", exception);
        }

        _cancellation = null;
        try
        {
            _server?.Dispose();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("WinTab sidecar pipe close failed", exception);
        }

        _server = null;
        try
        {
            if (_sidecar is { HasExited: false })
            {
                _sidecar.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("WinTab sidecar terminate failed", exception);
        }

        _sidecar = null;
    }

    private async Task ReadPipeAsync(NamedPipeServerStream server, CancellationToken token)
    {
        try
        {
            await server.WaitForConnectionAsync(token).ConfigureAwait(false);
            using var reader = new StreamReader(server, Encoding.UTF8);
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (ParseLine(line) is not { } input)
                {
                    continue;
                }

                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher is null || dispatcher.CheckAccess())
                {
                    ButtonChanged?.Invoke(input);
                }
                else
                {
                    _ = dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => ButtonChanged?.Invoke(input)));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停用。
        }
        catch (IOException exception)
        {
            // 侧车退出/管道断开：区分对端关闭与本端错误。
            DebugLog.Write("[WinTab] sidecar pipe IO: " + exception.Message);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("WinTab sidecar pipe read failed", exception);
        }
        finally
        {
            if (IsRunning)
            {
                DebugLog.Write("[WinTab] sidecar pipe closed; channel inactive until app restart.");
            }
        }
    }

    /// <summary>侧车协议：`D|U \t rawName \t cursorId`。键值由主程序统一生成。</summary>
    private static WinTabButtonInput? ParseLine(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length < 2 ||
            (parts[0] != "D" && parts[0] != "U") ||
            string.IsNullOrWhiteSpace(parts[1]))
        {
            return null;
        }

        var rawName = parts[1];
        var cursorId = parts.Length >= 3 ? parts[2] : "?";
        return new WinTabButtonInput(
            PenButtonMapping.BuildWinTabButtonKey(rawName),
            rawName,
            $"wintab:cursor{cursorId}",
            parts[0] == "D" ? PenButtonPhase.Down : PenButtonPhase.Up,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 总开关：%LOCALAPPDATA%\InkboardPdfStudio\wintab-settings.json 的 Enabled。
    /// 默认【关闭】：实测本机 Wacom 驱动下 WinTab 上下文会冻结系统笔输入，
    /// 且独立侧车进程同样触发（已复现）。因此本通道必须显式 Enabled:true 才启用。
    /// </summary>
    private static bool IsFeatureEnabled()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "InkboardPdfStudio",
                "wintab-settings.json");
            return File.Exists(path) && IsEnabledFromJson(File.ReadAllText(path));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("WinTab settings read failed; assuming disabled", exception);
            return false;
        }
    }

    /// <summary>开关语义：只有显式 Enabled:true 才启用（本机驱动存在输入冻结风险，默认必须关闭）。</summary>
    public static bool IsEnabledFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("Enabled", out var enabled) &&
                   enabled.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
