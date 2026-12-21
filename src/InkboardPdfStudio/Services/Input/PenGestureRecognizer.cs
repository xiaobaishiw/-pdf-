namespace InkboardPdfStudio.Services.Input;

public enum PenGestureKind
{
    None,
    DoubleTap,
    Squeeze,
}

public sealed record PenGestureResult(PenGestureKind Kind, PenButtonInputEvent Input)
{
    public static PenGestureResult None(PenButtonInputEvent input) => new(PenGestureKind.None, input);
}

/// <summary>
/// Recognizes gestures from a button stream that has already been de-duplicated across
/// Windows input sources. It deliberately does not inspect ordinary mouse clicks.
/// </summary>
public sealed class PenGestureRecognizer
{
    private readonly TimeSpan _doubleTapWindow;
    private readonly double _maximumMovement;
    private readonly Dictionary<string, PendingTap> _pending = new(StringComparer.OrdinalIgnoreCase);

    private sealed record PendingTap(DateTimeOffset UpTimestamp, double X, double Y);
    private readonly HashSet<string> _pressed = new(StringComparer.OrdinalIgnoreCase);

    public PenGestureRecognizer(
        TimeSpan? doubleTapWindow = null,
        double maximumMovement = 36)
    {
        _doubleTapWindow = doubleTapWindow ?? TimeSpan.FromMilliseconds(360);
        _maximumMovement = Math.Max(1, maximumMovement);
    }

    public PenGestureResult Observe(PenButtonInputEvent input, double x = 0, double y = 0)
    {
        ArgumentNullException.ThrowIfNull(input);
        var key = PenButtonBindingIdentity.MakeKey("gesture", input.DeviceId, input.ButtonId);

        var named = NamedGesture(input);
        if (named != PenGestureKind.None)
        {
            if (input.Phase == PenButtonPhase.Up) _pressed.Remove(key);
            return input.Phase == PenButtonPhase.Down && _pressed.Add(key)
                ? new PenGestureResult(named, input) : PenGestureResult.None(input);
        }

        if (input.Phase == PenButtonPhase.Down)
        {
            _pressed.Add(key);
            return PenGestureResult.None(input);
        }

        if (input.Phase != PenButtonPhase.Up || !_pressed.Remove(key))
        {
            return PenGestureResult.None(input);
        }

        if (_pending.TryGetValue(key, out var previous))
        {
            var elapsed = input.Timestamp - previous.UpTimestamp;
            var distance = Math.Sqrt(Math.Pow(x - previous.X, 2) + Math.Pow(y - previous.Y, 2));
            _pending.Remove(key);
            if (elapsed >= TimeSpan.Zero && elapsed <= _doubleTapWindow && distance <= _maximumMovement)
            {
                return new PenGestureResult(PenGestureKind.DoubleTap, input);
            }
        }

        _pending[key] = new PendingTap(input.Timestamp, x, y);
        Prune(input.Timestamp);
        return PenGestureResult.None(input);
    }

    public void Cancel(string? deviceId = null, string? buttonId = null)
    {
        if (deviceId is null && buttonId is null)
        {
            _pending.Clear();
            _pressed.Clear();
            return;
        }

        var key = PenButtonBindingIdentity.MakeKey("gesture", deviceId, buttonId);
        _pending.Remove(key);
        _pressed.Remove(key);
    }

    internal static PenGestureKind NamedGesture(PenButtonInputEvent input)
        => IsSqueezeName(input.RawName) || IsSqueezeName(input.ButtonId)
            ? PenGestureKind.Squeeze
            : IsDoubleTapName(input.RawName) || IsDoubleTapName(input.ButtonId)
                ? PenGestureKind.DoubleTap : PenGestureKind.None;

    private void Prune(DateTimeOffset now)
    {
        foreach (var entry in _pending.ToArray())
        {
            if (now - entry.Value.UpTimestamp > _doubleTapWindow)
            {
                _pending.Remove(entry.Key);
            }
        }
    }

    private static bool IsSqueezeName(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
           (value.Contains("squeeze", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("pinch", StringComparison.OrdinalIgnoreCase));

    private static bool IsDoubleTapName(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
           (value.Contains("doubletap", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("double tap", StringComparison.OrdinalIgnoreCase));
}
