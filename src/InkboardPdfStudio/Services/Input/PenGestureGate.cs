using System.Diagnostics;

namespace InkboardPdfStudio.Services.Input;

/// <summary>One logical action when a shortcut and a button report the same gesture.
/// Independent gestures and two intentional presses on the same channel still work.</summary>
internal sealed class PenGestureGate
{
    private readonly (string? Source, long At)[] _edges = new (string?, long)[3];

    internal bool Accept(PenGestureKind kind, string source, long now, bool repeat = false)
    {
        if (repeat || kind == PenGestureKind.None) return false;
        ref var last = ref _edges[(int)kind];
        if (last.Source is not null && last.Source != source && now >= last.At &&
            Stopwatch.GetElapsedTime(last.At, now).TotalMilliseconds <= 80) return false;
        last = (source, now);
        return true;
    }

    internal void Clear() => Array.Clear(_edges);
}
