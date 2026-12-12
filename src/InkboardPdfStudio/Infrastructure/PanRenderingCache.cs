using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 拖拽平移期间的渲染缓存：把复杂矢量内容（成百上千条笔迹）一次性光栅化到
/// BitmapCache，平移只做位图位移，避免 ScrollViewer 每帧重排/重绘 InkCanvas
/// （实测 1302 条笔迹时平移 35ms/帧，缓存后 9ms/帧，与空闲帧一致）。
/// 只在尺寸与像素预算内启用，超预算退回原始渲染，宁慢不崩。
/// </summary>
public static class PanRenderingCache
{
    // BitmapCache 超出 GPU 纹理上限（常见 4096）时，WPF 会只渲染缓存位图的一部分，
    // 表现为缩放/平移时内容“缺角”或边缘空白。这里把单边限制在 4096 并留出余量，
    // 超预算直接退回矢量渲染（慢一点但不会缺内容）。
    private const double MaxCachedPixelArea = 8_000_000;
    private const double MaxCachedEdge = 4096;

    /// <summary>
    /// 尝试给 <paramref name="element"/> 挂上平移缓存。<paramref name="renderScale"/>
    /// 必须等于元素最终显示比例（如白板缩放、PDF 页缩放），保证缓存位图与屏幕像素 1:1。
    /// </summary>
    public static bool TryAttach(UIElement element, double renderScale)
    {
        if (element.CacheMode is BitmapCache)
        {
            return true;
        }

        var scale = Math.Clamp(renderScale, 0.1, 8);
        var width = element.RenderSize.Width * scale;
        var height = element.RenderSize.Height * scale;
        if (width <= 0 || height <= 0 ||
            width > MaxCachedEdge || height > MaxCachedEdge ||
            width * height > MaxCachedPixelArea)
        {
            return false;
        }

        element.CacheMode = new BitmapCache(scale);
        return true;
    }

    public static void Detach(UIElement element)
    {
        if (element.CacheMode is BitmapCache)
        {
            element.CacheMode = null;
        }
    }
}
