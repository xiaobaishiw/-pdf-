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
        PdfWorkspace_ShouldExposeHorizontalWheelAndZoomIndicator();
        PdfWorkspace_ShouldNotRenderWorkspacePlaceholderLayer();
        PdfWorkspace_ShouldStillProbeNativeTextForTheCursorHint();
        PdfWorkspace_ShouldUseTheHandToolOutsideNativeText();
        PdfWorkspace_ShouldExposeCommentAnnotations();
        PdfWorkspace_ShouldExposeInlineCommentSettingsEditor();
        PdfWorkspace_ShouldOpenTheCommentMenuThroughTheBuiltInService();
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
        PdfWorkspace_ShouldExposeMouseLassoRouting();
        PdfWorkspace_ShouldRouteLeftMouseEraserInAllDisplayModes();
        PdfWorkspace_ShouldRemoveTheOuterWorkspaceInset();
        PdfWorkspace_ShouldVirtualizeContinuousPagesAndUseInteractiveSampling();
        PdfWorkspace_ShouldDebounceTextCursorProbes();
        PdfWorkspace_ShouldCoalescePagePanToRenderFrames();
        PdfWorkspace_ShouldKeepZoomAnchoredWithoutPostZoomRelocation();
        PdfWorkspace_ShouldCachePagesDuringSmoothScrollAndTrackRealizedSurfaces();
    }

    private static XDocument LoadPdfWorkspaceDocument(string file = "PdfWorkspace.xaml")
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
            file));

        return XDocument.Load(workspacePath);
    }

    private static void PdfWorkspace_ShouldUseTheRenderedPageImageInsteadOfWebView2()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName.Contains("WebView2", StringComparison.OrdinalIgnoreCase)),
            "The PDF workspace should not keep the WebView2 control.");

        void CheckImage(XDocument view, string full, string preview)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var image = view.Descendants(ns + "Image").Single(e => (string?)e.Attribute(x + "Name") == "PageImage");
            var style = image.Descendants(ns + "Style").Single();
            // A local Source would override the style, even while it is null.
            TestAssert.True(image.Attribute("Source") is null);
            TestAssert.True(style.Elements(ns + "Setter").Any(e =>
                (string?)e.Attribute("Property") == "Source" && (string?)e.Attribute("Value") == full),
                "The full-resolution page image should be the normal source.");
            var pending = style.Descendants(ns + "DataTrigger").Single(e =>
                (string?)e.Attribute("Binding") == full && (string?)e.Attribute("Value") == "{x:Null}");
            TestAssert.True(pending.Elements(ns + "Setter").Any(e =>
                (string?)e.Attribute("Property") == "Source" && (string?)e.Attribute("Value") == preview),
                "Only a preview belonging to this generation can be used while waiting for the page.");
        }

        CheckImage(document, "{Binding CurrentPageImage}", "{Binding CurrentPageThumbnail.RenderedPreview}");
        CheckImage(LoadPdfWorkspaceDocument("ContinuousPageSurface.xaml"),
            "{Binding PageImage}", "{Binding Thumbnail.RenderedPreview}");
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
            .Count(element => element.Name.LocalName == "RowDefinition" && (string?)element.Attribute("Height")=="*") ?? 0;
        var editBar=topLevelGrid?.Elements().Single(e => e.Name.LocalName=="PdfEditBar");
        TestAssert.True((string?)editBar?.Attribute("Grid.Row")=="1" &&
            editBar.Attribute("Visibility")?.Value.Contains("IsPdfEditing")==true,
            "Only the independent editing mode should reserve space below the page.");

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
                int.TryParse((string?)canvas.Attribute("Panel.ZIndex"),out var z) && z>16 && z<20),
            "Text selection must remain above imported pictures and below annotation handles.");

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

    private static void PdfWorkspace_ShouldExposeHorizontalWheelAndZoomIndicator()
    {
        var markup = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml")));
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs")));

        TestAssert.True(markup.Contains("PageZoomDisplay", StringComparison.Ordinal) &&
                        markup.Contains("ZoomOutCommand", StringComparison.Ordinal) &&
                        markup.Contains("ZoomInCommand", StringComparison.Ordinal) &&
                        markup.Contains("ResetZoomCommand", StringComparison.Ordinal),
            "The PDF workspace should expose a visible zoom indicator with direct zoom controls.");
        TestAssert.True(source.Contains("ModifierKeys.Shift", StringComparison.Ordinal) &&
                        source.Contains("ScrollBy(-e.Delta, 0)", StringComparison.Ordinal) &&
                        source.Contains("public void ScrollHorizontalBy", StringComparison.Ordinal),
            "The PDF workspace should route Shift+wheel and horizontal wheel input to horizontal scrolling.");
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
            document.Descendants(ns + "ContextMenu").Any(menu =>
                menu.Descendants(ns + "MenuItem").Any(item => (string?)item.Attribute("Header") == "批注设置") &&
                menu.Descendants(ns + "MenuItem").Any(item => (string?)item.Attribute("Header") == "删除批注")),
            "Comment bubbles should expose settings and delete actions from their context menu.");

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
            document.Descendants(ns + "Rectangle").Any(rectangle => (string?)rectangle.Attribute(xNs + "Name") == "LassoSelectionBox") &&
            document.Descendants(ns + "Rectangle").Any(rectangle => (string?)rectangle.Attribute(xNs + "Name") == "LassoSelectionBoxAccent"),
            "The workspace should render the styled lasso selection box and accent outline.");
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

    private static void PdfWorkspace_ShouldUseTheHandToolOutsideNativeText()
    {
        var document = LoadPdfWorkspaceDocument();
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(sourcePath);
        TestAssert.True(
            document.Descendants().Any(element =>
                element.Name.LocalName == "Grid" &&
                (string?)element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") == "PageStage"),
            "The PDF workspace should keep a dedicated page stage for the hand tool cursor.");
        TestAssert.True(
            source.Contains("BeginMousePan", StringComparison.Ordinal) &&
            source.Contains("Cursors.Hand", StringComparison.Ordinal) &&
            source.Contains("HasTextAtAsync", StringComparison.Ordinal),
            "Mouse selection should probe text first and pan with the hand tool outside selectable text.");
    }

    private static void PdfWorkspace_ShouldExposeInlineCommentSettingsEditor()
    {
        var document = LoadPdfWorkspaceDocument();
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(sourcePath);
        var popoverPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "CommentInlineSettingsPopover.xaml"));
        var popoverSource = File.ReadAllText(popoverPath);

        TestAssert.True(
            document.Descendants().Any(element => (string?)element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") == "CommentInlineSettingsLayer") &&
            document.Descendants().Any(element => element.Name.LocalName == "ContextMenu" && element.Descendants().Any(item => (string?)item.Attribute("Header") == "编辑批注")),
            "Comment bubbles should expose an inline settings layer and an edit context-menu entry.");
        var inlineLayer = document.Descendants().FirstOrDefault(element =>
            (string?)element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") == "CommentInlineSettingsLayer");
        TestAssert.True(
            inlineLayer?.Name.LocalName == "Grid" &&
            inlineLayer.Elements().Any(element => element.Name.LocalName == "CommentInlineSettingsPopover") &&
            (string?)inlineLayer.Attribute("Visibility") == "Collapsed",
            "Comment editing should be an in-window overlay that starts collapsed and is shown by its host workspace.");
        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName == "Popup"),
            "The comment editor must not be hosted in a top-level Popup window; that is what made it oversized and un-clickable.");
        TestAssert.True(
            !source.Contains("CommentInlineSettingsLayer_MouseLeftButtonDown", StringComparison.Ordinal) &&
            source.Contains("CommentInlineSettingsBackdrop_MouseLeftButtonDown", StringComparison.Ordinal) &&
            !source.Contains("CommentInlineSettingsLayer.CustomPopupPlacementCallback", StringComparison.Ordinal),
            "Only the backdrop should dismiss the panel and the placement should be computed inside the workspace.");
        TestAssert.True(
            popoverSource.Contains("ActiveComment.Text", StringComparison.Ordinal) &&
            popoverSource.Contains("ActiveComment.MarkerSize", StringComparison.Ordinal) &&
            popoverSource.Contains("ActiveComment.MarkerCornerRadius", StringComparison.Ordinal) &&
            popoverSource.Contains("ActiveComment.MarkerPadding", StringComparison.Ordinal) &&
            !popoverSource.Contains("IsEnabled=\"{Binding ActiveComment.IsTextComment}\"", StringComparison.Ordinal) &&
            popoverSource.Contains("CloseInlineCommentSettingsCommand", StringComparison.Ordinal) &&
            !popoverSource.Contains("OpenCommentCommand", StringComparison.Ordinal),
            "Inline comment editing should edit content in the same popup instead of opening a second editor window.");
        TestAssert.True(
            document.Descendants().Any(element =>
                element.Name.LocalName == "Button" &&
                ((string?)element.Attribute("Width"))?.Contains("DisplayMarkerSize", StringComparison.Ordinal) == true &&
                ((string?)element.Attribute("ToolTipService.IsEnabled"))?.Contains("ShowHoverPreview", StringComparison.Ordinal) == true),
            "Comment bubbles should use per-annotation size and hover-preview settings instead of fixed dimensions.");
    }

    private static void PdfWorkspace_ShouldOpenTheCommentMenuThroughTheBuiltInService()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(sourcePath);

        var bubble = document.Descendants(ns + "Button")
            .FirstOrDefault(button => (string?)button.Attribute("Tag") == "CommentAnnotationRoot");
        TestAssert.True(bubble is not null, "The PDF workspace should render comment bubbles.");
        TestAssert.True(
            (string?)bubble!.Attribute("PreviewMouseRightButtonUp") is null,
            "Opening the bubble menu from the preview right-button event fights with the built-in ContextMenuService.");

        var menu = bubble.Element(ns + "Button.ContextMenu")?.Element(ns + "ContextMenu");
        TestAssert.True(
            menu is not null &&
            (string?)menu.Attribute("Placement") == "MousePoint" &&
            (string?)menu.Attribute("Opened") == "CommentContextMenu_Opened",
            "The bubble context menu should be opened by the built-in service and configured when it opens.");

        TestAssert.True(
            !source.Contains("420d / dpiScale", StringComparison.Ordinal) &&
            !source.Contains("620d / dpiScale", StringComparison.Ordinal),
            "The inline comment editor is sized in device-independent units and must not divide the caps by the monitor DPI.");

        TestAssert.True(
            source.Contains("private void CommentContextMenu_Opened", StringComparison.Ordinal),
            "The bubble context menu handler referenced by the XAML must exist in the PDF workspace code-behind.");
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

    private static void PdfWorkspace_ShouldExposeMouseLassoRouting()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("BeginMouseEraser", StringComparison.Ordinal) &&
            source.Contains("ContinueMouseEraser", StringComparison.Ordinal) &&
            source.Contains("EndMouseEraser", StringComparison.Ordinal) &&
            source.Contains("BeginMouseLasso", StringComparison.Ordinal) &&
            source.Contains("ContinueMouseLasso", StringComparison.Ordinal) &&
            source.Contains("EndMouseLasso", StringComparison.Ordinal),
            "PDF page input should expose complete mouse eraser and lasso gestures for single and continuous modes.");
    }

    private static void PdfWorkspace_ShouldRouteLeftMouseEraserInAllDisplayModes()
    {
        var workspacePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var workspaceSource = File.ReadAllText(workspacePath);
        var continuousPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "ContinuousPageSurface.xaml.cs"));
        var continuousSource = File.ReadAllText(continuousPath);

        TestAssert.True(
            workspaceSource.Contains("if (_viewModel.InputTool == EditorToolKind.Eraser)", StringComparison.Ordinal) &&
            workspaceSource.Contains("BeginMouseEraser(position)", StringComparison.Ordinal) &&
            workspaceSource.Contains("if (_isMouseErasing)", StringComparison.Ordinal) &&
            workspaceSource.Contains("ContinueMouseEraser(position)", StringComparison.Ordinal) &&
            workspaceSource.Contains("EndMouseEraser();", StringComparison.Ordinal),
            "The PDF page stage must route left mouse down/move/up to the eraser tool.");

        TestAssert.True(
            continuousSource.Contains("if (EditorViewModel.InputTool == EditorToolKind.Eraser)", StringComparison.Ordinal) &&
            continuousSource.Contains("BeginMouseEraser(position)", StringComparison.Ordinal) &&
            continuousSource.Contains("if (_isMouseErasing)", StringComparison.Ordinal) &&
            continuousSource.Contains("ContinueMouseEraser(position)", StringComparison.Ordinal) &&
            continuousSource.Contains("EndMouseEraser();", StringComparison.Ordinal),
            "Continuous pages must route left mouse down/move/up to the eraser tool.");

        // 数位笔提升出的鼠标事件不能重复启动页面级擦除：否则抬笔的 Up 丢失后，
        // 擦除批次会跨工具残留，之后每一笔都会边写边擦。
        TestAssert.True(
            workspaceSource.Contains("e is MouseButtonEventArgs { StylusDevice: not null }", StringComparison.Ordinal) &&
            continuousSource.Contains("e is MouseButtonEventArgs { StylusDevice: not null }", StringComparison.Ordinal),
            "Stylus-promoted mouse input must not start a second page-level eraser.");

        // 捕获丢失和工具切换都必须结束擦除手势。
        TestAssert.True(
            workspaceSource.Contains("CancelActivePointerEdit", StringComparison.Ordinal) &&
            workspaceSource.Contains("EndMouseEraser();", StringComparison.Ordinal) &&
            continuousSource.Contains("CancelActivePointerEdit", StringComparison.Ordinal),
            "PDF page and continuous surfaces must end the eraser gesture when their pointer capture is lost.");

        var stylusStart = continuousSource.IndexOf("private void SurfaceRoot_PreviewStylusDown", StringComparison.Ordinal);
        TestAssert.True(stylusStart >= 0, "Continuous pages must keep a StylusDown entry point.");
        var stylusBodyStart = continuousSource.IndexOf('{', stylusStart);
        var selectIndex = continuousSource.IndexOf("SelectPageFromPointerInteraction(page.PageNumber)", stylusBodyStart, StringComparison.Ordinal);
        var commentIndex = continuousSource.IndexOf("InputTool != EditorToolKind.Comment", stylusBodyStart, StringComparison.Ordinal);
        TestAssert.True(
            selectIndex > stylusBodyStart && commentIndex > selectIndex,
            "The first stylus packet must select the touched page (and arm scroll suppression) before any tool branch runs.");
    }

    private static void PdfWorkspace_ShouldKeepZoomAnchoredWithoutPostZoomRelocation()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs")));

        var imageCaseStart = source.IndexOf("case nameof(EditorViewModel.CurrentPageImage):", StringComparison.Ordinal);
        TestAssert.True(imageCaseStart >= 0, "The workspace should handle page image updates.");
        var imageCaseEnd = source.IndexOf("case nameof(EditorViewModel.CurrentPageLayoutWidth):", imageCaseStart, StringComparison.Ordinal);
        TestAssert.True(imageCaseEnd > imageCaseStart, "The page-image case should stay separate from layout-size changes.");
        TestAssert.True(
            !source[imageCaseStart..imageCaseEnd].Contains("UpdateViewportFitScale", StringComparison.Ordinal),
            "A new page bitmap must not recompute the fit scale: scrollbar visibility changes would nudge PageScale and visibly re-position the page after zooming.");

        var syncStart = source.IndexOf("private void ScheduleZoomScrollSyncEnd()", StringComparison.Ordinal);
        TestAssert.True(syncStart >= 0, "Zoom scroll sync suppression should exist.");
        var syncEnd = source.IndexOf("private void UpdateTouchPanningMode()", syncStart, StringComparison.Ordinal);
        TestAssert.True(syncEnd > syncStart, "The zoom sync method should stay bounded.");
        TestAssert.True(
            !source[syncStart..syncEnd].Contains("SyncContinuousCurrentPageFromViewport", StringComparison.Ordinal),
            "Zooming must not re-derive the current page after the gesture, because that refreshes the page window and re-aligns the viewport.");

        TestAssert.True(
            source.Contains("DispatcherPriority.DataBind, new Action(ApplyPendingZoomAnchor)", StringComparison.Ordinal),
            "Zoom compensation must precede a render already queued by the page size change.");

        TestAssert.True(
            source.Contains("for (var pass = 0; pass < 2; pass++)", StringComparison.Ordinal),
            "Zoom anchoring should settle layout-induced offset changes within the same dispatcher turn.");

        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(
            document.Descendants(ns + "ScrollViewer").Any(scrollViewer =>
                (string?)scrollViewer.Attribute("PreviewTouchDown") == "PageScrollViewer_PreviewTouchDown" &&
                (string?)scrollViewer.Attribute("PreviewTouchMove") == "PageScrollViewer_PreviewTouchMove" &&
                (string?)scrollViewer.Attribute("PreviewTouchUp") == "PageScrollViewer_PreviewTouchUp"),
            "The PDF scroll viewer should own the two-finger pinch lifecycle.");

        TestAssert.True(
            source.Contains("private void BeginPagePinch", StringComparison.Ordinal) &&
            source.Contains("ZoomToPageZoom", StringComparison.Ordinal) &&
            source.Contains("CancelPagePointerInteractionForPinch", StringComparison.Ordinal),
            "Two-finger pinch must cancel single-touch tool interactions before zooming.");

        TestAssert.True(
            source.Contains("EnsureViewportCenterZoomAnchor", StringComparison.Ordinal),
            "Toolbar and keyboard zoom must anchor at the viewport center instead of relocating the page from its top-left corner.");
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

    private static void PdfWorkspace_ShouldVirtualizeContinuousPagesAndUseInteractiveSampling()
    {
        var document = LoadPdfWorkspaceDocument();
        var markup = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml")));

        TestAssert.True(
            markup.Contains("VirtualizingStackPanel", StringComparison.Ordinal) &&
            markup.Contains("VirtualizationMode=\"Recycling\"", StringComparison.Ordinal) &&
            markup.Contains("CanContentScroll=\"True\"", StringComparison.Ordinal),
            "Continuous PDF pages should use a recycling virtualizing panel with pixel scrolling enabled.");
        TestAssert.True(
            !markup.Contains("LowQuality", StringComparison.Ordinal),
            "Page images must keep high-quality sampling while zooming; flipping sampling modes produces visible shimmer/flash.");
    }

    private static void PdfWorkspace_ShouldDebounceTextCursorProbes()
    {
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var source = File.ReadAllText(sourcePath);

        TestAssert.True(
            source.Contains("TextCursorProbeDebounce", StringComparison.Ordinal) &&
            source.Contains("Task.Delay(TextCursorProbeDebounce", StringComparison.Ordinal),
            "PDF text cursor probes should be debounced instead of parsing on every mouse packet.");
    }

    private static void PdfWorkspace_ShouldCoalescePagePanToRenderFrames()
    {
        var pdfWorkspacePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var continuousSurfacePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "ContinuousPageSurface.xaml.cs"));
        var pdfWorkspaceSource = File.ReadAllText(pdfWorkspacePath);
        var continuousSurfaceSource = File.ReadAllText(continuousSurfacePath);

        TestAssert.True(
            pdfWorkspaceSource.Contains("QueueMousePan", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("ApplyPendingMousePan", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("DispatcherPriority.Render", StringComparison.Ordinal),
            "Single-page PDF panning should submit scroll offsets once per render frame.");
        TestAssert.True(
            continuousSurfaceSource.Contains("QueueMousePan", StringComparison.Ordinal) &&
            continuousSurfaceSource.Contains("ApplyPendingMousePan", StringComparison.Ordinal) &&
            continuousSurfaceSource.Contains("DispatcherPriority.Render", StringComparison.Ordinal),
            "Continuous PDF panning should submit parent scroll offsets once per render frame.");
    }

    private static void PdfWorkspace_ShouldCachePagesDuringSmoothScrollAndTrackRealizedSurfaces()
    {
        var pdfWorkspacePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "PdfWorkspace.xaml.cs"));
        var continuousSurfacePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "ContinuousPageSurface.xaml.cs"));
        var pdfWorkspaceSource = File.ReadAllText(pdfWorkspacePath);
        var continuousSurfaceSource = File.ReadAllText(continuousSurfacePath);

        // 滚轮平滑滚动与白板一样启用位图缓存：滚动帧只做位图位移，
        // 不再每帧重绘页面位图 + 矢量笔迹。
        TestAssert.True(
            pdfWorkspaceSource.Contains("AnimationStateChanged += OnSmoothScrollAnimationStateChanged", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("BeginContinuousPanRenderingCache()", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("AttachSinglePageRenderingCache()", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("ScheduleScrollRenderingCacheRelease()", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("EnsureScrollRenderingCachesForUserScroll()", StringComparison.Ordinal),
            "PDF smooth scrolling should raster-cache visible pages and release the cache after the gesture.");

        // 书写/选择/缩放开始时必须立即撤销缓存，避免实时笔迹被冻进位图。
        TestAssert.True(
            pdfWorkspaceSource.Contains("StopScrollAnimationForPageInteraction()", StringComparison.Ordinal) &&
            continuousSurfaceSource.Contains("StopScrollAnimationForPageInteraction()", StringComparison.Ordinal) &&
            continuousSurfaceSource.Contains("SurfaceRoot_PreviewStylusDown", StringComparison.Ordinal),
            "Page interaction must stop smooth scrolling and detach the raster cache before ink can be drawn.");

        // 滚动同步只遍历已实页容器，不再每帧递归整棵视觉树。
        TestAssert.True(
            pdfWorkspaceSource.Contains("RegisterContinuousPageSurface", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("UnregisterContinuousPageSurface", StringComparison.Ordinal) &&
            pdfWorkspaceSource.Contains("_realizedContinuousSurfaces", StringComparison.Ordinal) &&
            !pdfWorkspaceSource.Contains("FindVisualChildren<ContinuousPageSurface>(PageScrollViewer)", StringComparison.Ordinal),
            "Continuous scroll sync must walk the registered realized page surfaces instead of the whole visual tree.");

        TestAssert.True(
            continuousSurfaceSource.Contains("RegisterContinuousPageSurface(this)", StringComparison.Ordinal) &&
            continuousSurfaceSource.Contains("UnregisterContinuousPageSurface(this)", StringComparison.Ordinal),
            "Continuous page surfaces must register/unregister with their owning PDF workspace.");
    }
}
