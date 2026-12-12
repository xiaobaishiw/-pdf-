namespace InkboardPdfStudio.Services.Input;

public sealed class PenButtonEventGate
{
    /// <summary>WPF StylusButton 通道标识（跨源去重用）。</summary>
    public const string SourceStylus = "stylus";

    /// <summary>WinTab（驱动原生）通道标识（跨源去重用）。</summary>
    public const string SourceWinTab = "wintab";

    /// <summary>WM_POINTER（被动指针观察）通道标识（跨源去重用）。</summary>
    public const string SourcePointer = "pointer";

    /// <summary>Raw HID（被动 WM_INPUT 观察）通道标识（跨源去重用）。</summary>
    public const string SourceRaw = "raw";

    private static readonly TimeSpan PromotionWindow = TimeSpan.FromMilliseconds(75);
    private readonly Dictionary<string, DateTimeOffset> _stylusEdges = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PenButtonPhase, DateTimeOffset> _phaseStylusEdges = new();
    private readonly Dictionary<string, DateTimeOffset> _sourceEdges = new(StringComparer.OrdinalIgnoreCase);

    public void ObserveStylus(PenButtonInputEvent inputEvent)
    {
        if (inputEvent.IsPromotedMouseEvent ||
            inputEvent.Phase is not (PenButtonPhase.Down or PenButtonPhase.Up) ||
            PenButtonMapping.IsVirtualMouseKey(inputEvent.ButtonId) ||
            // 笔尖开关每次落笔都会上报，若进入判重池会把 75ms 内的真侧键事件
            // 全部当成“重复”吞掉——表现为侧键永远识别不到。只让真按键参与判重。
            PenButtonMapping.GetCanonicalButtonId(inputEvent.ButtonId, inputEvent.RawName) ==
            PenButtonMapping.CanonicalTipId)
        {
            return;
        }

        _stylusEdges[MakeKey(inputEvent)] = inputEvent.Timestamp;
        _phaseStylusEdges[inputEvent.Phase] = inputEvent.Timestamp;
    }

    public bool IsPromotedDuplicate(PenButtonInputEvent inputEvent)
    {
        if (!inputEvent.IsPromotedMouseEvent ||
            inputEvent.Phase is not (PenButtonPhase.Down or PenButtonPhase.Up))
        {
            return false;
        }

        var key = MakeKey(inputEvent);
        if (_stylusEdges.TryGetValue(key, out var stylusTimestamp))
        {
            var age = (inputEvent.Timestamp - stylusTimestamp).Duration();
            if (age <= PromotionWindow)
            {
                return true;
            }

            _stylusEdges.Remove(key);
        }

        // 驱动提升事件的 deviceId 常被归一化为 AnyDevice("*")，与笔侧沿的
        // tablet:{id}:{product} 键对不上。精确键未命中时，若同阶段的笔侧沿
        // 仍在窗口内出现过，同样按重复事件吞掉，避免同一按键被执行两次。
        if (PenButtonBindingIdentity.NormalizeDeviceId(inputEvent.DeviceId) ==
            PenButtonBindingIdentity.AnyDevice &&
            _phaseStylusEdges.TryGetValue(inputEvent.Phase, out var phaseTimestamp))
        {
            var phaseAge = (inputEvent.Timestamp - phaseTimestamp).Duration();
            if (phaseAge <= PromotionWindow)
            {
                return true;
            }

            _phaseStylusEdges.Remove(inputEvent.Phase);
        }

        return false;
    }

    /// <summary>
    /// 记录某个输入源（WPF StylusButton / WinTab）在指定阶段的按下沿，
    /// 供另一通道在时间窗内判重：同一物理按键只会被其中一个通道派发一次。
    /// </summary>
    public void ObserveSourceEdge(string source, PenButtonPhase phase, DateTimeOffset timestamp)
        => _sourceEdges[MakeSourceKey(source, phase)] = timestamp;

    /// <summary>指定输入源在时间窗内是否刚派发过同阶段事件。</summary>
    public bool IsRecentSourceEdge(string source, PenButtonPhase phase, DateTimeOffset timestamp)
    {
        var key = MakeSourceKey(source, phase);
        if (!_sourceEdges.TryGetValue(key, out var edgeTimestamp))
        {
            return false;
        }

        var age = (timestamp - edgeTimestamp).Duration();
        if (age <= PromotionWindow)
        {
            return true;
        }

        _sourceEdges.Remove(key);
        return false;
    }

    /// <summary>
    /// WPF StylusButton 之外的其它驱动通道（WinTab / WM_POINTER）
    /// 在时间窗内是否刚派发过同阶段事件——StylusButton 侧判重用。
    /// </summary>
    public bool IsRecentExternalSourceEdge(PenButtonPhase phase, DateTimeOffset timestamp)
        => IsRecentSourceEdge(SourceWinTab, phase, timestamp) ||
           IsRecentSourceEdge(SourcePointer, phase, timestamp) ||
           IsRecentSourceEdge(SourceRaw, phase, timestamp);

    public void Clear()
    {
        _stylusEdges.Clear();
        _phaseStylusEdges.Clear();
        _sourceEdges.Clear();
    }

    private static string MakeSourceKey(string source, PenButtonPhase phase)
        => $"{source} {phase}";

    private static string MakeKey(PenButtonInputEvent inputEvent)
        => $"{PenButtonBindingIdentity.NormalizeDeviceId(inputEvent.DeviceId)}\u001f{inputEvent.Phase}";
}
