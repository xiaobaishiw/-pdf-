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
        WhiteboardWorkspace_ShouldPrepareViewportBeforeFirstStylusInput();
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
                        source.Contains("EndMouseEraser", StringComparison.Ordinal),
            "Whiteboard should keep Space-pan while routing right mouse to the eraser.");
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
}
