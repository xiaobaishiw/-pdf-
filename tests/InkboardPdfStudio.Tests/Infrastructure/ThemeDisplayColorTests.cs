using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class ThemeDisplayColorTests
{
    public static void Run()
    {
        try
        {
            IsInkBlack_ShouldMatchDefaultAndPureBlackOnly();
            MapInk_ShouldInvertBlackInkOnDarkSurfacesOnly();
            MapInk_ShouldPreserveOpacityAlpha();
            MapSurface_ShouldFlipLightSurfacesToBlackInDarkMode();
            MapLightFillAndText_ShouldAdaptCardsInDarkMode();
            MapText_ShouldFlipNeutralMidGraysButKeepColoredText();
            MapBorder_ShouldAdaptBothEnds();
            Mapping_ShouldBeIdentityInLightMode();
            StrokeAuthoredColor_ShouldRoundTripThroughIsfAndClone();
        }
        finally
        {
            ThemeDisplayColor.IsDarkOverride = null;
        }
    }

    private static void IsInkBlack_ShouldMatchDefaultAndPureBlackOnly()
    {
        TestAssert.True(ThemeDisplayColor.IsInkBlack(ThemeDisplayColor.DefaultInkBlack), "软件默认黑 #111827 属于黑色字迹类别。");
        TestAssert.True(ThemeDisplayColor.IsInkBlack(ThemeDisplayColor.PureBlack), "纯黑 #000000 属于黑色字迹类别。");
        TestAssert.True(ThemeDisplayColor.IsInkBlack(Color.FromRgb(0x14, 0x1B, 0x2A)), "容差 ±8 内的近黑应视为黑色字迹。");
        TestAssert.True(!ThemeDisplayColor.IsInkBlack(Color.FromRgb(0x20, 0x27, 0x36)), "容差外的深色不算黑色字迹。");
        TestAssert.True(!ThemeDisplayColor.IsInkBlack(Color.FromRgb(0x33, 0x33, 0x33)), "深灰不参与翻转。");
        TestAssert.True(!ThemeDisplayColor.IsInkBlack(Color.FromRgb(0xDC, 0x26, 0x26)), "彩色笔迹不参与翻转。");
    }

    private static void MapInk_ShouldInvertBlackInkOnDarkSurfacesOnly()
    {
        var authored = ThemeDisplayColor.DefaultInkBlack;
        AssertColor(ThemeDisplayColor.InvertedInkWhite,
            ThemeDisplayColor.MapInk(authored, onDarkSurface: true, isDark: true),
            "暗色深色表面上的黑色字迹应翻白。");
        AssertColor(authored,
            ThemeDisplayColor.MapInk(authored, onDarkSurface: false, isDark: true),
            "浅色表面（如 PDF 白纸）上不翻笔迹。");
        AssertColor(authored,
            ThemeDisplayColor.MapInk(authored, onDarkSurface: true, isDark: false),
            "浅色主题下笔迹保持原色。");

        var red = Color.FromRgb(0xDC, 0x26, 0x26);
        AssertColor(red, ThemeDisplayColor.MapInk(red, onDarkSurface: true, isDark: true), "彩色笔迹不翻转。");

        var highlighter = Color.FromRgb(0xFA, 0xCC, 0x15);
        AssertColor(highlighter, ThemeDisplayColor.MapInk(highlighter, onDarkSurface: true, isDark: true), "荧光笔不翻转。");
    }

    private static void MapInk_ShouldPreserveOpacityAlpha()
    {
        var semiTransparentBlack = Color.FromArgb(128, 0x11, 0x18, 0x27);
        var mapped = ThemeDisplayColor.MapInk(semiTransparentBlack, onDarkSurface: true, isDark: true);
        TestAssert.Equal((byte)128, mapped.A, "翻白后应保留笔迹透明度。");
        TestAssert.Equal((byte)255, mapped.R);
        TestAssert.Equal((byte)255, mapped.G);
        TestAssert.Equal((byte)255, mapped.B);
    }

    private static void MapSurface_ShouldFlipLightSurfacesToBlackInDarkMode()
    {
        var light = Color.FromRgb(0xF9, 0xFA, 0xFC);
        AssertColor(ThemeDisplayColor.PureBlack, ThemeDisplayColor.MapSurface(light, isDark: true), "暗色下白/浅色表面变纯黑。");
        AssertColor(light, ThemeDisplayColor.MapSurface(light, isDark: false), "浅色主题下表面原样。");

        var colored = Color.FromRgb(0xEE, 0xF7, 0xF4);
        // 浅绿的亮度高于阈值，同属“浅色背景”类别，同样翻黑。
        AssertColor(ThemeDisplayColor.PureBlack, ThemeDisplayColor.MapSurface(colored, isDark: true), "浅色背景翻黑。");

        var deep = Color.FromRgb(0x31, 0x41, 0x55);
        AssertColor(deep, ThemeDisplayColor.MapSurface(deep, isDark: true), "深色背景不动。");
    }

    private static void MapLightFillAndText_ShouldAdaptCardsInDarkMode()
    {
        var lightFill = Color.FromRgb(0xFF, 0xFD, 0xF4);
        AssertColor(ThemeDisplayColor.DarkFill, ThemeDisplayColor.MapLightFill(lightFill, isDark: true), "暗色下浅色卡片填充变深。");
        AssertColor(lightFill, ThemeDisplayColor.MapLightFill(lightFill, isDark: false), "浅色主题卡片填充原样。");

        var darkFill = Color.FromRgb(0x31, 0x41, 0x55);
        AssertColor(darkFill, ThemeDisplayColor.MapLightFill(darkFill, isDark: true), "深色卡片填充不动。");

        var darkText = Color.FromRgb(0x25, 0x31, 0x42);
        AssertColor(ThemeDisplayColor.DarkThemeText, ThemeDisplayColor.MapText(darkText, isDark: true), "暗色下深色文字变白。");
        AssertColor(darkText, ThemeDisplayColor.MapText(darkText, isDark: false), "浅色主题文字原样。");

        var lightText = Color.FromRgb(0xF2, 0xF5, 0xF9);
        AssertColor(lightText, ThemeDisplayColor.MapText(lightText, isDark: true), "浅色文字不动。");
    }

    private static void MapText_ShouldFlipNeutralMidGraysButKeepColoredText()
    {
        // 低饱和中灰标签（#607084 等）在深色填充上只有 ~3:1 → 翻白提升对比度。
        var neutralMid = Color.FromRgb(0x60, 0x70, 0x84);
        TestAssert.True(ThemeDisplayColor.Luminance(neutralMid) is >= 0.35 and < 0.60, "测试颜色应处于中性中灰区间。");
        AssertColor(ThemeDisplayColor.DarkThemeText, ThemeDisplayColor.MapText(neutralMid, isDark: true), "暗色下中性中灰文字应翻白。");

        var mutedLight = Color.FromRgb(0x66, 0x70, 0x85);
        AssertColor(ThemeDisplayColor.DarkThemeText, ThemeDisplayColor.MapText(mutedLight, isDark: true), "暗色下浅色主题次级灰文字应翻白。");
        AssertColor(mutedLight, ThemeDisplayColor.MapText(mutedLight, isDark: false), "浅色主题下恒等。");

        // 有色文字保持原色（颜色携带语义），即使亮度处于中灰区间。
        var green = Color.FromRgb(0x05, 0x96, 0x69);
        AssertColor(green, ThemeDisplayColor.MapText(green, isDark: true), "绿色等彩色文字不应被翻白。");
        var amber = Color.FromRgb(0xB4, 0x53, 0x09);
        AssertColor(amber, ThemeDisplayColor.MapText(amber, isDark: true), "琥珀等有色文字保持语义色，不参与中灰翻白。");
    }

    private static void MapBorder_ShouldAdaptBothEnds()
    {
        var darkBorder = Color.FromRgb(0x11, 0x18, 0x27);
        AssertColor(ThemeDisplayColor.DarkThemeText, ThemeDisplayColor.MapBorder(darkBorder, isDark: true), "暗色下近黑描边翻浅。");

        var lightBorder = Color.FromRgb(0xFF, 0xFF, 0xFF);
        AssertColor(ThemeDisplayColor.DarkFill, ThemeDisplayColor.MapBorder(lightBorder, isDark: true), "暗色下近白描边变深。");

        var midBorder = Color.FromRgb(0x4A, 0x90, 0xD9);
        AssertColor(midBorder, ThemeDisplayColor.MapBorder(midBorder, isDark: true), "中间色描边不动。");
    }

    private static void Mapping_ShouldBeIdentityInLightMode()
    {
        // “切回浅色一切还原”的语义：同一作者色在浅色主题映射为原样。
        var colors = new[]
        {
            ThemeDisplayColor.DefaultInkBlack,
            ThemeDisplayColor.PureBlack,
            Color.FromRgb(0xFF, 0xFD, 0xF4),
            Color.FromRgb(0x25, 0x31, 0x42),
            Color.FromRgb(0xDC, 0x26, 0x26),
        };

        foreach (var color in colors)
        {
            AssertColor(color, ThemeDisplayColor.MapInk(color, onDarkSurface: true, isDark: false), "浅色主题笔迹映射必须是恒等。");
            AssertColor(color, ThemeDisplayColor.MapSurface(color, isDark: false), "浅色主题表面映射必须是恒等。");
            AssertColor(color, ThemeDisplayColor.MapLightFill(color, isDark: false), "浅色主题填充映射必须是恒等。");
            AssertColor(color, ThemeDisplayColor.MapText(color, isDark: false), "浅色主题文字映射必须是恒等。");
        }
    }

    private static void StrokeAuthoredColor_ShouldRoundTripThroughIsfAndClone()
    {
        var authored = ThemeDisplayColor.DefaultInkBlack;
        var stroke = new Stroke(new StylusPointCollection
        {
            new StylusPoint(10, 20, 0.5f),
            new StylusPoint(30, 40, 0.8f),
        });
        HandwritingLayer.SetStrokeAuthoredColor(stroke, authored);

        TestAssert.True(HandwritingLayer.TryGetStrokeAuthoredColor(stroke, out var readBack), "登记后应能读回作者色。");
        AssertColor(authored, readBack, "作者色应原样读回。");

        // ISF 往返（跨文档复制粘贴路径）保留作者色。
        using var stream = new MemoryStream();
        new StrokeCollection { stroke }.Save(stream);
        stream.Position = 0;
        var restored = new StrokeCollection(stream);
        TestAssert.Equal(1, restored.Count);
        TestAssert.True(HandwritingLayer.TryGetStrokeAuthoredColor(restored[0], out var fromIsf), "ISF 往返应保留作者色登记。");
        AssertColor(authored, fromIsf, "ISF 往返后作者色不变。");

        // Clone（撤销快照路径）同样保留作者色。
        var clone = stroke.Clone();
        TestAssert.True(HandwritingLayer.TryGetStrokeAuthoredColor(clone, out var fromClone), "克隆应保留作者色登记。");
        AssertColor(authored, fromClone, "克隆后作者色不变。");

        // 未登记的笔迹读取失败（走“以自身颜色为作者色”的回退）。
        var plain = new Stroke(new StylusPointCollection { new StylusPoint(1, 1) });
        TestAssert.True(!HandwritingLayer.TryGetStrokeAuthoredColor(plain, out _), "未登记的笔迹不应有作者色。");
    }

    private static void AssertColor(Color expected, Color actual, string message)
        => TestAssert.True(
            expected == actual,
            $"{message} Expected #{expected.A:X2}{expected.R:X2}{expected.G:X2}{expected.B:X2}, got #{actual.A:X2}{actual.R:X2}{actual.G:X2}{actual.B:X2}.");
}
