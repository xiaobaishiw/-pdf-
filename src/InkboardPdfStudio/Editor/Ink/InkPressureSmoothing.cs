using System.Windows.Ink;
using System.Windows.Input;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// 标准模式保留 (1,2,1) 中心平滑。远程模式只参考前一原始样本，
/// 及时响应压力突变。两种模式都保留首末压力和原始位置。
/// </summary>
public static class InkPressureSmoothing
{
    private const double MinimumVariation = 0.01;

    // Two real samples, no look-ahead or recursively accumulated lag. Suppress
    // alternating noise near a level, preserve deliberate large pressure steps.
    internal static float Respond(float previous, float current)
    {
        float delta = previous - current;
        if (!float.IsFinite(delta) || current is <= 0.01f or >= 0.99f || Math.Abs(delta) >= .12f)
            return current;
        return current + Math.Clamp(.32f * delta, -.015f, .015f);
    }

    public static bool Apply(Stroke stroke) => Apply(stroke, responsive: false);

    internal static bool CanSmooth(Stroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        if (stroke.DrawingAttributes.IgnorePressure || stroke.DrawingAttributes.IsHighlighter)
        {
            return false;
        }

        var source = stroke.StylusPoints;
        if (source.Count < 4)
        {
            return false;
        }

        var minimum = float.MaxValue;
        var maximum = float.MinValue;
        for (var index = 0; index < source.Count; index++)
        {
            var pressure = Math.Clamp(source[index].PressureFactor, 0f, 1f);
            minimum = Math.Min(minimum, pressure);
            maximum = Math.Max(maximum, pressure);
            if (maximum - minimum >= MinimumVariation) return true;
        }
        return false;
    }

    public static bool Apply(Stroke stroke, bool responsive)
    {
        if (!CanSmooth(stroke)) return false;
        var source = stroke.StylusPoints;

        // Read from the unmodified source and publish once. Copying the original
        // StylusPoint preserves tilt, packet metadata and both endpoints.
        var updated = new StylusPointCollection(source.Description, source.Count);
        updated.Add(source[0]);
        for (var index = 1; index < source.Count - 1; index++)
        {
            var point = source[index];
            point.PressureFactor = responsive
                ? Respond(source[index - 1].PressureFactor, point.PressureFactor)
                : (float)((source[index - 1].PressureFactor * 0.25) +
                          (point.PressureFactor * 0.5) +
                          (source[index + 1].PressureFactor * 0.25));
            updated.Add(point);
        }

        updated.Add(source[^1]);
        stroke.StylusPoints = updated;
        return true;
    }
}
