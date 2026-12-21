namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// 软件内可分配给数位笔按键的动作。
/// </summary>
public enum PenButtonAction
{
    None,
    SelectionGesture,
    Eraser,
    Select,
    Lasso,
    Undo,
    Redo,
    RightClick,
    OpenToolSettings,
    ToggleEraser,
}

/// <summary>
/// 下拉列表中显示的一个动作选项。
/// </summary>
public sealed record PenButtonOption(PenButtonAction Action, string Label, string Hint)
{
    public string ActionId => PenButtonActionRegistry.GetActionId(Action);
}

/// <summary>
/// 软件内置的“通用数位板驱动”：识别数位笔上报的每一个按键，并把按键映射为软件内动作。
/// 这样即使厂商驱动不提供可绑定的功能（例如 Wacom 侧键被固定在“右键单击”），
/// 也可以在软件内重新指定该按键的行为。
/// </summary>
public static class PenButtonMapping
{
    /// <summary>驱动把笔按键映射成鼠标右键时使用的虚拟键。</summary>
    public const string RightClickKey = "pen:right-click";

    /// <summary>驱动把笔按键映射成鼠标中键时使用的虚拟键。</summary>
    public const string MiddleClickKey = "pen:middle-click";

    /// <summary>物理按键槽位（跨输入通道统一后的绑定身份）。</summary>
    public const string CanonicalTipId = "pen:tip";
    public const string CanonicalEraserId = "pen:eraser";
    public const string CanonicalSide1Id = "pen:side1";
    public const string CanonicalSide2Id = "pen:side2";

    private const string StylusKeyPrefix = "stylus:";
    private const string StylusNameKeyPrefix = "stylus-name:";

    public static IReadOnlyList<PenButtonOption> Options { get; } =
        PenButtonActionRegistry.Options
            .Select(definition => new PenButtonOption(definition.LegacyAction, definition.Label, definition.Hint))
            .ToArray();

    public static PenButtonAction ParseAction(string? value)
        => TryParseAction(value, out var action) ? action : PenButtonAction.None;

    /// <summary>
    /// 严格解析配置动作。解析失败时返回 false，调用方可以记录无效配置，
    /// 而不会把损坏配置误当成用户主动选择的“无操作”。
    /// </summary>
    public static bool TryParseAction(string? value, out PenButtonAction action)
    {
        if (PenButtonActionRegistry.TryMigrateActionId(value, out var actionId))
        {
            action = PenButtonActionRegistry.GetLegacyAction(actionId);
            return true;
        }

        action = PenButtonAction.None;
        return false;
    }

    public static bool TryParseActionId(string? value, out string actionId)
        => PenButtonActionRegistry.TryMigrateActionId(value, out actionId);

    public static string GetActionId(PenButtonAction action)
        => PenButtonActionRegistry.GetActionId(action);

    public static string GetActionLabel(PenButtonAction action)
        => PenButtonActionRegistry.GetLabel(GetActionId(action));

    public static string GetActionHint(PenButtonAction action)
        => PenButtonActionRegistry.GetHint(GetActionId(action));

    /// <summary>
    /// 按键键值优先使用驱动上报的 GUID（同一支笔稳定不变），没有 GUID 时退回到归一化名称。
    /// </summary>
    public static string BuildStylusButtonKey(Guid? buttonGuid, string? rawName)
    {
        if (buttonGuid is { } guid && guid != Guid.Empty)
        {
            return $"{StylusKeyPrefix}{guid:D}";
        }

        var normalized = NormalizeButtonName(rawName);
        return normalized.Length > 0 ? $"{StylusNameKeyPrefix}{normalized}" : "stylus:unknown";
    }

    /// <summary>
    /// WinTab（驱动原生通道）按键键值：驱动上报的按钮名本身跨会话稳定
    /// （实测 Wacom 上报 tip/barrel/barrel 2），按归一化名生成键。
    /// </summary>
    public static string BuildWinTabButtonKey(string? rawName)
    {
        var normalized = NormalizeButtonName(rawName);
        return normalized.Length > 0 ? $"wintab:{normalized}" : "wintab:unknown";
    }

    public static string NormalizeButtonName(string? rawName)
        => string.Concat((rawName ?? string.Empty).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    public static bool IsVirtualMouseKey(string? key)
        => string.Equals(key, RightClickKey, StringComparison.OrdinalIgnoreCase) ||
           string.Equals(key, MiddleClickKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 同一物理按键在不同输入通道下会得到完全不同的原始键：
    /// WPF StylusButton=stylus:GUID/stylus-name:名、WM_POINTER/WinTab=wintab:名、
    /// 驱动提升鼠标=pen:right-click/pen:middle-click。设置面板若按原始键存绑定、
    /// 派发时又按“赢得跨源去重的那条通道”的原始键查绑定，两边一旦不是同一通道，
    /// 用户配置的动作就会静默失效、落回默认动作——表现为“某个快捷键不产生作用”。
    /// 因此绑定身份必须统一到“物理槽位”：笔尖/笔尾/侧键1/侧键2。
    /// </summary>
    public static string GetCanonicalButtonId(string? key, string? rawName)
    {
        // 物理按钮名优先：提升鼠标事件也可能带着被按下的物理侧键名，
        // 此时应回到物理槽位，让侧键绑定优先于提升键绑定命中。
        var slot = ClassifySlot(rawName);
        if (slot is not null)
        {
            return GetSlotId(slot.Value);
        }

        if (IsVirtualMouseKey(key))
        {
            // 无物理名的提升键本身就是稳定身份，保持原样。
            return key!;
        }

        slot = ClassifySlot(ExtractNameFromKey(key));
        return slot is not null ? GetSlotId(slot.Value) : PenButtonBindingIdentity.NormalizeButtonId(key);
    }

    private enum ButtonSlot
    {
        Tip,
        Eraser,
        Side1,
        Side2,
    }

    private static string GetSlotId(ButtonSlot slot)
        => slot switch
        {
            ButtonSlot.Tip => CanonicalTipId,
            ButtonSlot.Eraser => CanonicalEraserId,
            ButtonSlot.Side2 => CanonicalSide2Id,
            _ => CanonicalSide1Id,
        };

    /// <summary>
    /// 确定是“笔尖开关”的名字：只有这些才归入笔尖槽位。
    /// 驱动还会上报 Tip Button 2 / Tip Switch 2 这类“带序号”的名字，
    /// 那是侧键——绝不能并进笔尖，否则设置面板永远只识别到笔尖。
    /// </summary>
    public static bool IsDefiniteTipButton(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return false;
        }

        var normalized = NormalizeButtonName(rawName);
        return normalized is "tip" or "tipswitch" or "tippen";
    }

    private static ButtonSlot? ClassifySlot(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (IsDefiniteTipButton(name))
        {
            return ButtonSlot.Tip;
        }

        if (name.Contains("Eraser", StringComparison.OrdinalIgnoreCase))
        {
            return ButtonSlot.Eraser;
        }

        // 带序号的按键名（Tip Button 2 / Barrel Button 2 / barrel 2 …）按序号定槽，
        // 这是“笔尖变体命名”与“普通侧键命名”两种驱动约定的公共交集。
        var trailingNumber = GetTrailingNumber(name);
        if (LooksLikeButtonName(name))
        {
            if (trailingNumber == 2)
            {
                return ButtonSlot.Side2;
            }

            if (trailingNumber >= 3)
            {
                // 第三个及以后的按键没有槽位语义：保留独立身份，绝不与其它按键合并。
                return null;
            }
        }

        if (IsSecondSideButton(name))
        {
            return ButtonSlot.Side2;
        }

        if (IsSideButton(name))
        {
            return ButtonSlot.Side1;
        }

        // “Tip Button 1”这类既可能是笔尖也可能是指定键：不合并、不冒充笔尖。
        return null;
    }

    /// <summary>名字尾部的序号（无序号返回 0）。GUID 十六进制串不含按钮族词，不会走到这里。</summary>
    private static int GetTrailingNumber(string name)
    {
        var end = name.Length;
        var start = end;
        while (start > 0 && char.IsDigit(name[start - 1]))
        {
            start--;
        }

        return start == end
            ? 0
            : int.TryParse(name[start..end], out var value) ? value : 0;
    }

    /// <summary>名字是否像“按键族”命名（button/switch/barrel…）；用于排除 GUID 等十六进制串。</summary>
    private static bool LooksLikeButtonName(string name)
        => name.Contains("Button", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Switch", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Barrel", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Side", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Auxiliary", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("XButton", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Middle", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Select", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("Secondary", StringComparison.OrdinalIgnoreCase);

    /// <summary>从原始键里取出可分类的名字段（stylus-name:/wintab: 前缀之后的部分）。</summary>
    private static string? ExtractNameFromKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (var prefix in new[] { StylusNameKeyPrefix, "wintab:", StylusKeyPrefix })
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return key[prefix.Length..];
            }
        }

        return key;
    }

    /// <summary>
    /// 未自定义时的默认动作，保持与历史行为一致：
    /// 笔侧键 1（靠笔尖）= 按住临时橡皮擦；笔侧键 2（上）= 选择/套索手势；驱动右键/中键 = 选择/套索手势。
    /// 统一按物理槽位判定，rawName 缺失时也能从键值分类，保证各处比较口径一致。
    /// </summary>
    public static PenButtonAction ResolveDefaultAction(string key, string? rawName)
    {
        if (IsVirtualMouseKey(key))
        {
            return PenButtonAction.SelectionGesture;
        }

        return GetCanonicalButtonId(key, rawName) switch
        {
            CanonicalTipId or CanonicalEraserId => PenButtonAction.None,
            CanonicalSide1Id => PenButtonAction.Eraser,
            CanonicalSide2Id => PenButtonAction.SelectionGesture,
            _ => PenButtonAction.None,
        };
    }

    public static string ResolveDefaultActionId(string key, string? rawName)
        => GetActionId(ResolveDefaultAction(key, rawName));

    public static bool IsTipButton(string? rawName)
        => !string.IsNullOrWhiteSpace(rawName) &&
           (rawName.Contains("Tip", StringComparison.OrdinalIgnoreCase) ||
            rawName.Contains("Eraser", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Voidlink/驱动把 Apple Pencil 轻捏映射成独立笔按键时，常见名称含
    /// squeeze/pinch/squeezeGesture。仅按名称识别，不从普通侧键推断。
    /// </summary>
    public static bool IsSqueezeButton(string? key, string? rawName)
    {
        foreach (var candidate in new[] { rawName, ExtractNameFromKey(key) })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (candidate.Contains("Squeeze", StringComparison.OrdinalIgnoreCase) ||
                candidate.Contains("Pinch", StringComparison.OrdinalIgnoreCase) ||
                candidate.Contains("SqueezeGesture", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsSideButton(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName) || IsTipButton(rawName))
        {
            return false;
        }

        // 驱动（WinTab 通道实测）上报小写名（barrel/barrel 2），必须忽略大小写。
        return rawName.Contains("Barrel", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Side", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Secondary", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Auxiliary", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("XButton", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Button", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Middle", StringComparison.OrdinalIgnoreCase) ||
               rawName.Contains("Select", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSecondSideButton(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return false;
        }

        var normalized = NormalizeButtonName(rawName);
        return normalized.Contains("barrelbutton2", StringComparison.Ordinal) ||
               normalized.Contains("sidebutton2", StringComparison.Ordinal) ||
               normalized.Contains("auxiliary2", StringComparison.Ordinal) ||
               normalized.Contains("xbutton2", StringComparison.Ordinal) ||
               normalized.Contains("button2", StringComparison.Ordinal) ||
               normalized.Contains("barrel2", StringComparison.Ordinal) ||
               normalized.Contains("right", StringComparison.Ordinal) ||
               normalized.Contains("middle", StringComparison.Ordinal) ||
               normalized.Contains("select", StringComparison.Ordinal);
    }

    /// <summary>面向用户显示的按键名称。</summary>
    public static string GetFriendlyName(string key, string? rawName)
    {
        if (string.Equals(key, RightClickKey, StringComparison.OrdinalIgnoreCase))
        {
            return "笔上按键（驱动发送“右键单击”）";
        }

        if (string.Equals(key, MiddleClickKey, StringComparison.OrdinalIgnoreCase))
        {
            return "笔上按键（驱动发送“鼠标中键”）";
        }

        // 显示名跟槽位判定走，与绑定身份同一套口径：
        // “Tip Button 2”这类带序号名会显示为侧键而不是冒充笔尖。
        var slot = ClassifySlot(rawName) ?? ClassifySlot(ExtractNameFromKey(key));
        if (slot is not null)
        {
            return slot switch
            {
                ButtonSlot.Tip => "笔尖",
                ButtonSlot.Eraser => "笔尾橡皮擦",
                ButtonSlot.Side2 => "笔侧键 2（上）",
                _ => "笔侧键 1（下）",
            };
        }

        return string.IsNullOrWhiteSpace(rawName) ? "未命名按键" : rawName;
    }

    /// <summary>驱动原始名称与键值，便于用户和厂商驱动设置对照。</summary>
    public static string GetTechnicalName(string key, string? rawName)
    {
        var identity = key.StartsWith(StylusKeyPrefix, StringComparison.OrdinalIgnoreCase)
            ? key[StylusKeyPrefix.Length..]
            : key;

        return string.IsNullOrWhiteSpace(rawName) ? identity : $"{rawName} · {identity}";
    }
}





