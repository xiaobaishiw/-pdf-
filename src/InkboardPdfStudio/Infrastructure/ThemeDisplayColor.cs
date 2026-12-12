using System.Windows.Media;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 暗色模式“颜色翻转”的显示层映射：只改渲染颜色，绝不改文档存储数据。
/// 切回浅色模式时所有映射自动失效（映射以原始色为输入，天然可逆）。
///
/// 规则（与产品约定一致）：
/// 1. 白/浅色表面（白板背景等）在暗色下变纯黑；彩色/深色表面不动；
/// 2. “黑色字迹”＝软件默认黑 #111827 与纯黑 #000000（容差 ±8），只在深色
///    表面上翻成白色；其余深灰、彩色笔迹、荧光笔一律不动；
/// 3. 浅色填充（批注卡片等）变深色填充、深色文字变白；
/// 4. PDF 页面是文档本色，不参与翻转（手写墨迹因此也不在 PDF 页上翻白）。
/// </summary>
public static class ThemeDisplayColor
{
    /// <summary>软件默认笔黑（工具默认色 #111827）。</summary>
    public static readonly Color DefaultInkBlack = Color.FromRgb(0x11, 0x18, 0x27);

    /// <summary>纯黑。</summary>
    public static readonly Color PureBlack = Color.FromRgb(0x00, 0x00, 0x00);

    /// <summary>翻白后的笔迹色。</summary>
    public static readonly Color InvertedInkWhite = Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary>暗色下的浅色填充替代色（近 AppInputSurface #1B2330）。</summary>
    public static readonly Color DarkFill = Color.FromRgb(0x1B, 0x23, 0x30);

    /// <summary>暗色下的深色文字替代色（近 AppText 暗值 #F2F5F9）。</summary>
    public static readonly Color DarkThemeText = Color.FromRgb(0xF2, 0xF5, 0xF9);

    /// <summary>近黑判定容差（每通道 ±8）。</summary>
    private const byte NearBlackTolerance = 8;

    private const double LightSurfaceLuminance = 0.75;
    private const double LightFillLuminance = 0.70;
    private const double DarkTextLuminance = 0.35;
    private const double NeutralMidTextLuminance = 0.60;
    private const byte NeutralTextSpread = 60;

    /// <summary>测试专用：强制指定暗/浅色；null 时跟随 <see cref="ThemeManager.Shared"/>。</summary>
    public static bool? IsDarkOverride { get; set; }

    /// <summary>当前是否暗色主题（快捷入口；核心映射都带显式 isDark 参数便于测试）。</summary>
    public static bool IsDark => IsDarkOverride ?? ThemeManager.Shared.IsDark;

    /// <summary>感知亮度（0..1）。</summary>
    public static double Luminance(Color color)
        => ((0.299 * color.R) + (0.587 * color.G) + (0.114 * color.B)) / 255.0;

    /// <summary>
    /// 是否属于“黑色字迹”类别：软件默认黑 #111827 或纯黑 #000000（容差 ±8）。
    /// 深灰、深蓝等其他深色不算——只有默认黑色才参与翻转。
    /// </summary>
    public static bool IsInkBlack(Color color)
        => IsNearColor(color, DefaultInkBlack) || IsNearColor(color, PureBlack);

    private static bool IsNearColor(Color color, Color target)
        => Math.Abs(color.R - target.R) <= NearBlackTolerance &&
           Math.Abs(color.G - target.G) <= NearBlackTolerance &&
           Math.Abs(color.B - target.B) <= NearBlackTolerance;

    /// <summary>笔迹显示色：暗色且深色表面上的黑色字迹翻白，其余原样。</summary>
    public static Color MapInk(Color authored, bool onDarkSurface)
        => MapInk(authored, onDarkSurface, IsDark);

    public static Color MapInk(Color authored, bool onDarkSurface, bool isDark)
    {
        if (!isDark || !onDarkSurface || !IsInkBlack(authored))
        {
            return authored;
        }

        // 翻白只改 RGB，保留 alpha（笔迹透明度是独立语义）。
        return Color.FromArgb(authored.A, InvertedInkWhite.R, InvertedInkWhite.G, InvertedInkWhite.B);
    }

    /// <summary>表面显示色：暗色下的白/浅色表面变纯黑，其余原样。</summary>
    public static Color MapSurface(Color authored)
        => MapSurface(authored, IsDark);

    public static Color MapSurface(Color authored, bool isDark)
    {
        if (!isDark || Luminance(authored) <= LightSurfaceLuminance)
        {
            return authored;
        }

        return PureBlack;
    }

    /// <summary>浅色填充显示色：暗色下的浅填充变深色填充，其余原样。</summary>
    public static Color MapLightFill(Color authored)
        => MapLightFill(authored, IsDark);

    public static Color MapLightFill(Color authored, bool isDark)
    {
        if (!isDark || Luminance(authored) <= LightFillLuminance)
        {
            return authored;
        }

        return DarkFill;
    }

    /// <summary>文字显示色：暗色下的深色文字变白，其余原样。</summary>
    public static Color MapText(Color authored)
        => MapText(authored, IsDark);

    public static Color MapText(Color authored, bool isDark)
    {
        if (!isDark)
        {
            return authored;
        }

        var luminance = Luminance(authored);
        if (luminance < DarkTextLuminance)
        {
            return DarkThemeText;
        }

        // 低饱和中灰（如 #607084 这类标签色）在深色填充上对比度只有约 3:1，
        // 同样翻白；有色文字保持原色——颜色本身携带语义（红色警示、绿色成功等）。
        if (luminance < NeutralMidTextLuminance && IsNeutral(authored))
        {
            return DarkThemeText;
        }

        return authored;
    }

    /// <summary>
    /// 卡片文字自适配：亮色卡片背景 → 深色文字（保持黑字），暗色背景 → 浅色文字。
    /// 输入输出均为 #RRGGBB 十六进制字符串。
    /// </summary>
    public static string ReadableTextColorHex(string backgroundHex)
    {
        try
        {
            var background = (Color)ColorConverter.ConvertFromString(backgroundHex);
            return Luminance(background) > 0.6 ? "#18212F" : "#F2F5F9";
        }
        catch (FormatException)
        {
            return "#18212F";
        }
    }

    /// <summary>低饱和（中性）颜色：R/G/B 极差足够小，视觉上无明显色相。</summary>
    private static bool IsNeutral(Color color)
    {
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        var min = Math.Min(color.R, Math.Min(color.G, color.B));
        return (max - min) <= NeutralTextSpread;
    }

    /// <summary>装饰/描边显示色：暗色下近黑的描边翻浅、近白的描边变深。</summary>
    public static Color MapBorder(Color authored)
        => MapBorder(authored, IsDark);

    public static Color MapBorder(Color authored, bool isDark)
    {
        if (!isDark)
        {
            return authored;
        }

        if (IsInkBlack(authored) || Luminance(authored) < DarkTextLuminance)
        {
            return DarkThemeText;
        }

        if (Luminance(authored) > LightSurfaceLuminance)
        {
            return DarkFill;
        }

        return authored;
    }
}
