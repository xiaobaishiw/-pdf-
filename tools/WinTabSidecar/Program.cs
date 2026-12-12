using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace InkboardPdfStudio.WinTabSidecar;

/// <summary>
/// WinTab 侧键数据的独立读取进程。
///
/// 存在原因（实测定论）：WPF 主进程内同时持有“WPF 笔栈 + WinTab 上下文”时，
/// 本机的 Wacom 驱动会卡死系统指针输入；WinTab 客户端存在于【另一个】进程是
/// 与系统输入完全共存的标准形态（Photoshop 等皆如此）。因此 pkButtons 只在本
/// 进程读取，经命名管道把侧键按下/抬起送回主程序；主程序（WPF）永不打开任何
/// WinTab 上下文。
///
/// 可靠性规则：
/// - 自带日志 &lt;exe目录&gt;\inkboard-wintab-sidecar.log：启动/开上下文/前若干包/
///   每次按键转换/看门狗/一切退出原因，进程死亡不再无声；
/// - 单个数据包处理异常只记日志不退出（管道才是生命线）；
/// - 位图越界看门狗到顶只【停止发射】并记日志，进程保持存活供排查。
/// 笔尖位（tip）与 Puck/Eraser 光标一律忽略。
/// </summary>
internal static class Program
{
    private const string PipeName = "InkboardPdfStudio.PenButtons";
    private const string LogFileName = "inkboard-wintab-sidecar.log";

    private const uint WtiDefcontext = 3;
    private const uint WtiCursors = 200;
    private const uint CsrName = 1;
    private const uint CsrButtons = 4;
    private const uint CsrBtnNames = 6;

    private const uint PkButtons = 0x0040;
    private const uint PkX = 0x0080;
    private const uint PkY = 0x0100;
    private const uint PkCursor = 0x0020;

    private const int PacketSize = 16; // {UINT pkCursor; DWORD pkButtons; LONG pkX; LONG pkY;}
    private const int PacketsPerPoll = 16;
    private const int PollIntervalMs = 16;
    private const int ReservedBitStrikesLimit = 8;
    private const int FirstPacketLogLimit = 32;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct LogContextA
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 40)]
        public string lcName;
        public uint lcOptions;
        public uint lcStatus;
        public uint lcLocks;
        public uint lcMsgBase;
        public uint lcDevice;
        public uint lcPktRate;
        public uint lcPktData;
        public uint lcPktMode;
        public uint lcMoveMask;
        public uint lcBtnDnMask;
        public uint lcBtnUpMask;
        public int lcInOrgX;
        public int lcInOrgY;
        public int lcInOrgZ;
        public int lcInExtX;
        public int lcInExtY;
        public int lcInExtZ;
        public int lcOutOrgX;
        public int lcOutOrgY;
        public int lcOutOrgZ;
        public int lcOutExtX;
        public int lcOutExtY;
        public int lcOutExtZ;
        public uint lcSensX;
        public uint lcSensY;
        public uint lcSensZ;
        public int lcSysMode;
        public int lcSysOrgX;
        public int lcSysOrgY;
        public int lcSysExtX;
        public int lcSysExtY;
        public uint lcSysSensX;
        public uint lcSysSensY;
    }

    private sealed class CursorInfo
    {
        public string Name = string.Empty;
        public int ButtonCount;
        public string[] ButtonNames = Array.Empty<string>();
        public uint LastButtons;
        public bool HasLast;
        public int ReservedStrikes;
        public bool EmissionDisabled;
    }

    [DllImport("wintab32.dll", CharSet = CharSet.Ansi)]
    private static extern uint WTInfoA(uint wCategory, uint nIndex, byte[] lpOutput);

    [DllImport("wintab32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr WTOpenA(IntPtr hwnd, byte[] lpLogContext, bool fOpen);

    [DllImport("wintab32.dll")]
    private static extern bool WTClose(IntPtr hctx);

    [DllImport("wintab32.dll")]
    private static extern int WTPacketsGet(IntPtr hctx, int cMaxPkts, byte[] lpPkts);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    private static readonly Dictionary<uint, CursorInfo> Cursors = new();
    private static readonly byte[] PacketBuffer = new byte[PacketSize * PacketsPerPoll];
    private static readonly object LogSync = new();

    private static StreamWriter? _pipeWriter;
    private static int _packetsLogged;

    private static int Main()
    {
        StreamWriter? writer = null;
        IntPtr hctx = IntPtr.Zero;
        try
        {
            Log("sidecar starting; pid=" + Environment.ProcessId);

            var client = new NamedPipeClientStream(
                ".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            client.Connect(10000);
            writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            };
            _pipeWriter = writer;
            Log("pipe connected");

            var lcBytes = new byte[Marshal.SizeOf<LogContextA>()];
            if (WTInfoA(WtiDefcontext, 0, lcBytes) == 0)
            {
                Log("FATAL: WTInfo(WTI_DEFCONTEXT) failed; exit2");
                return 2;
            }

            var context = FromBytes<LogContextA>(lcBytes);
            Log(
                $"default context: options=0x{context.lcOptions:X} pktData=0x{context.lcPktData:X} " +
                $"pktMode=0x{context.lcPktMode:X} btnDn=0x{context.lcBtnDnMask:X} btnUp=0x{context.lcBtnUpMask:X}");
            context.lcName = "InkboardPdfSidecar";
            // 唯一改动：数据包里带上 pkCursor，便于按光标过滤；其余字段全部保持驱动默认值。
            context.lcPktData |= PkCursor;

            hctx = WTOpenA(GetDesktopWindow(), ToBytes(context), true);
            if (hctx == IntPtr.Zero)
            {
                Log("FATAL: WTOpen failed; exit3");
                return 3;
            }

            Log($"context opened hctx=0x{hctx.ToInt64():X} pktData=0x{context.lcPktData:X}");
            LoadCursorCatalog();
            Log(
                "cursors: " + string.Join(
                    "; ",
                    Cursors.OrderBy(pair => pair.Key).Select(pair =>
                        $"[{pair.Key}]{pair.Value.Name.Trim()} buttons={pair.Value.ButtonCount}")));

            while (true)
            {
                var got = WTPacketsGet(hctx, PacketsPerPoll, PacketBuffer);
                for (var index = 0; index < got; index++)
                {
                    var offset = index * PacketSize;
                    var cursorId = BitConverter.ToUInt32(PacketBuffer, offset);
                    var buttons = BitConverter.ToUInt32(PacketBuffer, offset + 4);
                    try
                    {
                        ProcessPacket(cursorId, buttons);
                    }
                    catch (Exception exception)
                    {
                        // 单包异常绝不杀进程：只记录并继续轮询。
                        Log($"packet error: cursor={cursorId} buttons=0x{buttons:X8} {exception}");
                    }
                }

                Thread.Sleep(PollIntervalMs);
            }
        }
        catch (IOException exception)
        {
            // 主程序退出导致管道关闭：正常生命周期结束。
            Log("pipe IO closed (" + exception.Message + "); exit0");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Log("cancelled; exit0");
            return 0;
        }
        catch (Exception exception)
        {
            Log("FATAL: " + exception);
            return 1;
        }
        finally
        {
            if (hctx != IntPtr.Zero)
            {
                try
                {
                    WTClose(hctx);
                    Log("context closed");
                }
                catch (Exception exception)
                {
                    Log("context close failed: " + exception.Message);
                }
            }

            _pipeWriter = null;
            writer?.Dispose();
        }
    }

    private static bool ProcessPacket(uint cursorId, uint buttons)
    {
        if (!TryGetCursorInfo(cursorId, out var info))
        {
            return true;
        }

        // 只处理笔类光标：Puck（鼠标）/Eraser（笔尾）与既有通道重复。
        // 必须在看门狗【之前】放行：实测 Eraser 光标 ButtonCount=1 却长期带 bit1，
        // 若先进看门狗会把发射链整体误杀（侧键从此永远上报不了）。
        if (info.Name.Contains("Puck", StringComparison.OrdinalIgnoreCase) ||
            info.Name.Contains("Eraser", StringComparison.OrdinalIgnoreCase))
        {
            info.LastButtons = buttons;
            info.HasLast = true;
            return true;
        }

        // 看门狗（仅限本光标）：出现按钮位图之外的位 = 数据不可信 → 停止该光标发射（不自杀）。
        var allowedMask = info.ButtonCount is > 0 and <= 32
            ? (uint)((1UL << info.ButtonCount) - 1)
            : 0u;
        if ((buttons & ~allowedMask) != 0)
        {
            info.ReservedStrikes++;
            Log(
                $"reserved bits: cursor={cursorId} '{info.Name.Trim()}' buttons=0x{buttons:X8} " +
                $"allowed=0x{allowedMask:X8} strike={info.ReservedStrikes}/{ReservedBitStrikesLimit}");
            if (!info.EmissionDisabled && info.ReservedStrikes >= ReservedBitStrikesLimit)
            {
                info.EmissionDisabled = true;
                Log(
                    $"watchdog: reserved-bit strikes reached {ReservedBitStrikesLimit} on cursor={cursorId}; " +
                    "button emission disabled for this cursor only, process stays alive for diagnosis.");
            }

            return true;
        }

        if (_packetsLogged < FirstPacketLogLimit && buttons != 0)
        {
            _packetsLogged++;
            Log($"packet#{_packetsLogged}: cursor={cursorId} '{info.Name.Trim()}' buttons=0x{buttons:X8}");
        }

        if (!info.HasLast)
        {
            info.LastButtons = buttons;
            info.HasLast = true;
            return true;
        }

        var previous = info.LastButtons;
        info.LastButtons = buttons;
        if (previous == buttons)
        {
            return true;
        }

        var changed = previous ^ buttons;
        for (var bit = 0; bit < 32 && changed != 0; bit++)
        {
            var mask = 1u << bit;
            if ((changed & mask) == 0)
            {
                continue;
            }

            changed &= ~mask;
            var rawName = ResolveButtonName(info, bit);
            if (rawName.Contains("tip", StringComparison.OrdinalIgnoreCase))
            {
                // 笔尖位由原生书写路径负责，绝不上报。
                continue;
            }

            if (info.EmissionDisabled)
            {
                continue;
            }

            var pressed = (buttons & mask) != 0;
            var line = $"{(pressed ? "D" : "U")}\t{rawName}\t{cursorId}";
            Log("emit: " + line.Replace('\t', ' '));
            _pipeWriter?.WriteLine(line);
        }

        return true;
    }

    private static void LoadCursorCatalog()
    {
        for (uint cursor = 0; cursor < 16; cursor++)
        {
            TryGetCursorInfo(cursor, out _);
        }
    }

    private static bool TryGetCursorInfo(uint cursorId, out CursorInfo info)
    {
        if (Cursors.TryGetValue(cursorId, out var cached))
        {
            info = cached;
            return true;
        }

        var nameBuffer = new byte[256];
        if (WTInfoA(WtiCursors + cursorId, CsrName, nameBuffer) == 0)
        {
            info = null!;
            return false;
        }

        info = new CursorInfo
        {
            Name = ReadAscii(nameBuffer),
        };
        var countBuffer = new byte[64];
        if (WTInfoA(WtiCursors + cursorId, CsrButtons, countBuffer) != 0)
        {
            info.ButtonCount = (int)Math.Min(BitConverter.ToUInt32(countBuffer, 0), 32);
        }

        var namesBuffer = new byte[8192];
        if (WTInfoA(WtiCursors + cursorId, CsrBtnNames, namesBuffer) != 0)
        {
            info.ButtonNames = ReadNullSeparated(namesBuffer, info.ButtonCount);
        }

        Cursors[cursorId] = info;
        return true;
    }

    /// <summary>
    /// bit → 按钮名：驱动按位序枚举按钮名（实测 tip/barrel/barrel 2 ↔ bit0/1/2）。
    /// 名表缺失时退回 HID 惯例命名（bit0=tip，bit1=barrel，其后 barrel N）。
    /// </summary>
    private static string ResolveButtonName(CursorInfo info, int bit)
    {
        if (bit < info.ButtonNames.Length && !string.IsNullOrWhiteSpace(info.ButtonNames[bit]))
        {
            return info.ButtonNames[bit];
        }

        if (bit == 0)
        {
            return "tip";
        }

        return bit == 1 ? "barrel" : $"barrel {bit}";
    }

    private static string[] ReadNullSeparated(byte[] buffer, int count)
    {
        var names = new List<string>(Math.Max(count, 0));
        var start = 0;
        for (var index = 0; index < buffer.Length && names.Count < Math.Max(count, 0); index++)
        {
            if (buffer[index] != 0)
            {
                continue;
            }

            names.Add(Encoding.ASCII.GetString(buffer, start, index - start));
            start = index + 1;
        }

        return names.ToArray();
    }

    private static string ReadAscii(byte[] buffer)
    {
        var length = Array.IndexOf(buffer, (byte)0);
        return Encoding.ASCII.GetString(buffer, 0, length < 0 ? buffer.Length : length);
    }

    private static byte[] ToBytes<T>(T value) where T : struct
    {
        var size = Marshal.SizeOf<T>();
        var bytes = new byte[size];
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(value, pointer, false);
            Marshal.Copy(pointer, bytes, 0, size);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }

        return bytes;
    }

    private static T FromBytes<T>(byte[] bytes) where T : struct
    {
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return Marshal.PtrToStructure<T>(pointer)!;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static void Log(string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
        lock (LogSync)
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, LogFileName);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
                // 日志失败绝不影响主流程。
            }
        }
    }
}
