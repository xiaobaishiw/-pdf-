using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class FullscreenToolbarTriggerTemplateTests
{
    public static void Run()
    {
        FullscreenToolbarTrigger_ShouldNotRenderATriangleGlyph();
        FullscreenToolbarTrigger_ShouldKeepTheRibbonStationary();
    }

    private static void FullscreenToolbarTrigger_ShouldKeepTheRibbonStationary()
    {
        var document = LoadTriggerDocument();
        var ns = document.Root!.Name.Namespace;
        var popup = document.Descendants(ns + "Popup").Single();
        var host = popup.Element(ns + "Grid")!;
        var frame = host.Element(ns + "Border")!;
        TestAssert.True(host.Attribute("Width")?.Value.Contains("PopupAnchor", StringComparison.Ordinal) == true &&
            (string?)frame.Attribute("HorizontalAlignment") == "Stretch" && frame.Attribute("MaxWidth") != null,
            "Size the popup from the viewport so its tab targets stay put when content changes.");
        var toolbar = frame.Elements().Single(e => e.Name.LocalName == "RibbonToolbar");
        TestAssert.Equal("False", (string?)toolbar.Attribute("ShowChromeActions"),
            "Reuse the same content without duplicating the home and focus buttons.");
    }

    private static XDocument LoadTriggerDocument()
    {
        var triggerPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "FullscreenToolbarTrigger.xaml"));

        return XDocument.Load(triggerPath);
    }

    private static void FullscreenToolbarTrigger_ShouldNotRenderATriangleGlyph()
    {
        var document = LoadTriggerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "Path").Any(path =>
                ((string?)path.Attribute("Data") ?? string.Empty) == "M 0 5 L 4.5 0 L 9 5 Z"),
            "The fullscreen toolbar trigger should no longer render a triangle glyph.");
    }
}
