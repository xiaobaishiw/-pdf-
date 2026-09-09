using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Views.Controls;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class HandwritingLayerTemplateTests
{
    public static void Run()
    {
        HandwritingLayer_ShouldExposeATransparentInkCanvas();
        HandwritingLayer_ShouldLeaveInkLassoSelectionDisabledForSelectTool();
        HandwritingLayer_ShouldExposeScaledStrokeLassoSelection();
        HandwritingLayer_ShouldExposeDirectStrokeSelectionAndSelectAll();
        HandwritingLayer_ShouldExposeSelectedStrokeStyling();
        HandwritingLayer_ShouldMoveSelectedStrokesInBaseCoordinates();
        HandwritingLayer_ShouldScaleSelectedStrokesAroundDisplayCenter();
        HandwritingLayer_ShouldEraseWholeStrokesInsteadOfPointRanges();
        HandwritingLayer_ShouldExposeUndoAndRedoMethods();
        HandwritingLayer_ShouldExposeLivePredictionPreviewAndCommitPath();
        HandwritingLayer_ShouldPreferNativeInputForPredictionEnabledWriting();
        HandwritingLayer_ShouldPreserveStylusPressureInPredictionAndRendering();
        HandwritingLayer_ShouldCommitTheDisplayedCornerGeometryExactly();
        HandwritingLayer_ShouldCreateExactCorneredWpfStrokes();
        HandwritingLayer_ShouldExposePenTipHighlightOverlayAndState();
        HandwritingLayer_ShouldAllowAnExternalStylusEraserDiameter();
        HandwritingLayer_ShouldBindAndApplyTheEraserDiameter();
    }

    private static void HandwritingLayer_ShouldExposePenTipHighlightOverlayAndState()
    {
        var document = LoadHandwritingLayerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var layerPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(layerPath);

        TestAssert.True(
            document.Descendants(ns + "Ellipse").Any(ellipse =>
                (string?)ellipse.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") == "TipHighlightRing" &&
                (string?)ellipse.Attribute("Width") == "20" &&
                (string?)ellipse.Attribute("Height") == "20"),
            "The handwriting layer should expose a fixed-size pen tip highlight ring.");

        TestAssert.True(
            source.Contains("IsPenTipHighlightEnabledProperty", StringComparison.Ordinal) &&
            source.Contains("StylusEnter", StringComparison.Ordinal) &&
            source.Contains("PreviewStylusInAirMoveEvent", StringComparison.Ordinal) &&
            source.Contains("HandwritingLayer_PreviewStylusMove", StringComparison.Ordinal) &&
            source.Contains("InkSurface_MouseEnter", StringComparison.Ordinal) &&
            source.Contains("InkSurface_MouseLeave", StringComparison.Ordinal) &&
            source.Contains("ShowTipHighlight(e.GetPosition(InkSurface))", StringComparison.Ordinal) &&
            source.Contains("LostMouseCapture += (_, _) =>", StringComparison.Ordinal) &&
            source.Contains("_tipHighlightStrokeActive", StringComparison.Ordinal) &&
            source.Contains("device.InAir", StringComparison.Ordinal) &&
            source.Contains("TipHighlightFadeDuration", StringComparison.Ordinal) &&
            source.Contains("CanShowTipHighlight", StringComparison.Ordinal),
            "Pen tip highlighting should keep tracking handled stylus hover packets at the handwriting-layer level.");
    }

    private static void HandwritingLayer_ShouldAllowAnExternalStylusEraserDiameter()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("BeginStylusEraserGesture(Point point, double? hitDiameter = null)", StringComparison.Ordinal) &&
            source.Contains("_externalStylusEraserHitDiameter", StringComparison.Ordinal) &&
            source.Contains("Math.Max(0.5, externalDiameter)", StringComparison.Ordinal),
            "The stylus side-button eraser should accept a tool-specific hit diameter without changing regular eraser behavior.");
    }

    private static void HandwritingLayer_ShouldBindAndApplyTheEraserDiameter()
    {
        var sourceRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "InkboardPdfStudio"));
        var layerSource = File.ReadAllText(Path.Combine(
            sourceRoot, "Views", "Controls", "HandwritingLayer.xaml.cs"));

        TestAssert.True(
            layerSource.Contains("EraserHitDiameterProperty", StringComparison.Ordinal) &&
            layerSource.Contains("ApplyEraserHitDiameter", StringComparison.Ordinal) &&
            layerSource.Contains("InkSurface.EraserShape = new EllipseStylusShape", StringComparison.Ordinal),
            "The handwriting layer should apply the current drawing diameter to InkCanvas stroke erasing.");

        foreach (var workspaceFile in new[]
        {
            Path.Combine(sourceRoot, "Views", "Controls", "PdfWorkspace.xaml"),
            Path.Combine(sourceRoot, "Views", "Controls", "ContinuousPageSurface.xaml"),
            Path.Combine(sourceRoot, "Views", "Controls", "WhiteboardWorkspace.xaml"),
        })
        {
            var workspaceSource = File.ReadAllText(workspaceFile);
            TestAssert.True(
                workspaceSource.Contains("EraserHitDiameter=", StringComparison.Ordinal),
                $"{Path.GetFileName(workspaceFile)} should bind the current drawing diameter to its handwriting layer.");
        }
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
            source.Contains("SetInkSelection(selectedStrokes)", StringComparison.Ordinal) &&
            source.Contains("HasSelection => _selectedStrokes.Count > 0", StringComparison.Ordinal) &&
            !source.Contains("InkSurface.Select(selectedStrokes)", StringComparison.Ordinal),
            "The handwriting lasso should track selected strokes without rendering the InkCanvas native selection adorner.");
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

    private static void HandwritingLayer_ShouldExposeDirectStrokeSelectionAndSelectAll()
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
            source.Contains("public bool SelectStrokeAtPoint", StringComparison.Ordinal) &&
            source.Contains("InkSurface.Strokes.HitTest", StringComparison.Ordinal),
            "The handwriting layer should expose a direct point-hit selection path for ink strokes.");

        TestAssert.True(
            source.Contains("toggleSelection", StringComparison.Ordinal) &&
            source.Contains("selected.Contains(target)", StringComparison.Ordinal),
            "Direct ink selection should support Ctrl-style toggle selection.");

        TestAssert.True(
            source.Contains("public int SelectAllStrokes", StringComparison.Ordinal),
            "The handwriting layer should expose select-all so Ctrl+A can include ink strokes.");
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
            source.Contains("public int ScaleSelectedStrokes", StringComparison.Ordinal) &&
            source.Contains("double scaleX", StringComparison.Ordinal) &&
            source.Contains("double scaleY", StringComparison.Ordinal) &&
            source.Contains("transform.ScaleAt(clampedScaleX, clampedScaleY", StringComparison.Ordinal),
            "The handwriting layer should expose independent horizontal and vertical scaling.");

        TestAssert.True(
            source.Contains("displayCenter.X / scale", StringComparison.Ordinal) &&
            source.Contains("displayCenter.Y / scale", StringComparison.Ordinal),
            "Selected stroke scaling should convert the display center into base page coordinates.");

        TestAssert.True(
            source.Contains("ScaleAt", StringComparison.Ordinal) &&
            source.Contains("Transform(transform, true)", StringComparison.Ordinal),
            "Selected stroke scaling should scale around the hit selection center and include stroke thickness.");
    }

    private static void HandwritingLayer_ShouldExposeSelectedStrokeStyling()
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
            source.Contains("public int ApplySelectedStrokeColor", StringComparison.Ordinal) &&
            source.Contains("public int ApplySelectedStrokeThickness", StringComparison.Ordinal),
            "Selected ink strokes should support color and thickness edits from the selection action UI.");

        TestAssert.True(
            source.Contains("stroke.DrawingAttributes = attributes", StringComparison.Ordinal) &&
            source.Contains("InkChanged?.Invoke", StringComparison.Ordinal),
            "Selected stroke styling should update WPF ink attributes and mark the document dirty.");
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

    private static void HandwritingLayer_ShouldExposeLivePredictionPreviewAndCommitPath()
    {
        var document = LoadHandwritingLayerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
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
            document.Descendants(ns + "InkCanvas").Any(canvas =>
                (string?)canvas.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") == "PredictionOverlay" &&
                (string?)canvas.Attribute("IsHitTestVisible") == "False"),
            "The handwriting layer should expose a non-interactive InkCanvas prediction overlay while the pointer is still down.");

        TestAssert.True(
            source.Contains("PredictionOverlay.Strokes.Clear()", StringComparison.Ordinal) &&
            source.Contains("var previewStrokes = CreatePredictedStrokes(", StringComparison.Ordinal) &&
            !source.Contains("PredictionDraft", StringComparison.Ordinal),
            "Prediction preview should use the same WPF Ink strokes and drawing attributes as the committed stroke.");

        TestAssert.True(
            source.Contains("CommitCustomPredictionStroke", StringComparison.Ordinal) &&
            source.Contains("InkCanvasEditingMode.None", StringComparison.Ordinal) &&
            source.Contains("CaptureStylus", StringComparison.Ordinal),
            "Prediction-enabled strokes should be captured, previewed, and committed by the handwriting layer before InkCanvas finalizes input.");
    }

    private static void HandwritingLayer_ShouldPreferNativeInputForPredictionEnabledWriting()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("_predictionCustomStrokeActive = IsCustomPredictionInput()", StringComparison.Ordinal) &&
            source.Contains("return false;", StringComparison.Ordinal),
            "Prediction should keep native InkCanvas input live and only correct a completed stroke when appropriate.");
    }

    private static void HandwritingLayer_ShouldPreserveStylusPressureInPredictionAndRendering()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("GetStylusPressure", StringComparison.Ordinal) &&
            source.Contains("PressureFactor", StringComparison.Ordinal) &&
            source.Contains("BeginPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e))", StringComparison.Ordinal) &&
            source.Contains("TrackPredictionPointer(e.GetPosition(InkSurface), GetStylusPressure(e))", StringComparison.Ordinal),
            "Stylus packets should carry real pressure into the prediction path.");

        TestAssert.True(
            source.Contains("ResolveInputTool() == EditorToolKind.Eraser", StringComparison.Ordinal) &&
            source.Contains("_isStylusEraserGesture", StringComparison.Ordinal) &&
            source.Contains("EraseStrokesAtPoint(e.GetPosition(InkSurface))", StringComparison.Ordinal) &&
            source.Contains("InkSurface.CaptureStylus()", StringComparison.Ordinal),
            "The eraser must remove strokes directly from stylus packets instead of relying only on InkCanvas's default editing mode.");

        TestAssert.True(
            source.Contains("public bool EraseStrokesAtPoint", StringComparison.Ordinal) &&
            source.Contains("BeginEraserGesture", StringComparison.Ordinal),
            "The handwriting layer should expose a reusable right-button eraser gesture.");
    }

    private static void HandwritingLayer_ShouldCommitTheDisplayedCornerGeometryExactly()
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
            source.Contains("var displayedPrediction = _activePrediction ?? _lastValidPrediction", StringComparison.Ordinal) &&
            !source.Contains("_activePrediction = BuildAdjustedPrediction(releasePoint)", StringComparison.Ordinal),
            "Pointer-up should commit the last visible prediction instead of recalculating an unseen geometry state.");

        TestAssert.True(
            source.Contains("StrokePrediction.ShouldPreserveCorners", StringComparison.Ordinal) &&
            source.Contains("committedAttributes.FitToCurve = false", StringComparison.Ordinal),
            "Cornered predicted shapes should disable WPF curve fitting when committed.");
    }

    private static void HandwritingLayer_ShouldCreateExactCorneredWpfStrokes()
    {
        var createMethod = typeof(HandwritingLayer)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(method =>
                method.Name == "CreatePredictedStrokes" &&
                method.GetParameters().Length == 4);
        var sourcePoints = new StylusPointCollection
        {
            new StylusPoint(20, 30, 0.35f),
            new StylusPoint(120, 90, 0.8f),
        };
        var rectanglePoints = new[]
        {
            new Point(20, 30),
            new Point(120, 30),
            new Point(120, 90),
            new Point(20, 90),
            new Point(20, 30),
        };
        var attributes = new DrawingAttributes
        {
            Width = 7,
            Height = 7,
            FitToCurve = true,
        };

        var rectangleStrokes = (IReadOnlyList<Stroke>?)createMethod.Invoke(
            null,
            new object?[]
            {
                sourcePoints,
                rectanglePoints,
                attributes,
                StrokePredictionKind.Rectangle,
            }) ?? throw new InvalidOperationException("Expected committed rectangle strokes.");

        TestAssert.Equal(4, rectangleStrokes.Count);
        TestAssert.True(attributes.FitToCurve, "Committing a prediction must not mutate the selected brush attributes.");
        TestAssert.True(
            rectangleStrokes[0].StylusPoints.Any(point => point.PressureFactor >= 0.35f) &&
            rectangleStrokes.Any(stroke => stroke.StylusPoints.Any(point => point.PressureFactor >= 0.8f)),
            "Predicted WPF strokes should retain pressure samples instead of flattening every point to a midpoint pressure.");
        for (var segmentIndex = 0; segmentIndex < rectangleStrokes.Count; segmentIndex++)
        {
            var segment = rectangleStrokes[segmentIndex];
            TestAssert.True(!segment.DrawingAttributes.FitToCurve);
            TestAssert.Equal(2, segment.StylusPoints.Count);
            TestAssert.Equal(rectanglePoints[segmentIndex].X, segment.StylusPoints[0].X);
            TestAssert.Equal(rectanglePoints[segmentIndex].Y, segment.StylusPoints[0].Y);
            TestAssert.Equal(rectanglePoints[segmentIndex + 1].X, segment.StylusPoints[1].X);
            TestAssert.Equal(rectanglePoints[segmentIndex + 1].Y, segment.StylusPoints[1].Y);
        }

        var ellipseStrokes = (IReadOnlyList<Stroke>?)createMethod.Invoke(
            null,
            new object?[]
            {
                sourcePoints,
                rectanglePoints,
                attributes,
                StrokePredictionKind.Ellipse,
            }) ?? throw new InvalidOperationException("Expected a committed ellipse stroke.");
        TestAssert.Equal(1, ellipseStrokes.Count);
        TestAssert.True(ellipseStrokes[0].DrawingAttributes.FitToCurve);

        var viewModelPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "ViewModels", "EditorViewModel.cs"));
        var viewModelSource = File.ReadAllText(viewModelPath);
        TestAssert.True(
            viewModelSource.Contains("IgnorePressure = false", StringComparison.Ordinal),
            "The active brush and restored brush attributes should not disable pressure sensitivity.");
    }
}
