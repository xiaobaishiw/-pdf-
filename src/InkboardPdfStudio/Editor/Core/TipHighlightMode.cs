namespace InkboardPdfStudio.Editor.Core;

/// <summary>笔尖高亮的显示模式。</summary>
public enum TipHighlightMode
{
    /// <summary>空心定位圆环（原有行为）。</summary>
    Ring,

    /// <summary>按笔迹粗细绘制的笔尖圆点：带最小显示尺寸与白色描边。</summary>
    Tip,
}
