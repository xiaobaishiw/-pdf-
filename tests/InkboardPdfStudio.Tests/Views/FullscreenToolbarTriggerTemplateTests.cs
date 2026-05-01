using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class FullscreenToolbarTriggerTemplateTests
{
    public static void Run()
    {
        FullscreenToolbarTrigger_ShouldNotRenderATriangleGlyph();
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
