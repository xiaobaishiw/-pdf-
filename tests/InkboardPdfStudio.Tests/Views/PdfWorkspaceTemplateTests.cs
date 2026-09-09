using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class PdfWorkspaceTemplateTests
{
    public static void Run()
    {
        PdfWorkspace_ShouldUseTheRenderedPageImageInsteadOfWebView2();
        PdfWorkspace_ShouldExposeAFixedFloatingPager();
        PdfWorkspace_ShouldRenderSelectedTextHighlightsAsPlainFill();
        PdfWorkspace_ShouldExposeCopyShortcutForSelectedText();
        PdfWorkspace_ShouldExposeCtrlWheelZoomAndUndoRedoHooks();
        PdfWorkspace_ShouldNotRenderWorkspacePlaceholderLayer();
        PdfWorkspace_ShouldStillProbeNativeTextForTheCursorHint();
        PdfWorkspace_ShouldExposeCommentAnnotations();
        PdfWorkspace_ShouldExposeShapeAnnotations();
        PdfWorkspace_ShouldExposeLassoSelectionLayer();
        PdfWorkspace_ShouldRouteLassoSelectionIntoTheHandwritingLayer();
        PdfWorkspace_ShouldDragSelectedLassoContentInsteadOfStartingANewLasso();
        PdfWorkspace_ShouldExposeSelectionStylingActionsAndKeyboardFocus();
        PdfWorkspace_ShouldResizeSelectedLassoInkWithCornerHandles();
        PdfWorkspace_ShouldRenderSelectionHighlightRects();
        PdfWorkspace_ShouldHostTheHandwritingLayerAboveThePageImage();
        PdfWorkspace_ShouldGateTextSelectionByNativeTextAvailability();
        PdfWorkspace_ShouldExposeTouchHandlersAndTouchPanMode();
        PdfWorkspace_ShouldExposeMouseEraserRouting();
        PdfWorkspace_ShouldRemoveTheOuterWorkspaceInset();
    }

    private static XDocument LoadPdfWorkspaceDocument()
    {
        var workspacePath = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml"));

        return XDocument.Load(workspacePath);
    }

    private static void PdfWorkspace_ShouldUseTheRenderedPageImageInsteadOfWebView2()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName.Contains("WebView2", StringComparison.OrdinalIgnoreCase)),
            "The PDF workspace should not keep the WebView2 control.");

        TestAssert.True(
            document.Descendants(ns + "Image").Any(image => (string?)image.Attribute("Source") == "{Binding CurrentPageImage}"),
            "The PDF workspace should bind the central page display to the rendered page image.");
    }

    private static void PdfWorkspace_ShouldExposeAFixedFloatingPager()
    {
        var document = LoadPdfWorkspaceDocument();
        var topLevelGrid = document
            .Descendants()
            .FirstOrDefault(element =>
                element.Name.LocalName == "Grid" &&
                element.Parent?.Name.LocalName == "Border");

        var rowDefinitionCount = topLevelGrid?
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == "Grid.RowDefinitions")
            ?.Elements()
            .Count(element => element.Name.LocalName == "RowDefinition") ?? 0;

        TestAssert.True(
            !document.Descendants().Any(text => text.Name.LocalName == "TextBlock" && (string?)text.Attribute("Text") == "{Binding CurrentPageStatus}"),
            "The workspace should no longer show the document-name and page-status header line.");

        TestAssert.True(
            rowDefinitionCount == 1,
            "The workspace should collapse the PDF area into a single main content row.");

        TestAssert.True(
            document.Descendants().Any(border =>
                border.Name.LocalName == "Border" &&
                (string?)border.Attribute("HorizontalAlignment") == "Right" &&
                (string?)border.Attribute("VerticalAlignment") == "Bottom" &&
                (string?)border.Attribute("Panel.ZIndex") == "20"),
            "The workspace should host the pager as a floating overlay in the PDF area.");

        TestAssert.True(
            document.Descendants().Any(button => button.Name.LocalName == "Button" && (string?)button.Attribute("Content") == "<"),
            "The pager should expose a previous-page button.");

        TestAssert.True(
            document.Descendants().Any(button => button.Name.LocalName == "Button" && (string?)button.Attribute("Content") == ">"),
            "The pager should expose a next-page button.");

        TestAssert.True(
            document.Descendants().Any(text => text.Name.LocalName == "TextBox" &&
                                               ((string?)text.Attribute("Text") ?? string.Empty).Contains("CurrentPageDisplay", StringComparison.Ordinal)),
            "The pager should keep the editable current page counter in the center.");

        TestAssert.True(
            !document.Descendants().Any(button =>
                button.Name.LocalName == "Button" &&
                (((string?)button.Attribute("Content") == "\u4E0A\u4E00\u9875") ||
                 ((string?)button.Attribute("Content") == "\u4E0B\u4E00\u9875"))),
            "The old bottom-page buttons should be removed.");
    }

    private static void PdfWorkspace_ShouldRenderSelectedTextHighlightsAsPlainFill()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(canvas =>
                (string?)canvas.Attribute(xNs + "Name") == "SelectionLayer" &&
                (string?)canvas.Attribute("Panel.ZIndex") == "12"),
            "The workspace should keep the selected-text highlight layer above the page image.");

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border =>
                (string?)border.Attribute("Background") == "#704F7FD8" &&
                (string?)border.Attribute("CornerRadius") == "2" &&
                border.Attribute("BorderBrush") is null &&
                border.Attribute("BorderThickness") is null),
            "The selected-text highlight should render as a plain fill without an outline.");
    }

    private static void PdfWorkspace_ShouldExposeCopyShortcutForSelectedText()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "KeyBinding").Any(binding =>
                (string?)binding.Attribute("Key") == "C" &&
                (string?)binding.Attribute("Modifiers") == "Ctrl" &&
                (string?)binding.Attribute("Command") == "{Binding CopySelectedTextCommand}"),
            "The PDF workspace should bind Ctrl+C to the current native text selection.");
    }

    private static void PdfWorkspace_ShouldExposeCtrlWheelZoomAndUndoRedoHooks()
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("PreviewMouseWheel", StringComparison.Ordinal) &&
            source.Contains("Keyboard.Modifiers", StringComparison.Ordinal) &&
            source.Contains("ZoomIn()", StringComparison.Ordinal) &&
            source.Contains("ZoomOut()", StringComparison.Ordinal),
            "The workspace should still zoom only when Ctrl is held.");

        TestAssert.True(
            source.Contains("public void Undo()", StringComparison.Ordinal) &&
            source.Contains("public void Redo()", StringComparison.Ordinal) &&
            source.Contains("public bool CanUndo", StringComparison.Ordinal) &&
            source.Contains("public bool CanRedo", StringComparison.Ordinal),
            "The workspace should expose undo/redo hooks for routed keyboard commands.");
    }

    private static void PdfWorkspace_ShouldNotRenderWorkspacePlaceholderLayer()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "Border").Any(border =>
                (string?)border.Attribute("Background") == "#F8FAFD"),
            "The workspace should not render the loading placeholder layer.");

        TestAssert.True(
            !document.Descendants(ns + "ProgressBar").Any(),
            "The workspace should not render a loading progress bar.");
    }

    private static void PdfWorkspace_ShouldStillProbeNativeTextForTheCursorHint()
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("HasTextAtAsync", StringComparison.Ordinal),
            "The workspace should still probe native text for the cursor hint.");
    }

    private static void PdfWorkspace_ShouldExposeCommentAnnotations()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(canvas => (string?)canvas.Attribute(xNs + "Name") == "CommentLayer") ||
            document.Descendants(ns + "ItemsControl").Any(items => (string?)items.Attribute("ItemsSource") == "{Binding CurrentPageCommentAnnotations}"),
            "The workspace should expose a dedicated floating layer for page comments.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("Tag") == "CommentAnnotationRoot" &&
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("OpenCommentCommand", StringComparison.Ordinal)),
            "Comment annotations should render as clickable bubble buttons that reopen their content.");

        TestAssert.True(
            source.Contains("EditorToolKind.Comment", StringComparison.Ordinal) &&
            source.Contains("AddCommentAnnotation", StringComparison.Ordinal) &&
            source.Contains("CommentAnnotationRoot", StringComparison.Ordinal),
            "Comment clicks should create a note instead of being ignored.");
    }

    private static void PdfWorkspace_ShouldExposeShapeAnnotations()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "ItemsControl").Any(items => (string?)items.Attribute("ItemsSource") == "{Binding CurrentPageShapeAnnotations}"),
            "The workspace should expose a dedicated floating layer for shape annotations.");

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border => (string?)border.Attribute(xNs + "Name") == "ShapeDraft"),
            "The workspace should keep a visible draft outline while the user drags a shape.");

        TestAssert.True(
            source.Contains("EditorToolKind.Shape", StringComparison.Ordinal) &&
            source.Contains("AddShapeAnnotation", StringComparison.Ordinal) &&
            source.Contains("ShapeDraft", StringComparison.Ordinal),
            "Shape clicks should create a shape annotation instead of being ignored.");
    }

    private static void PdfWorkspace_ShouldExposeLassoSelectionLayer()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(canvas => (string?)canvas.Attribute(xNs + "Name") == "LassoLayer"),
            "The workspace should expose a dedicated floating layer for lasso selection.");

        TestAssert.True(
            document.Descendants(ns + "Polyline").Any(polyline => (string?)polyline.Attribute(xNs + "Name") == "LassoDraft"),
            "The workspace should keep a visible lasso draft while the user drags.");

        TestAssert.True(
            source.Contains("EditorToolKind.Lasso", StringComparison.Ordinal) &&
            source.Contains("ApplyLassoSelection", StringComparison.Ordinal) &&
            source.Contains("LassoDraft", StringComparison.Ordinal),
            "Lasso clicks should be routed to a real selection routine.");
    }

    private static void PdfWorkspace_ShouldRouteLassoSelectionIntoTheHandwritingLayer()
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("GetActiveHandwritingLayer()?.SelectStrokesInsideLasso", StringComparison.Ordinal),
            "The workspace lasso should select hand-drawn strokes as well as annotations.");

        TestAssert.True(
            source.Contains("GetActiveHandwritingLayer()?.ClearInkSelection", StringComparison.Ordinal),
            "Starting a new lasso should clear the previous ink selection.");

        TestAssert.True(
            source.Contains("var completedLasso = _lassoPoints.ToArray()", StringComparison.Ordinal) &&
            source.Contains("ClearLassoDraftVisual();", StringComparison.Ordinal),
            "Finishing a lasso should use a stable point snapshot and then remove the draft outline.");
    }

    private static void PdfWorkspace_ShouldDragSelectedLassoContentInsteadOfStartingANewLasso()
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("_isMovingLassoSelection", StringComparison.Ordinal),
            "The workspace should track a second lasso state for dragging the current selection.");

        TestAssert.True(
            source.Contains("IsLassoSelectionHit", StringComparison.Ordinal) &&
            source.Contains("GetActiveHandwritingLayer()?.IsPointOverSelectedStrokes", StringComparison.Ordinal) &&
            source.Contains("IsSelectedAnnotationAt", StringComparison.Ordinal),
            "Pointer down in an existing lasso selection should be detected before starting a new lasso path.");

        TestAssert.True(
            source.Contains("GetActiveHandwritingLayer()?.MoveSelectedStrokes", StringComparison.Ordinal) &&
            source.Contains("MoveSelectedAnnotations", StringComparison.Ordinal),
            "Dragging a lasso selection should move both selected ink strokes and selected annotations.");

        TestAssert.True(
            source.Contains("SelectAnnotationAt", StringComparison.Ordinal) &&
            source.Contains("SelectStrokeAtPoint", StringComparison.Ordinal),
            "Direct selection should hit-test annotations and ink instead of requiring a lasso first.");
    }

    private static void PdfWorkspace_ShouldResizeSelectedLassoInkWithCornerHandles()
    {
        var document = LoadPdfWorkspaceDocument();
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            !document.Descendants().Any(border =>
                (string?)border.Attribute(xNs + "Name") == "LassoSelectionFrame"),
            "The workspace should not draw a second outer selection frame.");

        TestAssert.True(
            document.Descendants().Count(border =>
                ((string?)border.Attribute("Style")) == "{StaticResource LassoResizeHandleStyle}") >= 8,
            "The workspace should expose four corner and four edge resize handles.");

        var handleNames = document
            .Descendants()
            .Select(element => (string?)element.Attribute(xNs + "Name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.Ordinal);
        TestAssert.True(
            handleNames.Contains("LassoResizeHandleTop") &&
            handleNames.Contains("LassoResizeHandleRight") &&
            handleNames.Contains("LassoResizeHandleBottom") &&
            handleNames.Contains("LassoResizeHandleLeft"),
            "The inner selection outline should support resizing from all four edges.");

        TestAssert.True(
            source.Contains("_isScalingLassoSelection", StringComparison.Ordinal) &&
            source.Contains("IsLassoResizeHandleHit", StringComparison.Ordinal),
            "Pointer down on a lasso resize handle should enter a dedicated scaling state.");

        TestAssert.True(
            source.Contains("GetActiveHandwritingLayer()?.ScaleSelectedStrokes", StringComparison.Ordinal) &&
            source.Contains("ScaleSelectedAnnotations", StringComparison.Ordinal) &&
            source.Contains("CalculateLassoScaleFactors", StringComparison.Ordinal) &&
            source.Contains("UpdateLassoSelectionHandlesVisual", StringComparison.Ordinal),
            "Dragging a resize handle should independently scale selected ink and annotations on both axes.");
    }

    private static void PdfWorkspace_ShouldExposeSelectionStylingActionsAndKeyboardFocus()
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
            "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(path);

        foreach (var member in new[]
        {
            "ApplySelectionColor",
            "ApplySelectionThickness",
            "ApplySelectionFill",
            "FocusWorkspaceForKeyboard",
            "Keyboard.Focus(this)",
        })
        {
            TestAssert.True(source.Contains(member, StringComparison.Ordinal),
                $"PDF workspace should expose {member} for the bottom bar, right-click menu, and keyboard shortcuts.");
        }
    }

    private static void PdfWorkspace_ShouldRenderSelectionHighlightRects()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        TestAssert.True(
            document.Descendants(ns + "ItemsControl").Any(items =>
                (string?)items.Attribute("ItemsSource") == "{Binding SelectedTextHighlights}"),
            "The workspace should render selected text through a dedicated highlight collection.");

        TestAssert.True(
            !document.Descendants(ns + "Canvas").Any(canvas => (string?)canvas.Attribute(xNs + "Name") == "SelectionDraftLayer"),
            "The workspace should not keep the old drag-selection frame layer.");

        TestAssert.True(
            !document.Descendants(ns + "Border").Any(border => (string?)border.Attribute(xNs + "Name") == "SelectionDraft"),
            "The workspace should not render a boxed selection draft.");
    }

    private static void PdfWorkspace_ShouldHostTheHandwritingLayerAboveThePageImage()
    {
        var document = LoadPdfWorkspaceDocument();

        TestAssert.True(
            document.Descendants().Any(element => element.Name.LocalName == "HandwritingLayer"),
            "The PDF workspace should host the handwriting layer above the rendered page image.");
    }

    private static void PdfWorkspace_ShouldGateTextSelectionByNativeTextAvailability()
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("SelectTextAsync"),
            "The PDF workspace should still route drag-selection into the text selection service.");

        TestAssert.True(
            source.Contains("HasTextAtAsync", StringComparison.Ordinal),
            "Select should probe the native text layer at the pointer position before starting text selection.");
    }

    private static void PdfWorkspace_ShouldExposeTouchHandlersAndTouchPanMode()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "ScrollViewer").Any(scrollViewer => (string?)scrollViewer.Attribute("PanningMode") == "None"),
            "Touch panning should start disabled and be enabled only when the Select tool can pan a page.");

        TestAssert.True(
            document.Descendants().Any(element =>
                element.Name.LocalName == "Grid" &&
                (string?)element.Attribute(xNs + "Name") == "PageStage" &&
                (string?)element.Attribute("PreviewTouchDown") == "PageStage_PreviewTouchDown" &&
                (string?)element.Attribute("PreviewTouchMove") == "PageStage_PreviewTouchMove" &&
                (string?)element.Attribute("PreviewTouchUp") == "PageStage_PreviewTouchUp"),
            "The PDF page stage should wire touch input so comment, shape, lasso, and text selection can work on touch.");

        TestAssert.True(
            source.Contains("UpdateTouchPanningMode", StringComparison.Ordinal) &&
            source.Contains("CurrentPageHasNativeText", StringComparison.Ordinal),
            "The page workspace code-behind should derive touch panning from the selected tool and the page's native text flag.");
    }

    private static void PdfWorkspace_ShouldExposeMouseEraserRouting()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("BeginMouseEraser", StringComparison.Ordinal) &&
            source.Contains("ContinueMouseEraser", StringComparison.Ordinal) &&
            source.Contains("EndMouseEraser", StringComparison.Ordinal),
            "PDF page input should expose a complete mouse eraser gesture for single and continuous modes.");
    }

    private static void PdfWorkspace_ShouldRemoveTheOuterWorkspaceInset()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var canvasStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(xNs + "Key") == "WorkspaceCanvasHostStyle");

        var marginSetter = canvasStyle
            .Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Margin");

        TestAssert.Equal("0", (string?)marginSetter.Attribute("Value"), "The workspace canvas should sit flush against the ribbon area.");
    }
}
