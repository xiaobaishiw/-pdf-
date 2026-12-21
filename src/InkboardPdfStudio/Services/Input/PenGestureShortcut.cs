using System.Windows.Input;

namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// 可配置的远程笔手势快捷键：Voidlink 绘图包把手写笔双击/轻捏映射成键盘组合时，
/// 用户在笔设置里按下同一组合即可完成捕获，不依赖固定键位。
/// </summary>
public readonly record struct PenGestureShortcut(Key Key, ModifierKeys Modifiers)
{
    public static readonly PenGestureShortcut DoubleTapDefault = new(Key.F13, ModifierKeys.None);
    public static readonly PenGestureShortcut SqueezeDefault = new(Key.F14, ModifierKeys.None);

    public bool IsValid => Key is not (Key.None or Key.System or Key.ImeProcessed or Key.DeadCharProcessed)
        && Enum.IsDefined(Key) && !IsModifierKey(Key)
        && (Modifiers & ~(ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Windows)) == 0;

    internal static Key MainKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key
    };

    public bool Matches(Key key, ModifierKeys modifiers)
        => IsValid && Key == key && Modifiers == modifiers;

    public static bool TryCreate(Key key, ModifierKeys modifiers, out PenGestureShortcut shortcut)
    {
        var candidate = new PenGestureShortcut(key, modifiers);
        if (!candidate.IsValid)
        {
            shortcut = default;
            return false;
        }

        shortcut = candidate;
        return true;
    }

    public static bool TryParse(string? text, out PenGestureShortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = ModifierKeys.None;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            var token = parts[index];
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Control;
                continue;
            }

            if (token.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= ModifierKeys.Windows;
                continue;
            }

            if (!Enum.TryParse<ModifierKeys>(token, ignoreCase: true, out var modifier) ||
                modifier is ModifierKeys.None)
            {
                return false;
            }

            modifiers |= modifier;
        }

        if (!Enum.TryParse<Key>(parts[^1], ignoreCase: true, out var key))
        {
            return false;
        }

        return TryCreate(key, modifiers, out shortcut);
    }

    public override string ToString()
    {
        var parts = new List<string>(4);
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join("+", parts);
    }

    private static bool IsModifierKey(Key key)
        => key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;
}
