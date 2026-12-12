using System.Windows.Input;

namespace InkboardPdfStudio.Services.Input;

public enum PenButtonPhase
{
    Down,
    Up,
    Repeat,
    Long,
}

/// <summary>
/// Device-layer event. UI controls and action handlers must not depend on WPF's raw
/// StylusButtonEventArgs or promoted mouse events.
/// </summary>
public sealed record PenButtonInputEvent(
    string DeviceId,
    string ButtonId,
    PenButtonPhase Phase,
    DateTimeOffset Timestamp,
    ModifierKeys Modifiers,
    string? RawName = null,
    bool IsPromotedMouseEvent = false)
{
    public string Scope => PenButtonBindingIdentity.GlobalScope;
}

public static class PenButtonBindingIdentity
{
    public const string GlobalScope = "global";
    public const string AnyDevice = "*";

    public static string NormalizeScope(string? scope)
        => string.IsNullOrWhiteSpace(scope) ? GlobalScope : scope.Trim().ToLowerInvariant();

    public static string NormalizeDeviceId(string? deviceId)
        => string.IsNullOrWhiteSpace(deviceId) ? AnyDevice : deviceId.Trim();

    public static string NormalizeButtonId(string? buttonId)
        => string.IsNullOrWhiteSpace(buttonId) ? "stylus:unknown" : buttonId.Trim();

    public static string MakeKey(string? scope, string? deviceId, string? buttonId)
        => $"{NormalizeScope(scope)}\u001f{NormalizeDeviceId(deviceId)}\u001f{NormalizeButtonId(buttonId)}";
}
