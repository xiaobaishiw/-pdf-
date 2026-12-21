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
        HandwritingLayer_ShouldNeverPaintPredictionInkOverTheCanvas();
        HandwritingLayer_ShouldKeepNativeInkAsTheOnlyLivePath();
        HandwritingLayer_ShouldExposePenTipHighlightOverlayAndState();
        HandwritingLayer_ShouldAllowAnExternalStylusEraserDiameter();
        HandwritingLayer_ShouldBindAndApplyTheEraserDiameter();
        HandwritingLayer_ShouldKeepStylusMoveHotPathLightweight();
        HandwritingLayer_ShouldKeepPressureEnabledForNativeInk();
        TipHighlight_MustNotBeStolenOrHiddenByMouseSideEffects();
    }

    /// <summary>
    /// 真实回归：放大时（LayoutTransform 伪 MouseLeave）与鼠标↔笔切换时
    /// 笔尖高亮丢失，只能移出再移回工作区恢复；平移画布时环漂移。
    /// 修复契约（结构化）：环的位置/显隐只由每帧同步器写入——事件路径不再
    /// 显隐/写位置（双写竞争与伪离开从根上消失），指针解析笔优先、鼠标自愈，
    /// 可见性按坐标边界判定，随内容坐标每帧重取自动补偿平移缩放。
    /// </summary>
    private static void TipHighlight_MustNotBeStolenOrHiddenByMouseSideEffects()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

        // 事件侧不再持有显隐权：伪 MouseLeave/StylusLeave 的隐藏窗口在结构上不存在。
        TestAssert.True(
            !source.Contains("InkSurface_MouseLeave", StringComparison.Ordinal) &&
            !source.Contains("InkSurface_MouseEnter", StringComparison.Ordinal) &&
            !source.Contains("InkSurface_StylusLeave", StringComparison.Ordinal),
            "Event handlers must not own ring visibility any more (pseudo MouseLeave was the loss source).");

        // 每帧同步器是唯一位置/显隐写入者：渲染帧内解析指针并直接更新几何。
        TestAssert.True(
            source.Contains("private void TipHighlightFrame_Rendering", StringComparison.Ordinal),
            "A per-frame synchronizer must own ring position and visibility.");
        var frame = ExtractMethod(source, "private void TipHighlightFrame_Rendering");
        TestAssert.True(
            frame.Contains("TryGetTipHighlightPoint", StringComparison.Ordinal) &&
            frame.Contains("ShowTipHighlight(point)", StringComparison.Ordinal) &&
            frame.Contains("HideTipHighlight(", StringComparison.Ordinal),
            "The frame synchronizer must restore the ring when the pointer is over the surface and hide it when not.");

        // 指针仲裁：笔在范围内优先，否则鼠标；两侧都每帧取点，鼠标同样有自愈。
        var resolver = ExtractMethod(source, "private bool TryGetTipHighlightPoint");
        TestAssert.True(
            resolver.Contains("Stylus.CurrentStylusDevice is { InRange: true }", StringComparison.Ordinal) &&
            resolver.Contains("pen.GetPosition(InkSurface)", StringComparison.Ordinal) &&
            resolver.Contains("InkSurface.IsMouseOver", StringComparison.Ordinal) &&
            resolver.Contains("Mouse.GetPosition(InkSurface)", StringComparison.Ordinal),
            "Pointer resolution must prefer the pen but self-heal for the mouse too.");

        // 可见性按坐标边界判定（替代 DirectlyOver 命中），平移/缩放/虚拟化回收均稳。
        TestAssert.True(
            source.Contains("private bool IsPointInsideTipHighlightSurface", StringComparison.Ordinal),
            "Surface membership must be decided by coordinates so scrolling/recycling cannot misplace the ring.");

        // 输入事件路径不得再写位置（双写竞争＝掉帧感的根源）。
        var mouseMove = ExtractMethod(source, "private void InkSurface_PreviewMouseMove");
        TestAssert.True(
            !mouseMove.Contains("ShowTipHighlight", StringComparison.Ordinal),
            "Move events must not write ring position; the frame synchronizer is the only writer.");
        var inAirMove = ExtractMethod(source, "private void HandwritingLayer_PreviewStylusInAirMove");
        TestAssert.True(
            !inAirMove.Contains("ShowTipHighlight", StringComparison.Ordinal) &&
            !inAirMove.Contains("HideTipHighlight()", StringComparison.Ordinal),
            "Hover moves must neither write position nor hide the ring.");

        TestAssert.True(
            source.Contains("StartTipHighlightWatchdog();", StringComparison.Ordinal) &&
            source.Contains("StopTipHighlightWatchdog();", StringComparison.Ordinal),
            "The frame synchronizer must be tied to the load lifecycle.");

        // 橡皮切换（笔快捷键/鼠标右键）与停顿成形期间高亮必须持续追踪，不得隐藏。
        var canShowStart = source.IndexOf("private bool CanShowTipHighlight()", StringComparison.Ordinal);
        TestAssert.True(canShowStart >= 0, "Expected to find CanShowTipHighlight.");
        var canShow = source[canShowStart..source.IndexOf(";", canShowStart, StringComparison.Ordinal)];
        TestAssert.True(
            canShow.Contains("EditorToolKind.Eraser", StringComparison.Ordinal) &&
            canShow.Contains("EditorToolKind.Lasso", StringComparison.Ordinal),
            "Eraser/lasso interactions must keep the tip highlight tracking.");
        var eraserBegin = ExtractMethod(source, "public void BeginStylusEraserGesture");
        TestAssert.True(
            !eraserBegin.Contains("HideTipHighlight()", StringComparison.Ordinal),
            "Starting an eraser gesture must not hide the tip highlight.");
    }

    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        TestAssert.True(start >= 0, $"Expected to find method '{signature}'.");
        var bodyStart = source.IndexOf('{', start);
        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0) return source[bodyStart..index];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces while extracting '{signature}'.");
    }

    private static void HandwritingLayer_ShouldExposePenTipHighlightOverlayAndState()
    {
        var document = LoadHandwritingLayerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var layerPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(layerPath);

        var xNamespace = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        TestAssert.True(
            document.Descendants(ns + "Grid").Any(grid =>
                (string?)grid.Attribute(xNamespace + "Name") == "TipHighlightVisual" &&
                (string?)grid.Attribute("Width") == "20" &&
                (string?)grid.Attribute("Height") == "20" &&
                (string?)grid.Attribute("RenderTransformOrigin") == "0,0"),
            "The handwriting layer should expose a fixed-size pen tip highlight visual root.");

        TestAssert.True(
            document.Descendants(ns + "Ellipse").Any(ellipse => (string?)ellipse.Attribute(xNamespace + "Name") == "TipHighlightRing") &&
            document.Descendants(ns + "Ellipse").Any(ellipse => (string?)ellipse.Attribute(xNamespace + "Name") == "TipHighlightDotOuter") &&
            document.Descendants(ns + "Ellipse").Any(ellipse => (string?)ellipse.Attribute(xNamespace + "Name") == "TipHighlightDotInner"),
            "The pen tip highlight should contain the cursor ring plus a two-layer tip dot (white outer rim with an ink-colored core).");

        TestAssert.True(
            source.Contains("IsPenTipHighlightEnabledProperty", StringComparison.Ordinal) &&
            source.Contains("PreviewStylusInAirMoveEvent", StringComparison.Ordinal) &&
            source.Contains("HandwritingLayer_PreviewStylusInAirMove", StringComparison.Ordinal) &&
            source.Contains("LostMouseCapture += (_, _) =>", StringComparison.Ordinal) &&
            source.Contains("RestoreTipHighlightAfterStylusUp", StringComparison.Ordinal) &&
            source.Contains("TipHighlightFadeDuration", StringComparison.Ordinal) &&
            source.Contains("CanShowTipHighlight", StringComparison.Ordinal) &&
            source.Contains("CompositionTarget.Rendering", StringComparison.Ordinal) &&
            source.Contains("CompositionTarget.Rendering -=", StringComparison.Ordinal) &&
            source.Contains("_tipHighlightTransform.Matrix", StringComparison.Ordinal) &&
            source.Contains("TipHighlightFrame_Rendering", StringComparison.Ordinal),
            "Pen tip highlighting should keep tracking at render-frame frequency at the handwriting-layer level.");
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

    private static void HandwritingLayer_ShouldKeepStylusMoveHotPathLightweight()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("PreviewStylusMoveEvent", StringComparison.Ordinal) &&
            source.Contains("PreviewStylusInAirMoveEvent", StringComparison.Ordinal) &&
            !source.Contains("Stylus.StylusMoveEvent", StringComparison.Ordinal) &&
            !source.Contains("Stylus.StylusInAirMoveEvent", StringComparison.Ordinal) &&
            !source.Contains("TrackPredictionPointer(point)", StringComparison.Ordinal) &&
            !source.Contains("_predictionPointerActive", StringComparison.Ordinal) &&
            source.Contains("RequestCommandRequery", StringComparison.Ordinal) &&
            source.Contains("_tipHighlightBrush.Freeze()", StringComparison.Ordinal),
            "Stylus move handling should avoid duplicate routed handlers, formation work, unnecessary pressure reads, and repeated UI allocations.");
    }

    private static void HandwritingLayer_ShouldKeepPressureEnabledForNativeInk()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("display.IgnorePressure = false", StringComparison.Ordinal) &&
            source.Contains("IgnorePressure = false", StringComparison.Ordinal),
            "Native Ink drawing attributes must preserve pressure packets from Voidlink/Sunshine.");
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
            typeof(System.Windows.Controls.InkCanvas).IsAssignableFrom(typeof(InkboardPdfStudio.Views.Controls.PenInkCanvas)) &&
            document.Descendants().Any(element => element.Name.LocalName == "PenInkCanvas"),
            "The handwriting layer should expose a real InkCanvas for pen tablet input.");

        TestAssert.True(
            document.Descendants().Any(canvas => canvas.Name.LocalName == "PenInkCanvas" &&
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
            source.Contains("strokes.HitTest(basePoint, hitDiameter)", StringComparison.Ordinal) &&
            source.Contains("InkStrokeHitTesting.IsHit", StringComparison.Ordinal),
            "The eraser should retain native WPF hit testing and use geometric fallback when native hit testing misses.");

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

    private static void HandwritingLayer_ShouldNeverPaintPredictionInkOverTheCanvas()
    {
        var document = LoadHandwritingLayerDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var source = File.ReadAllText(LayerSourcePath());

        TestAssert.True(
            document.Descendants().Count(element => element.Name.LocalName is "InkCanvas" or "PenInkCanvas") == 1,
            "The handwriting layer should expose exactly one ink canvas so nothing can ever be painted over the live stroke.");

        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName == "PredictionOverlay") &&
            !source.Contains("PredictionOverlay", StringComparison.Ordinal) &&
            !source.Contains("UpdatePredictionVisual", StringComparison.Ordinal) &&
            !source.Contains("CommitCustomPredictionStroke", StringComparison.Ordinal),
            "Prediction must never paint its own ink ahead of the pen tip; ink is rendered by the native canvas only.");
    }

    private static void HandwritingLayer_ShouldKeepNativeInkAsTheOnlyLivePath()
    {
        var source = File.ReadAllText(LayerSourcePath());

        TestAssert.True(
            source.Contains("var mode = ResolveEditingMode(inputTool, IsRecognitionModeEnabled);", StringComparison.Ordinal) &&
            source.Contains("EditorToolKind.Pen => InkCanvasEditingMode.Ink", StringComparison.Ordinal) &&
            !source.Contains("IsCustomPredictionInput", StringComparison.Ordinal) &&
            !source.Contains("_predictionCustomStrokeActive", StringComparison.Ordinal),
            "The pen should always write through the native ink canvas instead of a custom prediction input path.");

        TestAssert.True(
            !source.Contains("BeginPredictionPointer", StringComparison.Ordinal) &&
            !source.Contains("TrackPredictionPointer", StringComparison.Ordinal) &&
            !source.Contains("_predictionPointerActive", StringComparison.Ordinal) &&
            !source.Contains("PredictionPauseDuration", StringComparison.Ordinal) &&
            !source.Contains("_predictionPauseTimer", StringComparison.Ordinal),
            "Formation must not add move-path tracking, packet interception, or a mid-stroke preview timer.");
    }

    private static string LayerSourcePath()
        => Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs"));

}
