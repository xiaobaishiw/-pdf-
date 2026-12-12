using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class WhiteboardWorkspaceTemplateTests
{
    public static void Run()
    {
        WhiteboardWorkspace_ShouldExposeLassoLayerAndResizeHandles();
        WhiteboardWorkspace_ShouldExposeLassoInteractionAndCommandSurface();
        WhiteboardWorkspace_ShouldExposeSelectionStylingActionsAndKeyboardFocus();
        WhiteboardWorkspace_ShouldKeepCommentCardsScreenSized();
        WhiteboardWorkspace_ShouldAnchorCommentBubblesByTheirCenter();
        WhiteboardWorkspace_ShouldOpenTheCommentMenuThroughTheBuiltInService();
        WhiteboardWorkspace_ShouldUseAnAdaptiveCommentSettingsPopup();
        WhiteboardWorkspace_ShouldAnchorBackgroundToWorldOrigin();
        WhiteboardWorkspace_ShouldPrepareViewportBeforeFirstStylusInput();
        WhiteboardWorkspace_ShouldCoalescePointerZoomToRenderFrames();
        WhiteboardWorkspace_ShouldExposeHorizontalWheelRouting();
        WhiteboardWorkspace_ShouldRouteLeftMouseEraserLifecycle();
        WhiteboardWorkspace_ShouldExposeTwoFingerPinchZoom();
        WhiteboardWorkspace_ShouldKeepFullPaperAtSmallZoom();
    }

    private static void WhiteboardWorkspace_ShouldKeepFullPaperAtSmallZoom()
    {
        var document = LoadWorkspaceDocument();
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var world = document.Descendants().Single(node => (string?)node.Attribute(x + "Name") == "World");
        TestAssert.Equal("WorldExtent", (string?)world.Parent?.Attribute(x + "Name"));
        TestAssert.Equal("Canvas", world.Parent?.Name.LocalName,
            "A Grid clips the unscaled paper to its smaller layout slot before RenderTransform.");
        var preview = world.Elements().Single(node => (string?)node.Attribute(x + "Name") == "InkPreview");
        TestAssert.Equal("False", (string?)preview.Attribute("IsHitTestVisible"));
        TestAssert.Equal("0", (string?)preview.Attribute("Opacity"));
        TestAssert.Equal((string?)world.Attribute("Width"), (string?)preview.Attribute("Width"));
        TestAssert.Equal((string?)world.Attribute("Height"), (string?)preview.Attribute("Height"));
    }

    private static XDocument LoadWorkspaceDocument()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "WhiteboardWorkspace.xaml"));
        return XDocument.Load(path);
    }

    private static string LoadWorkspaceSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "WhiteboardWorkspace.xaml.cs"));
        return File.ReadAllText(path);
    }

    private static string LoadWorkspaceMarkup()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "WhiteboardWorkspace.xaml"));
        return File.ReadAllText(path);
    }

    private static void WhiteboardWorkspace_ShouldExposeLassoLayerAndResizeHandles()
    {
        var document = LoadWorkspaceDocument();
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var names = document.Descendants()
            .Select(element => (string?)element.Attribute(xNs + "Name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        TestAssert.True(names.Contains("LassoLayer"), "Whiteboard should expose a lasso overlay layer.");
        TestAssert.True(names.Contains("LassoDraft"), "Whiteboard should expose a lasso draft path.");
        TestAssert.True(names.Contains("LassoResizeHandleTopLeft") &&
                        names.Contains("LassoResizeHandleTop") &&
                        names.Contains("LassoResizeHandleTopRight") &&
                        names.Contains("LassoResizeHandleRight") &&
                        names.Contains("LassoResizeHandleBottomLeft") &&
                        names.Contains("LassoResizeHandleBottom") &&
                        names.Contains("LassoResizeHandleBottomRight") &&
                        names.Contains("LassoResizeHandleLeft"),
            "Whiteboard lasso should expose eight resize handles.");
    }

    private static void WhiteboardWorkspace_ShouldExposeLassoInteractionAndCommandSurface()
    {
        var source = LoadWorkspaceSource();
        foreach (var member in new[]
                 {
                     "SelectStrokesInsideLasso",
                     "ApplyLassoSelection",
                     "MoveLassoSelection",
                     "ScaleLassoSelection",
                     "DeleteSelection",
                     "NudgeSelection",
                     "SelectAllEditableContent",
                     "ClearEditableSelection",
                     "CaptureCurrentHandwritingDocumentState",
                     "RestoreHandwritingDocumentState",
                     "World_LostMouseCapture",
                 })
        {
            TestAssert.True(source.Contains(member, StringComparison.Ordinal),
                $"Whiteboard lasso should expose {member}.");
        }

        TestAssert.True(source.Contains("Keyboard.IsKeyDown(Key.Space)", StringComparison.Ordinal) &&
                        source.Contains("BeginMouseEraser", StringComparison.Ordinal) &&
                        source.Contains("ContinueMouseEraser", StringComparison.Ordinal) &&
                        source.Contains("EndMouseEraser", StringComparison.Ordinal) &&
                        source.Contains("BeginMouseLasso", StringComparison.Ordinal) &&
                        source.Contains("ContinueMouseLasso", StringComparison.Ordinal) &&
                        source.Contains("EndMouseLasso", StringComparison.Ordinal),
            "Whiteboard should keep Space-pan while exposing mouse eraser and lasso routing.");
    }

    private static void WhiteboardWorkspace_ShouldExposeTwoFingerPinchZoom()
    {
        var document = LoadWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var source = LoadWorkspaceSource();

        TestAssert.True(
            document.Descendants(ns + "ScrollViewer").Any(scrollViewer =>
                (string?)scrollViewer.Attribute("PreviewTouchDown") == "Viewport_PreviewTouchDown" &&
                (string?)scrollViewer.Attribute("PreviewTouchMove") == "Viewport_PreviewTouchMove" &&
                (string?)scrollViewer.Attribute("PreviewTouchUp") == "Viewport_PreviewTouchUp"),
            "The whiteboard viewport should own the two-finger pinch lifecycle.");

        TestAssert.True(
            source.Contains("private void BeginPinchZoom", StringComparison.Ordinal) &&
            source.Contains("QueuePinchZoom", StringComparison.Ordinal) &&
            source.Contains("SetWhiteboardViewport", StringComparison.Ordinal),
            "Whiteboard pinch must zoom and pan around the pinched world point.");
    }

    private static void WhiteboardWorkspace_ShouldRouteLeftMouseEraserLifecycle()
    {
        var source = LoadWorkspaceSource();
        TestAssert.True(
            source.Contains("else if (_viewModel.InputTool == EditorToolKind.Eraser)", StringComparison.Ordinal) &&
            source.Contains("BeginMouseEraser(point)", StringComparison.Ordinal) &&
            source.Contains("ContinueMouseEraser(e.GetPosition(World))", StringComparison.Ordinal) &&
            source.Contains("EndMouseEraser();", StringComparison.Ordinal),
            "Whiteboard left mouse down/move/up must route through the mouse eraser lifecycle.");

        // 数位笔提升出的鼠标事件由 InkLayer 自己擦除；工作区不能再开一条
        // 鼠标擦除路径，否则抬笔 Up 丢失后擦除状态会跨工具残留。
        TestAssert.True(
            source.Contains("if (e.StylusDevice is null)", StringComparison.Ordinal),
            "Whiteboard mouse eraser must not start for stylus-promoted mouse input.");

        // 捕获丢失/工具切换都必须结束擦除批次。
        var lostCaptureStart = source.IndexOf("private void World_LostMouseCapture", StringComparison.Ordinal);
        var lostCaptureEnd = lostCaptureStart < 0
            ? -1
            : source.IndexOf("private void World_LostTouchCapture", lostCaptureStart, StringComparison.Ordinal);
        TestAssert.True(
            lostCaptureStart >= 0 && lostCaptureEnd > lostCaptureStart &&
            source[lostCaptureStart..lostCaptureEnd].Contains("EndMouseEraser();", StringComparison.Ordinal),
            "Whiteboard must end an active mouse eraser when pointer capture is lost.");

        var toolChangedStart = source.IndexOf("private void ViewModelOnPropertyChanged", StringComparison.Ordinal);
        var toolChangedBody = toolChangedStart < 0 ? string.Empty : source[toolChangedStart..];
        TestAssert.True(
            toolChangedBody.Contains("EditorViewModel.SelectedTool", StringComparison.Ordinal) &&
            toolChangedBody.Contains("EndMouseEraser();", StringComparison.Ordinal),
            "Whiteboard must end an active mouse eraser when the selected tool changes.");
    }

    private static void WhiteboardWorkspace_ShouldExposeSelectionStylingActionsAndKeyboardFocus()
    {
        var source = LoadWorkspaceSource();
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
                $"Whiteboard workspace should expose {member} for the bottom bar, right-click menu, and keyboard shortcuts.");
        }
    }

    private static void WhiteboardWorkspace_ShouldKeepCommentCardsScreenSized()
    {
        var document = LoadWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        TestAssert.True(
            document.Descendants(ns + "Border").Any(border =>
                (string?)border.Attribute(xNs + "Name") == "CommentHoverPreview") &&
            document.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("Tag") == "CommentAnnotationRoot"),
            "Whiteboard comments should use compact bubble markers with a hover preview.");
    }

    private static void WhiteboardWorkspace_ShouldAnchorCommentBubblesByTheirCenter()
    {
        var document = LoadWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var commentCanvas = document.Descendants(ns + "ItemsControl")
            .FirstOrDefault(items => (string?)items.Attribute("ItemsSource") == "{Binding CurrentPageCommentAnnotations}");
        var containerStyle = commentCanvas?
            .Descendants(ns + "Style")
            .FirstOrDefault(style => (string?)style.Attribute("TargetType") == "ContentPresenter");
        foreach (var (property, binding) in new[] { ("Canvas.Left", "{Binding X}"), ("Canvas.Top", "{Binding Y}") })
        {
            var setter = containerStyle?
                .Descendants(ns + "Setter")
                .FirstOrDefault(candidate => (string?)candidate.Attribute("Property") == property);

            TestAssert.True(
                (string?)setter?.Attribute("Value") == binding,
                $"Whiteboard comment bubbles must be positioned from their document scaled display position ({property}).");
        }

        var bubbleButton = document.Descendants(ns + "Button")
            .FirstOrDefault(button => (string?)button.Attribute("Tag") == "CommentAnnotationRoot");
        TestAssert.True(
            ((string?)bubbleButton?.Attribute("Width"))?.Contains("DisplayMarkerSize", StringComparison.Ordinal) == true &&
            ((string?)bubbleButton?.Attribute("Height"))?.Contains("DisplayMarkerSize", StringComparison.Ordinal) == true,
            "Whiteboard comment bubbles must use the document scaled marker size so they zoom with the page.");

        var preview = document.Descendants(ns + "Border")
            .FirstOrDefault(border => (string?)border.Attribute(xNs + "Name") == "CommentHoverPreview");
        TestAssert.True(
            preview?.Elements(ns + "Viewbox").Any() == true,
            "The whiteboard hover preview must scale together with its compensated size.");

        var source = LoadWorkspaceSource();
        TestAssert.True(
            source.Contains("WhiteboardZoom", StringComparison.Ordinal) &&
            source.Contains("CommentHoverPreview.Width", StringComparison.Ordinal),
            "The whiteboard hover preview must compensate the viewport zoom like the bubbles do.");
    }

    private static void WhiteboardWorkspace_ShouldOpenTheCommentMenuThroughTheBuiltInService()
    {
        var document = LoadWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var bubble = document.Descendants(ns + "Button")
            .FirstOrDefault(button => (string?)button.Attribute("Tag") == "CommentAnnotationRoot");
        TestAssert.True(bubble is not null, "The whiteboard should render comment bubbles.");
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
            LoadWorkspaceSource().Contains("private void CommentContextMenu_Opened", StringComparison.Ordinal),
            "The bubble context menu handler referenced by the XAML must exist in the whiteboard code-behind.");
    }

    private static void WhiteboardWorkspace_ShouldUseAnAdaptiveCommentSettingsPopup()
    {
        var document = LoadWorkspaceDocument();
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var inlineLayer = document.Descendants().FirstOrDefault(element =>
            (string?)element.Attribute(xNs + "Name") == "CommentInlineSettingsLayer");

        TestAssert.True(
            inlineLayer?.Name.LocalName == "Grid" &&
            inlineLayer.Elements().Any(element => element.Name.LocalName == "CommentInlineSettingsPopover") &&
            (string?)inlineLayer.Attribute("Visibility") == "Collapsed",
            "Whiteboard comment editing should be an in-window overlay that starts collapsed and is shown by its host workspace.");
        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName == "Popup"),
            "The whiteboard comment editor must not be hosted in a top-level Popup window; the zoomed world made it oversized and un-clickable.");
        TestAssert.True(
            inlineLayer?.Ancestors().Any(ancestor => (string?)ancestor.Attribute(xNs + "Name") == "World") == false,
            "The inline editor must sit outside the zoomed world so its size stays constant on screen.");
    }

    private static void WhiteboardWorkspace_ShouldAnchorBackgroundToWorldOrigin()
    {
        var source = LoadWorkspaceMarkup();
        TestAssert.True(
            source.Contains("WhiteboardBackgroundOriginX", StringComparison.Ordinal) &&
            source.Contains("WhiteboardBackgroundOriginY", StringComparison.Ordinal),
            "Whiteboard background brushes should use the persisted world origin.");
    }

    private static void WhiteboardWorkspace_ShouldPrepareViewportBeforeFirstStylusInput()
    {
        var source = LoadWorkspaceSource();
        TestAssert.True(
            source.Contains("World_PreviewStylusDown", StringComparison.Ordinal) &&
            source.Contains("firstStylusViewportStabilizationPending", StringComparison.Ordinal) &&
            source.Contains("TryRestoreInitialViewportImmediately", StringComparison.Ordinal) &&
            source.Contains("_viewportRestoreVersion++", StringComparison.Ordinal) &&
            source.Contains("Viewport.UpdateLayout()", StringComparison.Ordinal),
            "The whiteboard should finish its pending viewport restore before the first stylus packet.");

        var stylusDownStart = source.IndexOf("private void World_PreviewStylusDown", StringComparison.Ordinal);
        var stylusUpStart = source.IndexOf("private void World_StylusUp", stylusDownStart, StringComparison.Ordinal);
        TestAssert.True(stylusDownStart >= 0 && stylusUpStart > stylusDownStart,
            "The whiteboard should expose a bounded stylus input lifecycle.");
        var stylusDownBody = source[stylusDownStart..stylusUpStart];
        TestAssert.True(!stylusDownBody.Contains("ScrollWorldPointToViewportPoint", StringComparison.Ordinal),
            "The first stylus packet must not move the ScrollViewer while InkCanvas resolves its coordinates.");
        TestAssert.True(source.Contains("_isStylusStrokeActive", StringComparison.Ordinal) &&
                        source.Contains("anchorWorldPoint + contentShift", StringComparison.Ordinal) &&
                        source.Contains("_isStylusStrokeActive ||", StringComparison.Ordinal),
            "Whiteboard scrolling should stay locked during stylus input and restore the pre-growth anchor.");
    }

    private static void WhiteboardWorkspace_ShouldExposeHorizontalWheelRouting()
    {
        var source = LoadWorkspaceSource();
        TestAssert.True(source.Contains("ScrollWhiteboardWheel(-e.Delta, 0)", StringComparison.Ordinal) &&
                        source.Contains("public void ScrollHorizontalBy", StringComparison.Ordinal),
            "The whiteboard should route Shift+wheel and native horizontal wheel input to horizontal scrolling.");
    }

    private static void WhiteboardWorkspace_ShouldCoalescePointerZoomToRenderFrames()
    {
        var source = LoadWorkspaceSource();

        TestAssert.True(
            source.Contains("_pointerZoomOperation", StringComparison.Ordinal) &&
            source.Contains("DispatcherPriority.DataBind, new Action(ApplyPointerZoom)", StringComparison.Ordinal) &&
            source.Contains("CancelPendingPointerZoom", StringComparison.Ordinal),
            "Pointer zoom should coalesce wheel packets and apply offsets before rendering.");
    }
}
