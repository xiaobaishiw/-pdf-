using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class HandwritingLayerTemplateTests
{
    public static void Run()
    {
        HandwritingLayer_ShouldExposeATransparentInkCanvas();
    }

    private static XDocument LoadHandwritingLayerDocument()
    {
        var layerPath = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml"));

        return XDocument.Load(layerPath);
    }

    private static void HandwritingLayer_ShouldExposeATransparentInkCanvas()
    {
        var document = LoadHandwritingLayerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "InkCanvas").Any(),
            "The handwriting layer should expose a real InkCanvas for pen tablet input.");

        TestAssert.True(
            document.Descendants(ns + "InkCanvas").Any(canvas =>
                (string?)canvas.Attribute("Background") == "Transparent"),
            "The handwriting layer should stay transparent so the PDF page remains visible.");
    }
}
