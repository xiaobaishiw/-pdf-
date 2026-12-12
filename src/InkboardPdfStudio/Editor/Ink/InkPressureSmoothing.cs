using System.Windows.Ink;
using System.Windows.Input;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// 对已收集笔迹的压力序列做轻量中心平滑：Voidlink/远程笔透传的压力采样往往
/// 阶梯明显，直接驱动线宽会出现粗细抖动。窗口 (1,2,1) 只平滑中间点，
/// 保留首末压力，避免起笔/收笔形态被改变。
/// </summary>
public static class InkPressureSmoothing
{
    private const double MinimumVariation = 0.01;

    public static bool Apply(Stroke stroke)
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

        var pressures = new float[source.Count];
        var minimum = float.MaxValue;
        var maximum = float.MinValue;
        for (var index = 0; index < source.Count; index++)
        {
            var pressure = Math.Clamp(source[index].PressureFactor, 0f, 1f);
            pressures[index] = pressure;
            minimum = Math.Min(minimum, pressure);
            maximum = Math.Max(maximum, pressure);
        }

        // 恒定压力（鼠标/机关笔/成形结果）没有可平滑的内容，保持原样。
        if (maximum - minimum < MinimumVariation)
        {
            return false;
        }

        var smoothed = new float[pressures.Length];
        smoothed[0] = pressures[0];
        smoothed[^1] = pressures[^1];
        for (var index = 1; index < pressures.Length - 1; index++)
        {
            smoothed[index] = (float)Math.Clamp(
                (pressures[index - 1] * 0.25) + (pressures[index] * 0.5) + (pressures[index + 1] * 0.25),
                0,
                1);
        }

        var updated = new StylusPointCollection(source.Description);
        for (var index = 0; index < source.Count; index++)
        {
            var point = source[index];
            point.PressureFactor = smoothed[index];
            updated.Add(point);
        }

        stroke.StylusPoints = updated;
        return true;
    }
}
