namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 设计 token 常量：统一圆角、间距、字号，建立清晰的视觉层级体系。
/// 所有新组件使用这些常量，旧组件逐步迁移。
/// </summary>
public static class DesignTokens
{
    // 圆角等级（Radius）
    public const double RadiusSubtle = 4;    // 微妙：输入框、小徽章
    public const double RadiusSmall = 8;     // 小：按钮、标签
    public const double RadiusMedium = 12;   // 中：卡片、面板
    public const double RadiusLarge = 16;    // 大：对话框、弹窗
    public const double RadiusXLarge = 20;   // 超大：主容器、全屏面板

    // 间距等级（Spacing）——基于 4px 网格
    public const double Space1 = 4;
    public const double Space2 = 8;
    public const double Space3 = 12;
    public const double Space4 = 16;
    public const double Space5 = 20;
    public const double Space6 = 24;
    public const double Space8 = 32;
    public const double Space10 = 40;
    public const double Space12 = 48;

    // 字号层级（Typography）
    public const double FontCaption = 10;     // 说明文字、版权信息
    public const double FontBodySmall = 11;   // 次级正文
    public const double FontBody = 12;        // 正文（默认）
    public const double FontBodyLarge = 14;   // 强调正文
    public const double FontSubtitle = 16;    // 副标题
    public const double FontTitle = 18;       // 标题
    public const double FontHeading = 20;     // 页面标题
    public const double FontDisplay = 24;     // 展示标题

    // 常用组合 Padding（水平优先）
    public static string PaddingCompact => "8,6";        // 紧凑按钮
    public static string PaddingNormal => "12,8";        // 标准按钮
    public static string PaddingComfortable => "16,12";  // 舒适按钮
    public static string PaddingRelaxed => "20,14";      // 宽松按钮
}
