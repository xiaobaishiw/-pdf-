using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class EditorLayoutTemplateTests
{
    public static void Run()
    {
        EditorLayout_ShouldKeepOnlyThumbnailCardsAndPageNumbers();
        EditorLayout_ThumbnailCards_ShouldKeepCurrentPageBadge();
        EditorLayout_ThumbnailCards_ShouldBindRealPreviewImage();
        EditorLayout_ShouldRemoveTheBottomContentGap();
        EditorLayout_ShouldRouteUndoAndRedoThroughTheWorkspace();
        EditorLayout_ShouldRouteSelectionShortcutsThroughTheActiveWorkspace();
        EditorLayout_ShouldKeepStylusShortcutEraserOnTheExplicitSideButtonPath();
        EditorLayout_ShouldExposeSelectionActionBarAndContextMenu();
        EditorLayout_ShouldProtectInteractiveControlNavigation();
    }

    private static XDocument LoadEditorLayoutDocument()
    {
        var editorLayoutPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "EditorLayout.xaml"));

        return XDocument.Load(editorLayoutPath);
    }

    private static string LoadEditorLayoutSource()
    {
        var sourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs"));
        return File.ReadAllText(sourcePath);
    }

    private static void EditorLayout_ShouldKeepOnlyThumbnailCardsAndPageNumbers()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u9875\u9762\u7F29\u7565\u56FE\u5BFC\u822A"),
            "The thumbnail sidebar header should be removed.");

        TestAssert.True(
            !document.Descendants(ns + "Button").Any(button =>
            {
                var content = (string?)button.Attribute("Content");
                return content == "\u6536\u8D77"
                    || content == "\u771F\u5B9E PDF"
                    || content == "\u6D3B\u8DC3\u9875\u7801"
                    || content == "\u7F29\u7565\u56FE\u8054\u52A8";
            }),
            "The thumbnail sidebar should no longer keep the auxiliary top action buttons.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding Title}"),
            "Thumbnail cards should no longer bind a title line.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding DocumentTitle}"),
            "The sidebar footer should be removed.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding DocumentSourceLabel}"),
            "The sidebar footer should be removed.");
    }

    private static void EditorLayout_ThumbnailCards_ShouldKeepCurrentPageBadge()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding PageNumber}"),
            "Each thumbnail card should still show its page number below the preview.");

        TestAssert.True(
            document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u5F53\u524D\u9875\u9762"),
            "The active thumbnail badge should still be present.");
    }

    private static void EditorLayout_ThumbnailCards_ShouldBindRealPreviewImage()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Image").Any(image => (string?)image.Attribute("Source") == "{Binding PreviewImage}"),
            "The thumbnail card should bind to the rendered page preview image.");

        TestAssert.True(
            !document.Descendants(ns + "Rectangle").Any(rectangle => (string?)rectangle.Attribute("Fill") == "#D9E6FB"),
            "The simulated content lines should be removed from the thumbnail card.");
    }

    private static void EditorLayout_ShouldRemoveTheBottomContentGap()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var contentGridStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ContentGridStyle");

        var marginSetter = contentGridStyle
            .Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Margin");

        TestAssert.Equal("10,0,10,0", (string?)marginSetter.Attribute("Value"), "The content grid should no longer keep a bottom gap under the ribbon.");
    }

    private static void EditorLayout_ShouldRouteUndoAndRedoThroughTheWorkspace()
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
            "EditorLayout.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("ApplicationCommands.Undo", StringComparison.Ordinal) &&
            source.Contains("ApplicationCommands.Redo", StringComparison.Ordinal) &&
            source.Contains("Workspace.Undo()", StringComparison.Ordinal) &&
            source.Contains("Workspace.Redo()", StringComparison.Ordinal),
            "The editor layout should route the routed undo/redo commands into the workspace control.");
    }

    private static void EditorLayout_ShouldRouteSelectionShortcutsThroughTheActiveWorkspace()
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
            "EditorLayout.xaml.cs"));
        var source = File.ReadAllText(path);

        foreach (var shortcut in new[] { "SelectAllEditableContent", "ClearEditableSelection", "NudgeSelection", "DeleteSelection", "ScaleSelection" })
        {
            TestAssert.True(source.Contains(shortcut, StringComparison.Ordinal),
                $"The editor layout should route {shortcut} to the active workspace.");
        }

        TestAssert.True(
            source.Contains("isTextInputFocused", StringComparison.Ordinal) &&
            source.Contains("TextBoxBase", StringComparison.Ordinal),
            "Selection shortcuts should not steal normal text editing from a comment editor.");
    }

    private static void EditorLayout_ShouldKeepStylusShortcutEraserOnTheExplicitSideButtonPath()
    {
        var source = LoadEditorLayoutSource();
        TestAssert.True(
            source.Contains("BeginStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("EndStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("ResolveTemporaryStylusButtonTool", StringComparison.Ordinal) &&
            source.Contains("EditorToolKind.Select", StringComparison.Ordinal) &&
            source.Contains("e.InAir", StringComparison.Ordinal),
            "The side-button eraser path should remain explicitly filtered to hovering stylus-button gestures.");
    }

    private static void EditorLayout_ShouldExposeSelectionActionBarAndContextMenu()
    {
        var document = LoadEditorLayoutDocument();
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
            "EditorLayout.xaml.cs"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border => ((string?)border.Attribute("Visibility"))?.Contains("HasEditableSelection", StringComparison.Ordinal) == true),
            "A bottom selection action bar should appear only when editable content is selected.");

        TestAssert.True(
            document.Descendants(ns + "ContextMenu").Any() &&
            document.Descendants(ns + "MenuItem").Any(item => (string?)item.Attribute("Header") == "删除选中内容"),
            "The workspace should expose a right-click selection menu with the same editing actions.");

        foreach (var handler in new[]
        {
            "SelectionColorButton_Click",
            "SelectionThicknessButton_Click",
            "SelectionFillButton_Click",
            "SelectionDeleteButton_Click",
            "SelectionColorMenuItem_Click",
            "SelectionThicknessMenuItem_Click",
            "SelectionFillMenuItem_Click",
            "SelectionDeleteMenuItem_Click",
        })
        {
            TestAssert.True(source.Contains(handler, StringComparison.Ordinal),
                $"The editor layout should route {handler} through shared selection-edit actions.");
        }

        TestAssert.True(
            source.Contains("WorkspaceHost_PreviewMouseDown", StringComparison.Ordinal) &&
            source.Contains("SelectAtMiddleButton", StringComparison.Ordinal) &&
            source.Contains("BeginRightButtonEraser", StringComparison.Ordinal),
            "Middle mouse should select under the pointer and right mouse should start the eraser gesture.");

        TestAssert.True(
            source.Contains("PreviewStylusButtonDownEvent", StringComparison.Ordinal) &&
            source.Contains("WorkspaceHost_PreviewStylusButtonDown", StringComparison.Ordinal) &&
            source.Contains("editor.BeginTemporaryEraser()", StringComparison.Ordinal) &&
            source.Contains("editor.BeginTemporarySelection()", StringComparison.Ordinal) &&
            source.Contains("RestoreStylusButtonTool", StringComparison.Ordinal),
            "A held stylus side button should temporarily activate the eraser and restore the previous tool on release.");

        TestAssert.True(
            source.Contains("EndTemporaryEraser()", StringComparison.Ordinal),
            "Releasing the stylus side button should end only the temporary eraser state.");

        var editorViewModelPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "ViewModels",
            "EditorViewModel.cs"));
        var editorViewModelSource = File.ReadAllText(editorViewModelPath);
        TestAssert.True(
            editorViewModelSource.Contains("DisplayedTool", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("IsTemporaryEraserActive", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("BeginTemporaryEraser", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("EndTemporaryEraser", StringComparison.Ordinal),
            "Temporary stylus erasing must be isolated from the persisted SelectedTool state.");

        TestAssert.True(
            source.Contains("IsWorkspaceCanvasInputSource", StringComparison.Ordinal) &&
            source.Contains("ReferenceEquals(current, Workspace)", StringComparison.Ordinal) &&
            source.Contains("ReferenceEquals(current, WhiteboardWorkspace)", StringComparison.Ordinal),
            "Mouse and stylus gestures should be limited to the PDF or whiteboard canvas and not steal toolbar input.");

        TestAssert.True(
            source.Contains("_activeStylusDevice", StringComparison.Ordinal) &&
            source.Contains("_stylusTipIsDown = true", StringComparison.Ordinal) &&
            source.Contains("_restoreStylusToolAfterTipUp", StringComparison.Ordinal),
            "The stylus side-button gesture should also work when the side button is pressed after the pen tip has already touched the canvas.");

        TestAssert.True(
            source.Contains("Stylus.PreviewStylusMoveEvent", StringComparison.Ordinal) &&
            source.Contains("BeginStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("ContinueStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("EndStylusButtonEraser", StringComparison.Ordinal),
            "The held stylus eraser must erase directly from stylus down/move/up packets instead of only changing the selected tool.");

        TestAssert.True(
            source.Contains("_stylusButtonIsDown", StringComparison.Ordinal) &&
            source.Contains("_stylusButtonIsDown = false", StringComparison.Ordinal),
            "Stylus erasing must stop immediately when the barrel button is released, even if the pen tip remains down.");

        TestAssert.True(
            source.Contains("ResolveTemporaryStylusButtonTool", StringComparison.Ordinal) &&
            source.Contains("TryBeginStylusKeyboardShortcut", StringComparison.Ordinal) &&
            source.Contains("if (!e.InAir)", StringComparison.Ordinal) &&
            source.Contains("_stylusButtonGuid", StringComparison.Ordinal) &&
            source.Contains("e.StylusButton?.Guid", StringComparison.Ordinal) &&
            source.Contains("name.Contains(\"Barrel\"", StringComparison.Ordinal) &&
            source.Contains("name.Contains(\"Side\"", StringComparison.Ordinal) &&
            source.Contains("name.Contains(\"Button2\"", StringComparison.Ordinal),
            "Only hovering pen side/barrel buttons may activate isolated temporary erasing or selection; normal tip-down packets must keep the selected tool and cannot release a different button gesture.");

        TestAssert.True(
            source.Contains("RestoreWorkspaceKeyboardFocus", StringComparison.Ordinal) &&
            source.Contains("DispatcherPriority.Input", StringComparison.Ordinal) &&
            source.Contains("new Action(FocusActiveWorkspace)", StringComparison.Ordinal),
            "Selection action buttons and context-menu actions should return keyboard focus to the workspace.");
    }

    private static void EditorLayout_ShouldProtectInteractiveControlNavigation()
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
            "EditorLayout.xaml.cs"));
        var source = File.ReadAllText(path);

        foreach (var control in new[] { "Slider", "ScrollBar", "ComboBox", "Selector", "ButtonBase" })
        {
            TestAssert.True(source.Contains(control, StringComparison.Ordinal),
                $"Arrow-key routing should preserve navigation for {control}.");
        }

        TestAssert.True(
            source.Contains("Workspace.HasLassoSelection", StringComparison.Ordinal) &&
            source.Contains("ZoomIn()", StringComparison.Ordinal) &&
            source.Contains("ZoomOut()", StringComparison.Ordinal),
            "Zoom commands should zoom the document when no editable selection exists.");

        TestAssert.True(
            source.Contains("HasSelectedImageAnnotations", StringComparison.Ordinal) &&
            source.Contains("ModifierKeys.Control", StringComparison.Ordinal) &&
            source.Contains("ModifierKeys.Alt", StringComparison.Ordinal),
            "The bare R image-rotation shortcut should not steal Ctrl+Alt+R from recognition mode.");

        TestAssert.True(
            source.Contains("AddPagePopup.IsOperationInProgress", StringComparison.Ordinal) &&
            source.Contains("WhiteMarginPopup.IsOperationInProgress", StringComparison.Ordinal),
            "The popup scrim should not close an overlay while a page mutation is still running.");

        var whiteMarginPath = Path.GetFullPath(Path.Combine(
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
            "WhiteMarginOverlay.xaml.cs"));
        var whiteMarginSource = File.ReadAllText(whiteMarginPath);
        TestAssert.True(
            whiteMarginSource.Contains("public bool IsOperationInProgress => _isApplying", StringComparison.Ordinal),
            "The white-margin overlay should expose its in-progress state to prevent accidental dismissal.");
    }
}
