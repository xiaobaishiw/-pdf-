using System.Windows.Input;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 数位板书写体验优化：压感曲线、笔尖响应、线条质量调优。
/// </summary>
public static class StylusResponseCurve
{
    // 压感响应曲线参数
    private const double LightPressureThreshold = 0.15;      // 轻压门槛（低于此值视为悬停）
    private const double NormalPressureCenter = 0.50;        // 正常压力中心点
    private const double HeavyPressureThreshold = 0.85;      // 重压门槛（高于此值达到最大粗细）
    
    // 曲线增益系数
    private const double LightGain = 1.8;                    // 轻压段增益（让浅笔触更明显）
    private const double MidGain = 1.2;                      // 中压段增益
    private const double HeavyCompression = 0.9;             // 重压段压缩（避免过粗）

    /// <summary>
    /// 优化的压感响应曲线：S型曲线，轻压段灵敏、中压段线性、重压段压缩。
    /// 输入原始压力值 [0.0-1.0]，输出调整后的响应值 [0.0-1.0]。
    /// </summary>
    public static double ApplyCurve(double rawPressure)
    {
        // 悬停/极轻笔触保持最小值
        if (rawPressure < LightPressureThreshold)
        {
            return rawPressure * LightGain;
        }

        // 轻压段（0.15-0.50）：增益放大，提升手写灵敏度
        if (rawPressure < NormalPressureCenter)
        {
            var normalizedLight = (rawPressure - LightPressureThreshold) / (NormalPressureCenter - LightPressureThreshold);
            var boosted = Math.Pow(normalizedLight, 0.75) * LightGain;  // 0.75次幂：轻压更敏感
            return LightPressureThreshold * LightGain + boosted * (NormalPressureCenter - LightPressureThreshold);
        }

        // 中压段（0.50-0.85）：接近线性，符合自然书写习惯
        if (rawPressure < HeavyPressureThreshold)
        {
            var normalizedMid = (rawPressure - NormalPressureCenter) / (HeavyPressureThreshold - NormalPressureCenter);
            var adjusted = normalizedMid * MidGain;
            return NormalPressureCenter + adjusted * (HeavyPressureThreshold - NormalPressureCenter);
        }

        // 重压段（0.85-1.0）：压缩响应，避免笔画过粗失控
        var normalizedHeavy = (rawPressure - HeavyPressureThreshold) / (1.0 - HeavyPressureThreshold);
        var compressed = Math.Pow(normalizedHeavy, 1.3) * HeavyCompression;  // 1.3次幂：重压收窄
        return HeavyPressureThreshold + compressed * (1.0 - HeavyPressureThreshold);
    }

    /// <summary>
    /// 根据压感和基础粗细计算实际笔触宽度。
    /// 采用非线性映射：0.6倍基础宽度（轻压）→ 2.2倍基础宽度（重压），动态范围约3.7倍。
    /// </summary>
    public static double CalculateStrokeWidth(double baseThickness, double adjustedPressure)
    {
        const double minWidthRatio = 0.6;   // 最轻笔触为基础宽度的60%
        const double maxWidthRatio = 2.2;   // 最重笔触为基础宽度的220%
        
        var range = maxWidthRatio - minWidthRatio;
        var ratio = minWidthRatio + (adjustedPressure * range);
        return baseThickness * ratio;
    }

    /// <summary>
    /// 检测输入设备是否为压感笔（数位板/触控笔），排除鼠标/触摸。
    /// </summary>
    public static bool IsPressureSensitiveStylus(StylusDevice? device)
    {
        if (device is null)
        {
            return false;
        }

        // 检查是否支持压力
        if (!device.StylusButtons.Any(b => b.StylusButtonState != StylusButtonState.Up))
        {
            // 真实数位笔通常有侧键；触摸/鼠标没有
        }

        return device.TabletDevice?.Type == TabletDeviceType.Stylus;
    }

    /// <summary>
    /// 为快速书写优化笔迹采样：根据速度自适应调整平滑强度。
    /// 慢速（精细控制）→ 强平滑；快速（流畅书写）→ 弱平滑，保留笔势。
    /// </summary>
    public static bool ShouldApplyAggressiveSmoothing(double velocity)
    {
        const double slowWritingThreshold = 150.0;   // 像素/秒，低于此值视为慢速精描
        return velocity < slowWritingThreshold;
    }

    /// <summary>
    /// 计算两点间的书写速度（像素/秒）。
    /// </summary>
    public static double CalculateVelocity(System.Windows.Point p1, System.Windows.Point p2, double deltaTimeMs)
    {
        if (deltaTimeMs <= 0)
        {
            return 0;
        }

        var dx = p2.X - p1.X;
        var dy = p2.Y - p1.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        return distance / (deltaTimeMs / 1000.0);
    }
}
