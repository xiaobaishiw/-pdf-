using System.IO;
using System.Windows.Media;
using System.Xml.Linq;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Converters;

namespace InkboardPdfStudio.Tests.Views;

public static class EditorChromeTests
{
    public static void Run()
    {
        CheckRibbonPanels();
        CheckInkColorSelection();
        foreach (bool dark in new[] {false, true})
        {
            CheckContrast(dark);
            CheckRibbonArtwork(dark);
        }
    }

    private static void CheckInkColorSelection()
    {
        var match = new InkColorMatchConverter();
        var yellow = Color.FromRgb(250, 204, 21);
        bool Matches(object chip, object tool) => (bool)match.Convert([chip, tool], typeof(bool), null!,
            System.Globalization.CultureInfo.InvariantCulture);
        TestAssert.True(Matches(yellow, Color.FromArgb(71, 250, 204, 21)), "A translucent highlighter should select its RGB chip.");
        TestAssert.True(!Matches(yellow, Colors.Black), "A different tool color must not reuse the last selected slot.");
        TestAssert.True(!Matches(yellow, System.Windows.DependencyProperty.UnsetValue), "Detached content has no selected color.");
    }

    private static void CheckRibbonPanels()
    {
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var views = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "InkboardPdfStudio", "Views", "Controls");
        foreach (var view in new[] { "PageManagerOverlay", "AddPageOverlay", "WhiteMarginOverlay", "PenSettingsOverlay", "ToolSettingsPopover" })
        {
            var document = XDocument.Load(Path.Combine(views, view + ".xaml"));
            var surface = document.Root!.Element(ns + "Border")!;
            TestAssert.Equal("{DynamicResource RibbonDialogSurface}", (string?)surface.Attribute("Style"), view);
            TestAssert.True(surface.Attribute("Background") == null,
                $"{view} must follow the current surface theme even when the preview inside it shows white paper.");
            TestAssert.True(surface.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("Style") == "{DynamicResource RibbonDialogClose}"), view);
            if (view == "AddPageOverlay")
            {
                var preview = surface.Descendants(ns + "Button").Single(b => (string?)b.Attribute(x + "Name") == "BtnCurrentPage")
                    .Descendants(ns + "Image").Single().Attribute("Source")!.Value;
                TestAssert.True(preview.Contains("CurrentPageThumbnail") && preview.Contains("AncestorType=controls:AddPageOverlay"),
                    "The current-page preview belongs to the add-page overlay.");
            }
            if (view == "ToolSettingsPopover")
            {
                var scroller = surface.Descendants(ns + "ScrollViewer").Single(s => (string?)s.Attribute(x + "Name") == "SettingsScroller");
                TestAssert.Equal("Auto", (string?)scroller.Attribute("VerticalScrollBarVisibility"), "Long settings must scroll.");
                TestAssert.Equal(10, scroller.Descendants(ns + "Slider").Count(slider =>
                    slider.Attribute("Value")?.Value.StartsWith("{Binding Comment", StringComparison.Ordinal) == true),
                    "The full set of comment appearance controls must stay reachable.");
                TestAssert.True(scroller.Descendants(ns + "Button").Any(b =>
                    b.Attribute("Command")?.Value.Contains("ResetCommentSettingsCommand") == true), "Reset must remain reachable.");
            }
        }
    }

    private static void CheckContrast(bool dark)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Themes", dark ? "DarkColorTokens.xaml" : "LightColorTokens.xaml");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var colors = XDocument.Load(source).Root!.Elements()
            .Where(element => element.Name.LocalName == "Color")
            .ToDictionary(element => (string)element.Attribute(x+"Key")!,
                element => (Color)ColorConverter.ConvertFromString(element.Value));
        colors["White"] = Colors.White;

        static double Luminance(Color color)
        {
            static double Linear(byte value)
            {
                var s = value / 255d;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }
        void Check(string fg, string bg, double minimum = 4.5)
        {
            var a = Luminance(colors[fg]);
            var b = Luminance(colors[bg]);
            double ratio = (Math.Max(a,b) + .05) / (Math.Min(a,b) + .05);
            TestAssert.True(ratio >= minimum, $"Dark={dark}: {fg}/{bg} contrast is {ratio:F2}, expected {minimum}.");
        }

        foreach (var surface in new[] { "AppSurface", "AppSoftSurface", "AppSurfaceElevated", "AppHover", "AppInputSurface", "AppInfoSurface" })
        {
            Check("AppText", surface);
            Check("AppMutedText", surface);
            Check("AppLink", surface);
        }
        Check("AppText", "AppSelected");
        Check("AppLink", "AppSoftBlue");
        Check("White", "AppInk");
        Check("AppWarning", "AppSurface", 3);
        Check("AppWarning", "AppSoftSurface", 3);
        Check("AppDanger", "AppDangerSurface");
    }

    private static void CheckRibbonArtwork(bool dark)
    {
        foreach (var name in new[]{"icon-picture.png","icon-save.png","icon-rotate.png","icon-export-pdf.png",
                     "icon-merge.png","icon-delete-page.png","icon-ocr.png","undo","redo","open",
                     "page-manager","page-add","page-margin","thumbnails","layers","page-single","page-continuous",
                     "pen-buttons","comment-settings","limit-top","limit-bottom","limit-left","limit-right","protection",
                     "icon-text.png","icon-underline.png","icon-link.png","icon-crop.png","icon-split.png"})
        {
            var image = ThemeIcon.Resolve(name, dark);
            TestAssert.True(image is DrawingImage { IsFrozen: true, Width: 24, Height: 24 }, name);
            TestAssert.Same(image, ThemeIcon.Resolve(name, dark), "A theme switch must not rebuild cached vectors.");
            var drawing = (DrawingGroup)((DrawingImage)image).Drawing;
            var outline = (GeometryDrawing)drawing.Children.Last();
            var color = ((SolidColorBrush)outline.Pen.Brush).Color;
            TestAssert.True(dark ? color.R > 180 : color.R < 100, $"Wrong glyph theme for {name}.");
        }
    }
}
