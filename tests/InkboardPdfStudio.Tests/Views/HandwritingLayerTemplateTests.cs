using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class HandwritingLayerTemplateTests
{
    public static void Run()
    {
        HandwritingLayer_ShouldExposeATransparentInkCanvas();
        HandwritingLayer_ShouldLeaveInkLassoSelectionDisabledForSelectTool();
        HandwritingLayer_ShouldExposeScaledStrokeLassoSelection();
        HandwritingLayer_ShouldMoveSelectedStrokesInBaseCoordinates();
        HandwritingLayer_ShouldScaleSelectedStrokesAroundDisplayCenter();
        HandwritingLayer_ShouldEraseWholeStrokesInsteadOfPointRanges();
        HandwritingLayer_ShouldExposeUndoAndRedoMethods();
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

    private static void HandwritingLayer_ShouldLeaveInkLassoSelectionDisabledForSelectTool()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("ShouldAllowInkSelection") &&
            source.Contains("=> false;"),
            "The handwriting layer should stop the Select tool from stealing touch or mouse input away from the PDF page.");
    }

    private static void HandwritingLayer_ShouldExposeScaledStrokeLassoSelection()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("public int SelectStrokesInsideLasso", StringComparison.Ordinal),
            "The handwriting layer should expose an explicit lasso entry point for workspace-level freeform selection.");

        TestAssert.True(
            source.Contains("point.X / scale", StringComparison.Ordinal) &&
            source.Contains("point.Y / scale", StringComparison.Ordinal),
            "The handwriting lasso should convert display coordinates back to base page coordinates before hit-testing strokes.");

        TestAssert.True(
            source.Contains("InkSurface.Select(selectedStrokes)", StringComparison.Ordinal),
            "The handwriting lasso should visibly select the matched ink strokes on the InkCanvas.");
    }

    private static void HandwritingLayer_ShouldMoveSelectedStrokesInBaseCoordinates()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("public int MoveSelectedStrokes", StringComparison.Ordinal),
            "The handwriting layer should expose movement for strokes selected by the lasso.");

        TestAssert.True(
            source.Contains("displayDelta.X / scale", StringComparison.Ordinal) &&
            source.Contains("displayDelta.Y / scale", StringComparison.Ordinal),
            "Selected stroke movement should convert display deltas into base page deltas.");

        TestAssert.True(
            source.Contains("GetSelectedStrokes", StringComparison.Ordinal) &&
            source.Contains("Transform", StringComparison.Ordinal),
            "Selected stroke movement should transform the selected ink strokes instead of creating a second copy.");
    }

    private static void HandwritingLayer_ShouldScaleSelectedStrokesAroundDisplayCenter()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("public Rect GetSelectedStrokesDisplayBounds", StringComparison.Ordinal),
            "The handwriting layer should expose selected-stroke bounds in display coordinates for the lasso resize UI.");

        TestAssert.True(
            source.Contains("public int ScaleSelectedStrokes", StringComparison.Ordinal),
            "The handwriting layer should expose scaling for strokes selected by the lasso.");

        TestAssert.True(
            source.Contains("displayCenter.X / scale", StringComparison.Ordinal) &&
            source.Contains("displayCenter.Y / scale", StringComparison.Ordinal),
            "Selected stroke scaling should convert the display center into base page coordinates.");

        TestAssert.True(
            source.Contains("ScaleAt", StringComparison.Ordinal) &&
            source.Contains("Transform(transform, true)", StringComparison.Ordinal),
            "Selected stroke scaling should scale around the hit selection center and include stroke thickness.");
    }

    private static void HandwritingLayer_ShouldEraseWholeStrokesInsteadOfPointRanges()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("EditorToolKind.Eraser => InkCanvasEditingMode.EraseByStroke", StringComparison.Ordinal),
            "The eraser tool should remove the touched stroke as a whole.");

        TestAssert.True(
            !source.Contains("EditorToolKind.Eraser => InkCanvasEditingMode.EraseByPoint", StringComparison.Ordinal),
            "The eraser tool should not erase by point because that behaves like a range eraser.");
    }

    private static void HandwritingLayer_ShouldExposeUndoAndRedoMethods()
    {
        var path = Path.GetFullPath(Path.Combine(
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
            "HandwritingLayer.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("public bool CanUndo", StringComparison.Ordinal) &&
            source.Contains("public bool CanRedo", StringComparison.Ordinal) &&
            source.Contains("public void Undo()", StringComparison.Ordinal) &&
            source.Contains("public void Redo()", StringComparison.Ordinal),
            "The handwriting layer should expose undo/redo entry points for routed keyboard commands.");
    }
}
