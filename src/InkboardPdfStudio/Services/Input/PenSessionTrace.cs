using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.Input;

// A short, opt-in trace for this application's UI thread. No global key hooks, screen
// capture, device IDs, document names, typed text or stroke coordinates in the report.
internal sealed class PenSessionTrace : IDisposable
{
    private const int Capacity = 65536;
    private static volatile PenSessionTrace? _current;
    private int _workerGroups, _workerPoints, _verified, _rejected, _uiPreview;
    private readonly List<double> _workerToUi = [];
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly List<double> _pointerAges = [], _pointerClockGaps = [], _pointerDelivery = [],
        _wpfArrival = [], _wpfAge = [], _renderDelay = [], _renderIntervals = [], _handlerTimes = [],
        _commitTimes = [], _historyTimes = [], _firstRender = [], _lastRender = [];
    private readonly List<(long Timestamp, bool First, bool Last)> _pending = [];
    private readonly List<double> _preview = [], _drawCommands = [];
    private readonly List<string> _actions = [];
    private readonly PressureStats _raw = new(), _routed = new(), _stored = new();
    private long _previousPointer, _previousSample, _previousRouted, _previousRender;
    private TimeSpan? _lastRenderingTime;
    private bool _subscribed, _tracking, _hasContactPoint;
    private Point _firstPoint, _lastPoint;
    private int _pointerMessages, _pointerContacts, _historyExtra, _historyMissing, _queryFailures, _missingClock,
        _packetGroups, _wpfDown, _wpfUp, _wpfMoves, _mouse, _committed, _batched, _lostCapture,
        _firstMismatch, _lastMismatch, _overflows, _tipTool, _barrel, _tap, _squeeze, _ignoredKeys;
    private int _filteredPaths, _filteredPoints;
    private int _f9Down, _f9Up, _f10Down, _f10Up;
    private int _f13Down, _f13Up, _f14Down, _f14Up, _keyRepeats;
    private readonly List<double> _keyQueue = [], _tapTime = [], _squeezeTime = [], _keyGaps = [];
    private long _lastFreshKey;
    private int _erasesStarted, _erasesEnded, _erasesWithHits, _erasedStrokes, _erasesRecovered, _deactivated;
    internal string GestureCounts => $"双击 {_tap} · 轻捏 {_squeeze}";
    private uint _lastPenFlags;
    private bool _previousInverted;
    private volatile bool _ended;

    internal static PenSessionTrace? Current => _current;
    internal static event Action<bool>? ContactChanged;

    internal static PenSessionTrace Start()
    {
        Current?.Dispose();
        return _current = new PenSessionTrace();
    }

    private sealed class PressureStats
    {
        private readonly bool[] _levels = new bool[1025];
        private int _min = 1024, _max, _zero, _same, _steps, _variation, _levelsUsed, _previous = -1;
        internal int Count, Missing;

        internal void Break() => _previous = -1;

        internal void Sample(float? pressure)
        {
            Count++;
            if (pressure is not float p || !float.IsFinite(p) || p < 0 || p > 1)
            {
                Missing++;
                Break();
                return;
            }
            int value = (int)Math.Round(p * 1024);
            if (p == 0) _zero++;
            if (!_levels[value]) { _levels[value] = true; _levelsUsed++; }
            _min = Math.Min(_min, value);
            _max = Math.Max(_max, value);
            if (_previous >= 0)
            {
                if (value == _previous) _same++;
                if (Math.Abs(value - _previous) >= 128) _steps++;
                _variation += Math.Abs(value - _previous);
            }
            _previous = value;
        }

        public override string ToString() => Count == Missing
            ? $"共 {Count} 点，有效压力 0，缺失 {Missing}"
            : $"共 {Count} 点，缺失 {Missing}，零值 {_zero}，范围 {_min}–{_max}/1024，{_levelsUsed} 级，等值相邻 {_same}，大跳变 {_steps}，总变差 {_variation/1024d:F2}";
    }

    private void Add(List<double> series, double value)
    {
        if (series.Count < Capacity) series.Add(value);
        else Interlocked.Increment(ref _overflows);
    }

    private void Note(string message)
    {
        if (_actions.Count >= 512) { Interlocked.Increment(ref _overflows); return; }
        _actions.Add($"+{Stopwatch.GetElapsedTime(_start).TotalSeconds:F3}s  {message}");
    }

    internal void Mapping(string target, string result) => Note($"捕获{target} · {result}");

    internal void PointerQueryFailure() => _queryFailures++;
    internal void HistoryUnavailable(int count) => _historyMissing += Math.Max(0, count);

    internal void PointerPacket(long at, bool down, bool up, bool contact, int history, uint penFlags)
    {
        _pointerMessages++;
        if (((_lastPenFlags ^ penFlags) & 1) != 0)
        {
            if ((penFlags & 1) != 0) _barrel++;
            Note((penFlags & 1) != 0 ? "Windows 笔侧键按下" : "Windows 笔侧键释放");
        }
        if (((_lastPenFlags ^ penFlags) & 6) != 0)
        {
            _tipTool++;
            Note((penFlags & 6) == 0 ? "Windows 工具恢复笔尖" : "Windows 切换笔尾或橡皮");
        }
        _lastPenFlags = penFlags;
        if (down || up) { _previousPointer = _previousSample = 0; _raw.Break(); }
        if (!contact) return;
        _pointerContacts++;
        if (history > 1) _historyExtra += history - 1;
        if (_previousPointer > 0) Add(_pointerDelivery, Stopwatch.GetElapsedTime(_previousPointer, at).TotalMilliseconds);
        _previousPointer = at;
    }

    internal void PointerSample(long at, ulong performanceCount, float? pressure)
    {
        _raw.Sample(pressure);
        // Win32 POINTER_INFO.PerformanceCount uses the Windows QPC timebase. Never
        // subtract an iPad timestamp or approximate a missing sample using network RTT.
        if (performanceCount == 0 || performanceCount > (ulong)at ||
            at - (long)performanceCount > Stopwatch.Frequency * 30)
        {
            _missingClock++;
            _previousSample = 0;
            return;
        }
        long time = (long)performanceCount;
        Add(_pointerAges, Stopwatch.GetElapsedTime(time, at).TotalMilliseconds);
        if (_previousSample > 0 && time >= _previousSample)
            Add(_pointerClockGaps, Stopwatch.GetElapsedTime(_previousSample, time).TotalMilliseconds);
        _previousSample = time;
    }

    internal void Wpf(long at, int timestamp, StylusPointCollection? points, bool down, bool up)
    {
        if (down)
        {
            if (_tracking) _lostCapture++;
            _wpfDown++;
            ContactChanged?.Invoke(true);
            _tracking = true;
            _hasContactPoint = false;
            _previousRouted = _previousRender = 0;
            _routed.Break();
        }
        if (!_tracking) return;
        // WISP timestamps can be coarse, and denote the first event in a batch.
        uint age = unchecked((uint)(Environment.TickCount - timestamp));
        if (age < 30000) Add(_wpfAge, age);
        if (up) { _wpfUp++; _tracking = false; ContactChanged?.Invoke(false); }
        else
        {
            ArgumentNullException.ThrowIfNull(points);
            if (!down) _wpfMoves++;
            if (_previousRouted > 0) Add(_wpfArrival, Stopwatch.GetElapsedTime(_previousRouted, at).TotalMilliseconds);
            _previousRouted = at;
            _packetGroups++;
            if (points.Count > 1) _batched++;
            foreach (var point in points)
            {
                _lastPoint = new Point(point.X, point.Y);
                if (!_hasContactPoint) _firstPoint = _lastPoint;
                _hasContactPoint = true;
                _routed.Sample(point.PressureFactor);
            }
        }
        if (_pending.Count < Capacity) _pending.Add((at,down,up));
        else Interlocked.Increment(ref _overflows);
        if (!_subscribed)
        {
            CompositionTarget.Rendering += Rendering;
            _subscribed = true;
        }
    }

    private void Rendering(object? sender, EventArgs args)
    {
        if (args is RenderingEventArgs e)
        {
            if (_lastRenderingTime == e.RenderingTime) return;
            _lastRenderingTime = e.RenderingTime;
        }
        var now = Stopwatch.GetTimestamp();
        // A continuously armed Rendering handler changes dispatcher scheduling, especially
        // on idle/off-screen windows. Observe only the next callback with real pending ink.
        Unsubscribe();
        if (_previousRender > 0) Add(_renderIntervals, Stopwatch.GetElapsedTime(_previousRender, now).TotalMilliseconds);
        _previousRender = now;
        foreach (var sample in _pending)
        {
            var ms = Stopwatch.GetElapsedTime(sample.Timestamp, now).TotalMilliseconds;
            Add(_renderDelay, ms);
            if (sample.First) Add(_firstRender, ms);
            if (sample.Last) Add(_lastRender, ms);
        }
        _pending.Clear();
    }

    internal void Tool(bool inverted)
    {
        if (_previousInverted == inverted) return;
        _previousInverted = inverted;
        Note(inverted ? "WPF 笔尾" : "WPF 笔尖");
    }

    internal void MouseDown() => _mouse++;
    // Count only actual worker-thread passes. WPF may re-run a coalesced move
    // on the UI thread or discard a notification when it changes the target.
    internal void WorkerPacket(int points)
    {
        if (_ended) return;
        Interlocked.Increment(ref _workerGroups);
        Interlocked.Add(ref _workerPoints, points);
    }

    internal void Processed(long start, bool targetVerified)
    {
        if (_ended) return;
        if (!targetVerified) { _rejected++; return; }
        _verified++;
        Add(_workerToUi, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    // OnDraw can also run on WPF's real-time inking thread. This is the
    // command-recording cost only, never a GPU or screen presentation time.
    internal void Draw(long start)
    {
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        lock (_preview)
        {
            if (_ended) return;
            Add(_drawCommands, ms);
        }
    }

    internal void Preview(long start, bool onUi)
    {
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        lock (_preview)
        {
            if (onUi) _uiPreview++;
            if (_preview.Count < Capacity) _preview.Add(elapsed);
            else Interlocked.Increment(ref _overflows);
        }
    }
    internal void Handler(long start) => Add(_handlerTimes, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    internal void Snapshot(long start) => Add(_historyTimes, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    internal void FilteredPath(int points)
    {
        _filteredPaths++;
        _filteredPoints += points;
    }

    internal void Collected(long start, StylusPointCollection points)
    {
        Add(_commitTimes, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        _committed++;
        _stored.Break();
        foreach (var point in points) _stored.Sample(point.PressureFactor);
        if (_hasContactPoint && points.Count > 0)
        {
            if ((new Point(points[0].X, points[0].Y) - _firstPoint).Length > 0.5) _firstMismatch++;
            if ((new Point(points[^1].X, points[^1].Y) - _lastPoint).Length > 0.5) _lastMismatch++;
        }
        _hasContactPoint = false;
    }

    internal void Button(string source, PenButtonInputEvent input)
    {
        var named = PenGestureRecognizer.NamedGesture(input);
        string label = named == PenGestureKind.None
            ? PenButtonMapping.GetCanonicalButtonId(input.ButtonId, input.RawName) switch
            {
                PenButtonMapping.CanonicalSide1Id => "侧键 1",
                PenButtonMapping.CanonicalSide2Id => "侧键 2",
                PenButtonMapping.CanonicalEraserId => "笔尾",
                _ => "其它笔按钮"
            }
            : named.ToString();
        Note($"{source} · {label} 按下");
    }

    internal void WindowActive(bool active)
    {
        if (!active) _deactivated++;
        Note(active ? "窗口回到前台" : "窗口失去前台");
    }

    internal void EraserContact() => _erasesStarted++;

    internal void EraserEnd(int removed, string? interruption)
    {
        _erasesEnded++;
        if (removed > 0) _erasesWithHits++;
        _erasedStrokes += removed;
        if (interruption is not null) _erasesRecovered++;
        Note($"橡皮第 {_erasesEnded} 笔 · {interruption ?? "抬笔"} · 擦除 {removed} 条");
    }

    internal void KeySkipped(string reason) => Note($"未执行笔手势 · {reason}");

    internal void NativeFunctionKey(Key key, bool down, bool repeat, ModifierKeys modifiers, int? messageTime = null)
    {
        if (repeat)
        {
            _keyRepeats++;
            if (_keyRepeats <= 8) Note($"Windows · {key} 自动重复，跳过");
            return;
        }
        if (down)
        {
            long now = Stopwatch.GetTimestamp();
            if (_lastFreshKey != 0) Add(_keyGaps, Stopwatch.GetElapsedTime(_lastFreshKey, now).TotalMilliseconds);
            _lastFreshKey = now;
            // MSG.time and Environment.TickCount share the Windows tick epoch.
            // This is coarse queue age on the host, never time since an iPad gesture.
            if (messageTime is int sent && unchecked(Environment.TickCount - sent) is >= 0 and < 60000)
                Add(_keyQueue, unchecked(Environment.TickCount - sent));
        }
        if (key == Key.F9) { if (down) _f9Down++; else _f9Up++; }
        if (key == Key.F10) { if (down) _f10Down++; else _f10Up++; }
        if (key == Key.F13) { if (down) _f13Down++; else _f13Up++; }
        if (key == Key.F14) { if (down) _f14Down++; else _f14Up++; }
        Note($"Windows · {new PenGestureShortcut(key, modifiers)} {(down ? "按下" : "松开")}");
    }

    internal void UnknownKey(Key key, ModifierKeys modifiers)
    {
        if (!PenGestureShortcut.TryCreate(key, modifiers, out var shortcut)) return;
        _ignoredKeys++;
        // Record unassigned function keys only. Other keys can be inspected by explicit
        // capture in the settings panel, never by saving arbitrary typed characters.
        Note(key is >= Key.F1 and <= Key.F24 ? $"未匹配的功能键 {shortcut}" : "未匹配的按键（键值未记录）");
    }

    internal void Gesture(PenGestureKind kind, string source, string description, long started = 0, string? effect = null)
    {
        if (kind == PenGestureKind.DoubleTap) _tap++;
        if (kind == PenGestureKind.Squeeze) _squeeze++;
        if (started != 0)
            Add(kind == PenGestureKind.DoubleTap ? _tapTime : _squeezeTime, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        Note($"{source} · {description} → {(kind == PenGestureKind.DoubleTap ? "双击动作" : "轻捏动作")} {effect}");
    }

    internal static string Stats(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return "无样本";
        var data = values.Order().ToArray();
        double At(double p) => data[(int)Math.Ceiling(p*data.Length)-1];
        return $"{data.Length} 次，P50 {At(.5):F2} / P95 {At(.95):F2} / P99 {At(.99):F2} ms";
    }

    private static string Rate(List<double> intervals)
    {
        var total = intervals.Sum();
        return total > 0 ? $"{1000*intervals.Count/total:F1} Hz，间隔 >16.7 ms 有 {intervals.Count(x => x > 1000d/60)} 次" : "无可用间隔";
    }

    internal string Report()
    {
        var text = new StringBuilder();
        text.AppendLine($"双击动作 {_tap} 次 · 轻捏动作 {_squeeze} 次 · 未匹配按键 {_ignoredKeys} 次");
        if (RemotePenMode.Enabled || RemotePenMode.Trial || _lastFreshKey != 0 || _keyRepeats != 0)
            text.AppendLine($"当前窗口按下 / 松开  F9 {_f9Down} / {_f9Up}，F10 {_f10Down} / {_f10Up}，F13 {_f13Down} / {_f13Up}，F14 {_f14Down} / {_f14Up}，自动重复 {_keyRepeats} 次");
        text.AppendLine($"前台切出 {_deactivated} 次 · 功能键按下间隔（不含自动重复）  {Stats(_keyGaps)}");
        text.AppendLine($"主机按键消息排队（粗略）  {Stats(_keyQueue)}");
        text.AppendLine($"双击处理  {Stats(_tapTime)}");
        text.AppendLine($"轻捏处理  {Stats(_squeezeTime)}");
        text.AppendLine($"笔尖橡皮  落笔 {_erasesStarted}，结束 {_erasesEnded}，命中 {_erasesWithHits} 笔，移除 {_erasedStrokes} 条，异常或中断收尾 {_erasesRecovered} 次");
        text.AppendLine("只统计本窗口收到的输入。空白间隔无法说明 iPad 是否识别或发送了手势。处理耗时不含回传和显示。");
        if (_tap == 0 || _squeeze == 0)
            text.AppendLine("动作未触发时，打开「按键映射」，分别点「按下捕获」并做对应手势。可用两个不同的快捷键。");
        text.AppendLine($"Windows 笔消息 {_pointerMessages}，接触 {_pointerContacts}，历史附加 {_historyExtra}，未读历史 {_historyMissing}，查询失败 {_queryFailures}，无有效时钟 {_missingClock}");
        text.AppendLine($"笔侧键按下 {_barrel}，工具变更 {_tipTool}，鼠标落下 {_mouse}");
        text.AppendLine($"Windows 压力  {_raw}");
        if (_pointerContacts == 0)
            text.AppendLine("未观察到窗口笔接触消息。WPF 或驱动可能走其它通道，请结合下面的 WPF 记录判断。");
        text.AppendLine($"WPF 落笔 {_wpfDown}，移动 {_wpfMoves}，抬笔 {_wpfUp}，合包 {_batched}/{_packetGroups}，未配对 {_lostCapture + (_tracking ? 1 : 0)}");
        text.AppendLine($"WPF 接触点  {_routed}");
        text.AppendLine($"提交 {_committed} 笔  {_stored}");
        if (RemotePenMode.Enabled)
            text.AppendLine($"轨迹平滑 {_filteredPaths} 笔，共 {_filteredPoints} 点（仅计实际调整过的笔画）");
        text.AppendLine($"起点 / 末点相差 >0.5 DIP 有 {_firstMismatch} / {_lastMismatch} 笔（对照最后接触点）");
        text.AppendLine($"Windows 采样间隔  {Stats(_pointerClockGaps)} · {Rate(_pointerClockGaps)}");
        text.AppendLine($"窗口接触消息间隔  {Stats(_pointerDelivery)} · {Rate(_pointerDelivery)}");
        text.AppendLine($"Windows 采样 → 窗口  {Stats(_pointerAges)}");
        text.AppendLine($"WPF 接触事件间隔  {Stats(_wpfArrival)} · {Rate(_wpfArrival)}");
        text.AppendLine($"WPF 事件年龄（粗略）  {Stats(_wpfAge)}");
        text.AppendLine($"书写层预处理  {Stats(_handlerTimes)}");
        double[] previews, draws;
        lock (_preview)
        {
            previews = _preview.ToArray();
            draws = _drawCommands.ToArray();
        }
        text.AppendLine($"动态预览回调耗时  {Stats(previews)}，其中 UI 线程 {_uiPreview} 次");
        text.AppendLine($"笔预览绘制指令  {Stats(draws)}（CPU 记录，非上屏）");
        text.AppendLine($"笔线程移动 {_workerGroups} 组 / {_workerPoints} 点，目标已确认 {_verified}，目标变更 {_rejected}，未配对 {Math.Max(0, _workerGroups - _verified - _rejected)}");
        text.AppendLine($"笔线程 → UI 目标确认（仅配对包，含预览）  {Stats(_workerToUi)}");
        text.AppendLine($"接收 → 下次 WPF 绘制回调  {Stats(_renderDelay)}");
        text.AppendLine($"落笔 → 回调  {Stats(_firstRender)}");
        text.AppendLine($"抬笔 → 回调  {Stats(_lastRender)}");
        text.AppendLine($"有输入的绘制回调间隔  {Stats(_renderIntervals)}");
        text.AppendLine($"收笔处理  {Stats(_commitTimes)}");
        text.AppendLine($"撤销快照  {Stats(_historyTimes)}");
        text.AppendLine($"待绘制 {_pending.Count}，超出统计容量 {_overflows}。大跳变按相邻压力差 ≥ 128/1024 计。");
        text.AppendLine("停顿、合包、目标变化都会影响间隔和配对数，不能据此推算网络丢包。笔线程从已识别的笔接触开始采集。");
        text.AppendLine("WPF 可能填入默认压力，恒定值不代表缺失。各段可能并行，不能直接相加。");
        text.AppendLine("仅限本机。绘制回调不代表像素上屏，不含 iPad 采集、网络、编码、解码和显示。");
        text.AppendLine("测量条圆点在界面收到笔接触时变蓝。需要完整延迟时，可同框拍摄笔尖、主机和 iPad 上的墨迹。");
        text.AppendLine("按时间列出 Inkboard 收到的按钮与触发的动作");
        if (_actions.Count == 0) text.AppendLine("未观察到可识别的按钮或快捷键。");
        foreach (var note in _actions) text.AppendLine(note);
        return text.ToString();
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        CompositionTarget.Rendering -= Rendering;
        _subscribed = false;
    }

    public void Dispose()
    {
        if (_ended) return;
        _ended = true;
        Unsubscribe();
        if (ReferenceEquals(Current, this)) _current = null;
    }
}
