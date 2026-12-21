using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.ViewModels;

public sealed class PenButtonSettingViewModel : ObservableObject
{
    private readonly Action<PenButtonSettingViewModel> _onActionChanged;
    private string _actionId;
    private bool _isLastPressed;

    public PenButtonSettingViewModel(
        string key,
        string? rawName,
        bool isDetected,
        PenButtonAction action,
        Action<PenButtonSettingViewModel> onActionChanged)
        : this(key, rawName, isDetected, PenButtonActionRegistry.GetActionId(action), onActionChanged)
    {
    }

    public PenButtonSettingViewModel(
        string key,
        string? rawName,
        bool isDetected,
        string actionId,
        Action<PenButtonSettingViewModel> onActionChanged)
    {
        Key = PenButtonBindingIdentity.NormalizeButtonId(key);
        RawName = rawName;
        IsDetected = isDetected;
        _actionId = PenButtonActionRegistry.IsImplemented(actionId)
            ? actionId
            : PenButtonActionIds.None;
        _onActionChanged = onActionChanged;
    }

    public string Key { get; }
    public string? RawName { get; private set; }
    public bool IsDetected { get; private set; }
    public string DeviceId => PenButtonBindingIdentity.AnyDevice;
    public string Scope => PenButtonBindingIdentity.GlobalScope;

    public string FriendlyName => PenButtonMapping.GetFriendlyName(Key, RawName);
    public string TechnicalName => PenButtonMapping.GetTechnicalName(Key, RawName);
    public IReadOnlyList<PenButtonActionDefinition> Options => PenButtonActionRegistry.Options;
    public string DefaultActionId => PenButtonMapping.ResolveDefaultActionId(Key, RawName);
    public PenButtonAction DefaultAction => PenButtonActionRegistry.GetLegacyAction(DefaultActionId);

    public string ActionId
    {
        get => _actionId;
        set
        {
            var normalized = PenButtonActionRegistry.IsImplemented(value)
                ? value
                : PenButtonActionIds.None;
            if (SetProperty(ref _actionId, normalized))
            {
                RaisePropertyChanged(nameof(Action));
                RaisePropertyChanged(nameof(IsCustomized));
                RaisePropertyChanged(nameof(ActionHint));
                _onActionChanged(this);
            }
        }
    }

    // Legacy compatibility for existing view-model callers and tests.
    public PenButtonAction Action
    {
        get => PenButtonActionRegistry.GetLegacyAction(ActionId);
        set => ActionId = PenButtonActionRegistry.GetActionId(value);
    }

    public bool IsCustomized => !string.Equals(ActionId, DefaultActionId, StringComparison.OrdinalIgnoreCase);
    public string ActionHint => PenButtonActionRegistry.GetHint(ActionId);

    public bool IsLastPressed
    {
        get => _isLastPressed;
        internal set => SetProperty(ref _isLastPressed, value);
    }

    internal void MarkDetected(string? rawName)
    {
        RawName = rawName ?? RawName;
        IsDetected = true;
        RaisePropertyChanged(nameof(RawName));
        RaisePropertyChanged(nameof(IsDetected));
        RaisePropertyChanged(nameof(FriendlyName));
        RaisePropertyChanged(nameof(TechnicalName));
        RaisePropertyChanged(nameof(DefaultActionId));
        RaisePropertyChanged(nameof(DefaultAction));
        RaisePropertyChanged(nameof(IsCustomized));
    }

    internal void ApplyStoredAction(PenButtonAction action)
        => ApplyStoredActionId(PenButtonActionRegistry.GetActionId(action));

    internal void ApplyStoredActionId(string actionId)
    {
        var normalized = PenButtonActionRegistry.IsImplemented(actionId)
            ? actionId
            : PenButtonActionIds.None;
        if (string.Equals(_actionId, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _actionId = normalized;
        RaisePropertyChanged(nameof(ActionId));
        RaisePropertyChanged(nameof(Action));
        RaisePropertyChanged(nameof(IsCustomized));
        RaisePropertyChanged(nameof(ActionHint));
    }

    internal void ResetToDefault()
        => ActionId = DefaultActionId;
}

public sealed class PenInputSettingsViewModel : ObservableObject
{
    private readonly Action _persist;
    private readonly Dictionary<string, PenButtonSettingViewModel> _byKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PenButtonBindingEntry> _bindings = new(StringComparer.OrdinalIgnoreCase);
    private PenButtonSettingViewModel? _lastPressed;
    private string _lastExecutionDisplayText = "还没有执行按键功能。";
    private string _inputDiagnosticsDisplayText = "尚未收到笔输入。";
    private string _lastRawInputDisplay = "尚未收到键盘/鼠标事件。";
    private PenGestureShortcut _doubleTapShortcut = PenGestureShortcut.DoubleTapDefault;
    private PenGestureShortcut _squeezeShortcut = PenGestureShortcut.SqueezeDefault;

    public PenInputSettingsViewModel(Action persist)
    {
        _persist = persist;
        WeakEventManager<PenInputDiagnostics, EventArgs>.AddHandler(
            PenInputDiagnostics.Shared,
            nameof(PenInputDiagnostics.Changed),
            OnInputDiagnosticsChanged);
        UpdateInputDiagnosticsDisplayText();
    }

    public ObservableCollection<PenButtonSettingViewModel> Buttons { get; } = new();
    public bool HasButtons => Buttons.Count > 0;
    public bool HasDetectedButtons => Buttons.Any(button => button.IsDetected);
    public bool HasCustomizations => Buttons.Any(button => button.IsCustomized);

    public PenButtonSettingViewModel? LastPressed
    {
        get => _lastPressed;
        private set
        {
            if (SetProperty(ref _lastPressed, value))
            {
                RaisePropertyChanged(nameof(LastPressedDisplayName));
            }
        }
    }

    public string LastPressedDisplayName
        => _lastPressed is null ? "未收到独立侧键。手势快捷键见下方。" : _lastPressed.FriendlyName;

    public string LastExecutionDisplayText
    {
        get => _lastExecutionDisplayText;
        private set => SetProperty(ref _lastExecutionDisplayText, value);
    }

    public string InputDiagnosticsDisplayText
    {
        get => _inputDiagnosticsDisplayText;
        private set => SetProperty(ref _inputDiagnosticsDisplayText, value);
    }

    public string LastRawInputDisplay
    {
        get => _lastRawInputDisplay;
        private set => SetProperty(ref _lastRawInputDisplay, value);
    }

    public void RecordRawInput(string description)
    {
        if (!string.IsNullOrWhiteSpace(description))
        {
            LastRawInputDisplay = description;
        }
    }

    public void ResetInputDiagnostics()
    {
        PenInputDiagnostics.Shared.Reset();
        LastRawInputDisplay = "尚未收到键盘/鼠标事件。";
    }

    /// <summary>设置面板正在等待用户按下手势快捷键；此时编辑器必须暂停全局快捷键。</summary>
    public bool IsCapturingShortcut { get; set; }

    // These aliases are process-local. Settings saves keep the stored shortcuts,
    // and an explicit capture (including a cross-assignment) always has priority.
    private bool UseF9 => RemotePenMode.VoidLinkKeys && _doubleTapShortcut == PenGestureShortcut.DoubleTapDefault &&
                          !_squeezeShortcut.Matches(Key.F9, ModifierKeys.None);
    private bool UseF10 => RemotePenMode.VoidLinkKeys && _squeezeShortcut == PenGestureShortcut.SqueezeDefault &&
                           !_doubleTapShortcut.Matches(Key.F10, ModifierKeys.None);

    public string DoubleTapShortcutDisplay => UseF9 ? "F9  /  F13" : _doubleTapShortcut.ToString();
    public string SqueezeShortcutDisplay => UseF10 ? "F10  /  F14" : _squeezeShortcut.ToString();

    public string ShortcutHelp => RemotePenMode.VoidLinkKeys
        ? "双击切换橡皮，再次双击返回前一个工具。轻捏在笔尖旁打开粗细、颜色等设置。此入口默认兼容 F9 和 F10，F9 优先切换橡皮。改键后以捕获的快捷键为准。"
        : "双击切换橡皮，再次双击返回前一个工具。轻捏打开笔尖设置。默认可用 F13 / F14 或 Ctrl+Alt+E / Ctrl+Alt+S。点「按下捕获」后做对应手势即可改键。";

    public string DoubleTapShortcutText => _doubleTapShortcut.ToString();

    public string SqueezeShortcutText => _squeezeShortcut.ToString();

    public void SetDoubleTapShortcut(Key key, ModifierKeys modifiers)
    {
        if (!PenGestureShortcut.TryCreate(key, modifiers, out var shortcut))
        {
            return;
        }

        if (shortcut == _squeezeShortcut)
        {
            RecordRawInput($"双击和轻捏需要不同的快捷键。{shortcut} 已用于轻捏，原设置已保留。");
            return;
        }
        _doubleTapShortcut = shortcut;
        RecordRawInput($"双击已绑定 {shortcut}");
        RaisePropertyChanged(nameof(DoubleTapShortcutDisplay));
        RaisePropertyChanged(nameof(DoubleTapShortcutText));
        RaisePropertyChanged(nameof(SqueezeShortcutDisplay));
        _persist();
    }

    public void SetSqueezeShortcut(Key key, ModifierKeys modifiers)
    {
        if (!PenGestureShortcut.TryCreate(key, modifiers, out var shortcut))
        {
            return;
        }

        if (shortcut == _doubleTapShortcut)
        {
            RecordRawInput($"双击和轻捏需要不同的快捷键。{shortcut} 已用于双击，原设置已保留。");
            return;
        }
        _squeezeShortcut = shortcut;
        RecordRawInput($"轻捏已绑定 {shortcut}");
        RaisePropertyChanged(nameof(SqueezeShortcutDisplay));
        RaisePropertyChanged(nameof(SqueezeShortcutText));
        RaisePropertyChanged(nameof(DoubleTapShortcutDisplay));
        _persist();
    }

    public void ImportShortcuts(string? doubleTap, string? squeeze)
    {
        if (PenGestureShortcut.TryParse(doubleTap, out var parsedDoubleTap))
        {
            _doubleTapShortcut = parsedDoubleTap;
        }

        if (PenGestureShortcut.TryParse(squeeze, out var parsedSqueeze))
        {
            _squeezeShortcut = parsedSqueeze;
        }

        if (_doubleTapShortcut == _squeezeShortcut)
        {
            _squeezeShortcut = _doubleTapShortcut == PenGestureShortcut.SqueezeDefault
                ? PenGestureShortcut.DoubleTapDefault : PenGestureShortcut.SqueezeDefault;
            RecordRawInput($"旧配置的两项快捷键重复。轻捏暂用 {_squeezeShortcut}，可重新捕获。");
        }

        RaisePropertyChanged(nameof(DoubleTapShortcutDisplay));
        RaisePropertyChanged(nameof(SqueezeShortcutDisplay));
        RaisePropertyChanged(nameof(DoubleTapShortcutText));
        RaisePropertyChanged(nameof(SqueezeShortcutText));
    }

    public bool MatchesDoubleTapShortcut(Key key, ModifierKeys modifiers)
        => _doubleTapShortcut.Matches(key, modifiers);

    public bool MatchesSqueezeShortcut(Key key, ModifierKeys modifiers)
        => _squeezeShortcut.Matches(key, modifiers);

    internal PenGestureKind ResolveGesture(Key key, ModifierKeys modifiers)
    {
        // A captured shortcut always wins, even when it is the other gesture's old alias.
        if (MatchesDoubleTapShortcut(key, modifiers)) return PenGestureKind.DoubleTap;
        if (MatchesSqueezeShortcut(key, modifiers)) return PenGestureKind.Squeeze;
        if (modifiers == ModifierKeys.None)
        {
            if (key == Key.F9 && UseF9) return PenGestureKind.DoubleTap;
            if (key == Key.F10 && UseF10) return PenGestureKind.Squeeze;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            if (key == Key.E && _doubleTapShortcut == PenGestureShortcut.DoubleTapDefault)
                return PenGestureKind.DoubleTap;
            if (key == Key.S && _squeezeShortcut == PenGestureShortcut.SqueezeDefault)
                return PenGestureKind.Squeeze;
        }
        return PenGestureKind.None;
    }

    private void OnInputDiagnosticsChanged(object? sender, EventArgs e)
        => UpdateInputDiagnosticsDisplayText();

    private void UpdateInputDiagnosticsDisplayText()
        => InputDiagnosticsDisplayText = PenInputDiagnostics.Shared.Latest?.DisplayText ?? "尚未收到笔输入。";

    public void RecordExecution(string key, PenButtonDispatchResult result, string? rawName = null)
    {
        if (string.IsNullOrWhiteSpace(key) || result is null)
        {
            return;
        }

        var candidateKeys = BuildCandidateKeys(key, rawName);
        PenButtonSettingViewModel? button = null;
        foreach (var candidate in candidateKeys)
        {
            if (_byKey.TryGetValue(candidate, out button))
            {
                break;
            }
        }

        if (button is not null)
        {
            LastPressed = button;
            foreach (var candidate in Buttons)
            {
                candidate.IsLastPressed = ReferenceEquals(candidate, button);
            }
        }

        var name = button?.FriendlyName ?? PenButtonMapping.GetFriendlyName(key, rawName);
        LastExecutionDisplayText = $"{name}：{result.Message}";
        RaisePropertyChanged(nameof(LastPressedDisplayName));
    }

    public PenButtonAction Resolve(string key, string? rawName)
        => PenButtonActionRegistry.GetLegacyAction(ResolveActionId(key, rawName));

    public string ResolveActionId(string key, string? rawName, string? deviceId = null, string? scope = null)
    {
        // 同一物理按键在不同通道下原始键不同；按“物理槽位 → 键名槽位 → 原始键”
        // 的候选链查显式绑定，保证无论哪条通道派发都能命中用户配置的动作。
        // 候选键之间不得打乱既有优先级：设备级绑定 > 全局绑定 > 行设置 > 默认动作。
        var candidates = BuildCandidateKeys(key, rawName);

        foreach (var candidateKey in candidates)
        {
            if (TryGetBindingActionId(
                    PenButtonBindingIdentity.MakeKey(
                        PenButtonBindingIdentity.NormalizeScope(scope),
                        PenButtonBindingIdentity.NormalizeDeviceId(deviceId),
                        candidateKey),
                    out var deviceActionId))
            {
                return deviceActionId;
            }
        }

        foreach (var candidateKey in candidates)
        {
            if (TryGetBindingActionId(
                    PenButtonBindingIdentity.MakeKey(
                        PenButtonBindingIdentity.GlobalScope,
                        PenButtonBindingIdentity.AnyDevice,
                        candidateKey),
                    out var globalActionId))
            {
                return globalActionId;
            }
        }

        foreach (var candidateKey in candidates)
        {
            if (_byKey.TryGetValue(candidateKey, out var button))
            {
                return button.ActionId;
            }
        }

        return PenButtonMapping.ResolveDefaultActionId(key, rawName);
    }

    /// <summary>
    /// 绑定身份候选链：物理名分类 → 键值分类 → 原始键。去重且保持顺序。
    /// </summary>
    private static IReadOnlyList<string> BuildCandidateKeys(string key, string? rawName)
    {
        var candidates = new List<string>(3);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in new[]
                 {
                     PenButtonMapping.GetCanonicalButtonId(key, rawName),
                     PenButtonMapping.GetCanonicalButtonId(key, null),
                     PenButtonBindingIdentity.NormalizeButtonId(key),
                 })
        {
            if (seen.Add(candidate))
            {
                candidates.Add(candidate);
            }
        }

        return candidates;
    }

    private bool TryGetBindingActionId(string identity, out string actionId)
    {
        if (_bindings.TryGetValue(identity, out var binding))
        {
            actionId = binding.ActionId;
            return true;
        }

        actionId = string.Empty;
        return false;
    }

    public bool IsExplicitlyDisabled(string key, string? deviceId = null, string? scope = null, string? rawName = null)
    {
        var resolved = ResolveActionId(key, rawName, deviceId, scope);
        if (!string.Equals(resolved, PenButtonActionIds.None, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var candidateKey in BuildCandidateKeys(key, rawName))
        {
            if (_byKey.ContainsKey(candidateKey) ||
                _bindings.ContainsKey(PenButtonBindingIdentity.MakeKey(
                    PenButtonBindingIdentity.NormalizeScope(scope),
                    PenButtonBindingIdentity.NormalizeDeviceId(deviceId),
                    candidateKey)) ||
                _bindings.ContainsKey(PenButtonBindingIdentity.MakeKey(
                    PenButtonBindingIdentity.GlobalScope,
                    PenButtonBindingIdentity.AnyDevice,
                    candidateKey)))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsCustomized(string key, string? deviceId = null, string? scope = null, string? rawName = null)
    {
        // 解析与默认值必须用同一份按键信息，否则 rawName 缺失时默认口径不一致，
        // 会把未自定义的按键误报成自定义（或反之）。
        var actionId = ResolveActionId(key, rawName, deviceId, scope);
        var defaultActionId = PenButtonMapping.ResolveDefaultActionId(key, rawName);
        return !string.Equals(actionId, defaultActionId, StringComparison.OrdinalIgnoreCase);
    }

    public void Observe(string key, string? rawName)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var button = EnsureButton(key, rawName, isDetected: true);
        button.MarkDetected(rawName);

        foreach (var other in Buttons)
        {
            other.IsLastPressed = ReferenceEquals(other, button);
        }

        LastPressed = button;
        RaisePropertyChanged(nameof(HasDetectedButtons));
    }

    public void Observe(PenButtonInputEvent inputEvent)
    {
        Observe(inputEvent.ButtonId, inputEvent.RawName);
        var canonical = PenButtonMapping.GetCanonicalButtonId(inputEvent.ButtonId, inputEvent.RawName);
        if (_byKey.TryGetValue(canonical, out var button))
        {
            LastPressed = button;
        }
    }

    public List<PenButtonBindingEntry> Export()
    {
        var exported = _bindings.Values
            .Where(entry =>
                !string.Equals(entry.Scope, PenButtonBindingIdentity.GlobalScope, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(entry.DeviceId, PenButtonBindingIdentity.AnyDevice, StringComparison.OrdinalIgnoreCase) ||
                !_byKey.ContainsKey(entry.ButtonId))
            .Select(CloneBinding)
            .ToList();

        foreach (var button in Buttons.Where(button => button.IsCustomized))
        {
            var entry = CreateGlobalBinding(button);
            var identity = PenButtonBindingIdentity.MakeKey(entry.Scope, entry.DeviceId, entry.ButtonId);
            exported.RemoveAll(existing => string.Equals(
                PenButtonBindingIdentity.MakeKey(existing.Scope, existing.DeviceId, existing.ButtonId),
                identity,
                StringComparison.OrdinalIgnoreCase));
            exported.Add(entry);
        }

        return exported;
    }

    private static PenButtonBindingEntry CloneBinding(PenButtonBindingEntry entry)
        => new()
        {
            Scope = entry.Scope,
            DeviceId = entry.DeviceId,
            ButtonId = entry.ButtonId,
            ActionId = entry.ActionId,
            Parameters = new Dictionary<string, string>(entry.Parameters),
            Key = entry.ButtonId,
            Name = entry.Name,
            Action = PenButtonActionRegistry.GetLegacyAction(entry.ActionId).ToString(),
        };

    private static PenButtonBindingEntry CreateGlobalBinding(PenButtonSettingViewModel button)
        => new()
        {
            Scope = PenButtonBindingIdentity.GlobalScope,
            DeviceId = PenButtonBindingIdentity.AnyDevice,
            ButtonId = button.Key,
            ActionId = button.ActionId,
            Parameters = new Dictionary<string, string>(),
            Key = button.Key,
            Name = button.RawName,
            Action = button.Action.ToString(),
        };

    /*
     * The UI edits the global wildcard row. Device-specific entries remain in _bindings
     * so a reconnect cannot erase them and the data model remains extensible.
     */
    private List<PenButtonBindingEntry> ExportLegacyRows()
        => Buttons
            .Where(button => button.IsCustomized)
            .Select(button => new PenButtonBindingEntry
            {
                Scope = button.Scope,
                DeviceId = button.DeviceId,
                ButtonId = button.Key,
                ActionId = button.ActionId,
                Parameters = new Dictionary<string, string>(),
                Key = button.Key,
                Name = button.RawName,
                Action = button.Action.ToString(),
            })
            .ToList();

    public void Import(IEnumerable<PenButtonBindingEntry>? entries)
    {
        _bindings.Clear();
        foreach (var existing in Buttons)
        {
            existing.ApplyStoredActionId(existing.DefaultActionId);
        }

        var normalizedEntries = PenButtonBindingMigration.NormalizeForRuntime(
            entries,
            LogBindingMigrationMessage);
        foreach (var entry in normalizedEntries)
        {
            var identity = PenButtonBindingIdentity.MakeKey(entry.Scope, entry.DeviceId, entry.ButtonId);
            _bindings[identity] = entry;
            if (string.Equals(entry.Scope, PenButtonBindingIdentity.GlobalScope, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.DeviceId, PenButtonBindingIdentity.AnyDevice, StringComparison.OrdinalIgnoreCase))
            {
                var button = EnsureButton(entry.ButtonId, entry.Name, isDetected: false);
                button.ApplyStoredActionId(entry.ActionId);
            }
        }

        RaisePropertyChanged(nameof(HasCustomizations));
    }

    public void ResetToDefaults()
    {
        ImportShortcuts(PenGestureShortcut.DoubleTapDefault.ToString(), PenGestureShortcut.SqueezeDefault.ToString());
        _bindings.Clear();
        foreach (var button in Buttons)
        {
            button.ResetToDefault();
        }

        _persist();
        RaisePropertyChanged(nameof(HasCustomizations));
    }

    private PenButtonSettingViewModel EnsureButton(string key, string? rawName, bool isDetected)
    {
        // 行身份统一到物理槽位：stylus:GUID / wintab:barrel / stylus-name:barrelbutton
        // 都归到同一行，设置面板不再为一个物理按键出现多行“重复快捷键”。
        var normalizedKey = PenButtonMapping.GetCanonicalButtonId(key, rawName);
        if (_byKey.TryGetValue(normalizedKey, out var existing))
        {
            RegisterRawKeyAlias(key, existing);
            if (isDetected && !string.IsNullOrWhiteSpace(rawName) && string.IsNullOrWhiteSpace(existing.RawName))
            {
                existing.MarkDetected(rawName);
            }

            return existing;
        }

        var button = new PenButtonSettingViewModel(
            normalizedKey,
            rawName,
            isDetected,
            PenButtonMapping.ResolveDefaultActionId(normalizedKey, rawName),
            OnButtonActionChanged);

        _byKey[normalizedKey] = button;
        RegisterRawKeyAlias(key, button);
        Buttons.Add(button);
        RaisePropertyChanged(nameof(HasButtons));
        RaisePropertyChanged(nameof(HasDetectedButtons));
        return button;
    }

    /// <summary>
    /// 同一行再按原始键登记别名：旧代码路径（只拿得到原始键的查询）
    /// 也能找到统一后的物理按键行。
    /// </summary>
    private void RegisterRawKeyAlias(string key, PenButtonSettingViewModel button)
    {
        var rawKey = PenButtonBindingIdentity.NormalizeButtonId(key);
        if (!string.Equals(rawKey, button.Key, StringComparison.OrdinalIgnoreCase))
        {
            _byKey[rawKey] = button;
        }
    }

    private void OnButtonActionChanged(PenButtonSettingViewModel button)
    {
        var identity = PenButtonBindingIdentity.MakeKey(
            PenButtonBindingIdentity.GlobalScope,
            PenButtonBindingIdentity.AnyDevice,
            button.Key);
        if (button.IsCustomized)
        {
            _bindings[identity] = CreateGlobalBinding(button);
        }
        else
        {
            _bindings.Remove(identity);
        }

        _persist();
        RaisePropertyChanged(nameof(HasCustomizations));
    }

    private static void LogBindingMigrationMessage(string message)
    {
        if (message.Contains("duplicate binding ignored", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("invalid action ignored", StringComparison.OrdinalIgnoreCase))
        {
            DebugLog.Write(message);
            return;
        }

        DebugLog.Write(message);
    }
}
