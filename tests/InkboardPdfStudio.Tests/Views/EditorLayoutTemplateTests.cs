using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class EditorLayoutTemplateTests
{
    public static void Run()
    {
        EditorLayout_ShouldKeepOnlyThumbnailCardsAndPageNumbers();
        SaveFeedback_ShouldOverlayTheSharedWorkspace();
        EditorLayout_ThumbnailCards_ShouldKeepCurrentPageBadge();
        EditorLayout_ThumbnailCards_ShouldBindRealPreviewImage();
        EditorLayout_ThumbnailCards_ShouldExposeLayerRenameActions();
        EditorLayout_ShouldExposeSidebarCloseButtons();
        EditorLayout_ShouldRemoveTheBottomContentGap();
        EditorLayout_ShouldRouteUndoAndRedoThroughTheWorkspace();
        EditorLayout_ShouldRouteSelectionShortcutsThroughTheActiveWorkspace();
        EditorLayout_ShouldLetCommentBubblesReceiveContextMenus();
        EditorLayout_ShouldKeepLayerOverlaysWiredToTheirOpenState();
        EditorLayout_ShouldKeepStylusShortcutEraserOnTheExplicitSideButtonPath();
        EditorLayout_ShouldExposeSelectionActionBarAndContextMenu();
        EditorLayout_ShouldExposeStandaloneCommentSettingsLayer();
        EditorLayout_ShouldExposePenButtonSettingsLayer();
        PenButtonActions_ShouldExecuteThroughTheDispatcherAndShowFeedback();
        EditorLayout_ShouldProtectInteractiveControlNavigation();
        CommentActionOverlay_ShouldHideWhiteboardCommentsInsideChildLayers();
        EditorLayout_ShouldRoutePenDoubleTapAndSqueezeGestures();
    }

    private static void SaveFeedback_ShouldOverlayTheSharedWorkspace()
    {
        var document = LoadEditorLayoutDocument();
        var toast = document.Descendants().Single(e => e.Name.LocalName == "SaveStatusToast");
        var host = toast.Parent!;
        TestAssert.True(host.Elements().Any(e => e.Name.LocalName == "PdfWorkspace")
            && host.Elements().Any(e => e.Name.LocalName == "WhiteboardWorkspace"));
        TestAssert.Equal("Center", (string?)toast.Attribute("HorizontalAlignment"));
        TestAssert.Equal("Top", (string?)toast.Attribute("VerticalAlignment"));
        TestAssert.True(((string?)toast.Attribute("Status"))?.Contains("SaveFeedback") == true);
    }

    private static void EditorLayout_ShouldRoutePenDoubleTapAndSqueezeGestures()
    {
        var root = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var layoutSource = File.ReadAllText(Path.Combine(
            root, "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs"));
        var viewModelSource = File.ReadAllText(Path.Combine(
            root, "src", "InkboardPdfStudio", "ViewModels", "EditorViewModel.cs"));

        TestAssert.True(
            layoutSource.Contains("TogglePenDoubleTapEraser()", StringComparison.Ordinal) &&
            layoutSource.Contains("PenGestureKind.DoubleTap", StringComparison.Ordinal) &&
            layoutSource.Contains("EditorToolKind.Eraser", StringComparison.Ordinal),
            "Voidlink double-tap on a pen button must switch to the eraser tool.");

        TestAssert.True(
            layoutSource.Contains("HandlePenGestureInput(stylusInput)", StringComparison.Ordinal) &&
            layoutSource.Contains("PenGestureKind.Squeeze", StringComparison.Ordinal) &&
            layoutSource.Contains("OpenTipToolSettings(_lastPenHoverScreenPoint)", StringComparison.Ordinal) &&
            viewModelSource.Contains("SetSettingsInputAnchor(screenPosition)", StringComparison.Ordinal) &&
            viewModelSource.Contains("OpenToolPanel(quick: true)", StringComparison.Ordinal),
            "Squeeze must open the current tool settings anchored at the pen hover point.");

        TestAssert.True(
            viewModelSource.Contains("SettingsInputAnchorPoint", StringComparison.Ordinal) &&
            viewModelSource.Contains("HasSettingsInputAnchor", StringComparison.Ordinal),
            "The editor view model must expose the pen-anchored settings position to the toolbar popup.");

        TestAssert.True(
            layoutSource.Contains("editor.PenSettings.ResolveGesture(key, modifiers)", StringComparison.Ordinal) &&
            layoutSource.Contains("RunPenGesture(kind", StringComparison.Ordinal) &&
            layoutSource.Contains("WorkspaceHost_PreviewMouseLeftButtonDownForPenGesture", StringComparison.Ordinal) &&
            layoutSource.Contains("HandlePenMouseButtonGesture", StringComparison.Ordinal),
            "Inkboard should route configured shortcuts and actual pen-promoted events through the shared gate.");

        TestAssert.True(
            layoutSource.Contains("var scrollDelta = delta;", StringComparison.Ordinal) &&
            !layoutSource.Contains("var scrollDelta = -delta;", StringComparison.Ordinal),
            "WM_MOUSEHWHEEL positive delta scrolls right; inverting it makes two-finger horizontal swipes feel backwards.");

        var overlaySource = File.ReadAllText(Path.Combine(
            root, "src", "InkboardPdfStudio", "Views", "Controls", "PenSettingsOverlay.xaml.cs"));
        var overlayXaml = File.ReadAllText(Path.Combine(
            root, "src", "InkboardPdfStudio", "Views", "Controls", "PenSettingsOverlay.xaml"));

        TestAssert.True(
            overlayXaml.Contains("PenDoubleTapShortcutButton", StringComparison.Ordinal) &&
            overlayXaml.Contains("PenSqueezeShortcutButton", StringComparison.Ordinal) &&
            overlaySource.Contains("SetDoubleTapShortcut", StringComparison.Ordinal) &&
            overlaySource.Contains("SetSqueezeShortcut", StringComparison.Ordinal),
            "Pen settings should let the user capture whichever shortcuts Voidlink maps to double-tap and squeeze.");

        TestAssert.True(
            layoutSource.Contains("MatchesDoubleTapShortcut", StringComparison.Ordinal) &&
            layoutSource.Contains("MatchesSqueezeShortcut", StringComparison.Ordinal),
            "Editor shortcuts must honor the configured gesture shortcuts instead of hard-coded keys only.");

        TestAssert.True(
            layoutSource.Contains("IsCapturingShortcut", StringComparison.Ordinal) &&
            overlaySource.Contains("IsCapturingShortcut", StringComparison.Ordinal),
            "While the settings panel is capturing a shortcut, the editor must not consume the key first.");
    }

    private static void PenButtonActions_ShouldExecuteThroughTheDispatcherAndShowFeedback()
    {
        var root = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var layoutSource = File.ReadAllText(Path.Combine(root, "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs"));
        var layoutXaml = File.ReadAllText(Path.Combine(root, "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml"));
        var overlayXaml = File.ReadAllText(Path.Combine(root, "src", "InkboardPdfStudio", "Views", "Controls", "PenSettingsOverlay.xaml"));
        var viewModelSource = File.ReadAllText(Path.Combine(root, "src", "InkboardPdfStudio", "ViewModels", "PenInputSettingsViewModel.cs"));
        var settingsSource = File.ReadAllText(Path.Combine(root, "src", "InkboardPdfStudio", "ViewModels", "EditorViewModel.cs"));

        TestAssert.True(
            layoutSource.Contains("PenButtonActionDispatcher.Dispatch", StringComparison.Ordinal) &&
            layoutSource.Contains("DispatchPenPromotedMouseButton(e)", StringComparison.Ordinal) &&
            layoutSource.Contains("EditorLayout_PreviewStylusButtonDownDetect", StringComparison.Ordinal) &&
            layoutSource.Contains("EditorLayout_PreviewStylusButtonUpDetect", StringComparison.Ordinal) &&
            layoutSource.Contains("RecordPenButtonDispatch", StringComparison.Ordinal),
            "Physical and promoted pen button events must all pass through one executable dispatcher and report the result.");

        TestAssert.True(
            !layoutSource.Contains("WorkspaceHost_PreviewMouseRightButtonDown", StringComparison.Ordinal) &&
            !layoutSource.Contains("WorkspaceHost_PreviewMouseRightButtonUp", StringComparison.Ordinal) &&
            !layoutXaml.Contains("PreviewMouseRightButtonDown=\"WorkspaceHost_PreviewMouseRightButtonDown\"", StringComparison.Ordinal) &&
            !layoutXaml.Contains("PreviewMouseRightButtonUp=\"WorkspaceHost_PreviewMouseRightButtonUp\"", StringComparison.Ordinal),
            "Promoted mouse buttons must use one PreviewMouseDown/Up route so a right-button action cannot execute twice.");

        TestAssert.True(
            layoutSource.Contains("DispatchPenButton(", StringComparison.Ordinal) &&
            layoutSource.Contains("CreateStylusPenButtonCallbacks", StringComparison.Ordinal) &&
            layoutSource.Contains("CreatePenMouseButtonCallbacks", StringComparison.Ordinal),
            "Every native/promoted event path must supply real undo, temporary-tool, gesture and right-click callbacks.");

        TestAssert.True(
            layoutSource.Contains("IsPenButtonCustomized(key, deviceId, rawName: rawName) != true", StringComparison.Ordinal) &&
            layoutSource.Contains("TryBeginStylusTemporaryToolAction", StringComparison.Ordinal) &&
            layoutSource.Contains("BeginTemporaryLasso()", StringComparison.Ordinal),
            "Detected tip buttons stay inert unless customized, and every temporary tool must call its actual editor function.");

        TestAssert.True(
            overlayXaml.Contains("LastExecutionDisplayText", StringComparison.Ordinal) &&
            viewModelSource.Contains("RecordExecution", StringComparison.Ordinal) &&
            viewModelSource.Contains("LastExecutionDisplayText", StringComparison.Ordinal),
            "The settings panel must show whether the physical button executed or was blocked.");

        TestAssert.True(
            viewModelSource.Contains("duplicate binding ignored", StringComparison.Ordinal) &&
            viewModelSource.Contains("invalid action ignored", StringComparison.Ordinal) &&
            settingsSource.Contains("Tool settings save failed", StringComparison.Ordinal) &&
            settingsSource.Contains("Tool settings load failed", StringComparison.Ordinal),
            "Duplicate/invalid bindings and persistence failures must be logged instead of failing silently.");
    }

    private static void CommentActionOverlay_ShouldHideWhiteboardCommentsInsideChildLayers()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "CommentActionOverlay.xaml"));
        var source = File.ReadAllText(path);

        var hiddenBindings = source.Split("CanCreateCommentLayer").Length - 1;
        TestAssert.True(
            hiddenBindings >= 3,
            "The whiteboard comment type, its initial configuration and the create footer must all hide inside a child layer.");
        TestAssert.True(
            source.Contains("IsEmbeddedWhiteboardDocument", StringComparison.Ordinal),
            "The overlay should explain why whiteboard comments are unavailable inside a child layer.");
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

    private static void EditorLayout_ThumbnailCards_ShouldExposeLayerRenameActions()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Content") == "重命名"),
            "Each layer thumbnail card should expose a rename action.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Content") == "完成"),
            "Each layer thumbnail card should expose a rename completion action.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
            {
                var command = (string?)button.Attribute("Command");
                return command?.Contains("BeginRenameLayerCommand", StringComparison.Ordinal) == true;
            }) &&
            document.Descendants(ns + "Button").Any(button =>
            {
                var command = (string?)button.Attribute("Command");
                return command?.Contains("CommitRenameLayerCommand", StringComparison.Ordinal) == true;
            }),
            "Layer rename actions should bind to the editor rename commands.");

        TestAssert.True(
            document.Descendants(ns + "DataTrigger").Any(trigger => (string?)trigger.Attribute("Binding") == "{Binding IsRenaming}"),
            "Layer thumbnail controls should switch between display and rename states.");
    }

    private static void EditorLayout_ShouldExposeSidebarCloseButtons()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("ToolTip") == "关闭页面缩略图" &&
                (string?)button.Attribute("Command") == "{Binding ToggleThumbnailSidebarCommand}"),
            "The page thumbnail sidebar should expose a close button.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("ToolTip") == "关闭图层页" &&
                (string?)button.Attribute("Command") == "{Binding CloseLayerPanelCommand}"),
            "The layer sidebar should expose a close button.");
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

    private static void EditorLayout_ShouldLetCommentBubblesReceiveContextMenus()
    {
        var source = LoadEditorLayoutSource();
        var mouseDownStart = source.IndexOf("private void WorkspaceHost_PreviewMouseDown", StringComparison.Ordinal);
        var rightButtonStart = source.IndexOf("if (e.ChangedButton == MouseButton.Right)", mouseDownStart, StringComparison.Ordinal);

        TestAssert.True(
            mouseDownStart >= 0 && rightButtonStart > mouseDownStart &&
            source.IndexOf("if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject))", mouseDownStart, StringComparison.Ordinal) < rightButtonStart,
            "The workspace-level right-button gesture must not intercept comment bubbles before their ContextMenu opens.");

        TestAssert.True(
            source.Contains("IsCommentAnnotationContextMenu", StringComparison.Ordinal) &&
            source.Contains("PlacementTarget", StringComparison.Ordinal),
            "The workspace-level ContextMenuOpening handler must recognise a bubble menu through its placement target so keyboard/mouse opens are not suppressed.");
    }

    private static void EditorLayout_ShouldKeepLayerOverlaysWiredToTheirOpenState()
    {
        var document = LoadEditorLayoutDocument();

        TestAssert.True(
            document.Descendants().Any(element => element.Name.LocalName == "LayerNameOverlay") &&
            document.Descendants().Any(element => element.Name.LocalName == "LayerEditorOverlay"),
            "Layer popup states must keep their content overlays; otherwise the scrim can cover the editor without a visible panel.");
    }

    private static void EditorLayout_ShouldKeepStylusShortcutEraserOnTheExplicitSideButtonPath()
    {
        var source = LoadEditorLayoutSource();
        TestAssert.True(
            source.Contains("BeginStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("EndStylusButtonEraser", StringComparison.Ordinal) &&
            source.Contains("ResolvePenButtonTemporaryTool", StringComparison.Ordinal) &&
            source.Contains("EditorToolKind.Select", StringComparison.Ordinal) &&
            source.Contains("PenButtonMapping.IsDefiniteTipButton", StringComparison.Ordinal),
            "The side-button eraser path should keep running through the pen-button mapping and stay filtered away from tip packets.");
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
            source.Contains("BeginMiddleButtonLasso", StringComparison.Ordinal) &&
            source.Contains("ContinueMiddleButtonLasso", StringComparison.Ordinal) &&
            source.Contains("EndMiddleButtonLasso", StringComparison.Ordinal) &&
            source.Contains("_editorViewModel?.EndTemporaryLasso()", StringComparison.Ordinal) &&
            source.Contains("BeginRightButtonEraser", StringComparison.Ordinal) &&
            source.Contains("ContinueRightButtonEraser", StringComparison.Ordinal) &&
            source.Contains("EndRightButtonEraser", StringComparison.Ordinal),
            "Middle mouse should start the temporary lasso and right mouse should erase while held.");

        TestAssert.True(
            source.Contains("PreviewStylusButtonDownEvent", StringComparison.Ordinal) &&
            source.Contains("WorkspaceHost_PreviewStylusButtonDown", StringComparison.Ordinal) &&
            source.Contains("editor.BeginTemporaryEraser()", StringComparison.Ordinal) &&
            source.Contains("editor.BeginTemporarySelection()", StringComparison.Ordinal) &&
            source.Contains("editor.BeginTemporaryLasso()", StringComparison.Ordinal) &&
            source.Contains("Key.L", StringComparison.Ordinal) &&
            source.Contains("RestoreStylusButtonTool", StringComparison.Ordinal),
            "Held stylus shortcuts should temporarily activate tools and restore the previous tool on release.");

        TestAssert.True(
            source.Contains("EndTemporaryEraser()", StringComparison.Ordinal),
            "Releasing the stylus side button should end only the temporary eraser state.");

        TestAssert.True(
            source.Contains("EndTemporaryLasso()", StringComparison.Ordinal) &&
            source.Contains("_activeStylusDevice ?? Stylus.CurrentStylusDevice", StringComparison.Ordinal),
            "The temporary lasso shortcut should end cleanly and use the active stylus device when available.");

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
        var penButtonMappingSource = LoadPenButtonMappingSource();
        TestAssert.True(
            editorViewModelSource.Contains("DisplayedTool", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("IsTemporaryEraserActive", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("IsTemporaryLassoActive", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("BeginTemporaryEraser", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("EndTemporaryEraser", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("BeginTemporaryLasso", StringComparison.Ordinal) &&
            editorViewModelSource.Contains("EndTemporaryLasso", StringComparison.Ordinal),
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
            source.Contains("ResolvePenButtonTemporaryTool", StringComparison.Ordinal) &&
            source.Contains("PenButtonMapping.IsDefiniteTipButton", StringComparison.Ordinal) &&
            source.Contains("PenButtonMapping.ResolveDefaultAction", StringComparison.Ordinal) &&
            source.Contains("TryBeginStylusKeyboardShortcut", StringComparison.Ordinal) &&
            source.Contains("_stylusButtonGuid", StringComparison.Ordinal) &&
            source.Contains("e.StylusButton?.Guid", StringComparison.Ordinal) &&
            penButtonMappingSource.Contains("Contains(\"Barrel\"", StringComparison.Ordinal) &&
            penButtonMappingSource.Contains("Contains(\"Side\"", StringComparison.Ordinal) &&
            penButtonMappingSource.Contains("normalized.Contains(\"button2\"", StringComparison.Ordinal) &&
            source.Contains("_penSelectionButtonIsDown", StringComparison.Ordinal),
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

    private static void EditorLayout_ShouldExposePenButtonSettingsLayer()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xamlNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var source = LoadEditorLayoutSource();

        TestAssert.True(
            document.Descendants(ns + "Grid").Any(grid =>
                (string?)grid.Attribute(xamlNs + "Name") == "PenSettingsLayer"),
            "The editor should host the in-app generic tablet input layer so pen buttons can be re-mapped from inside the software.");

        var penSettingsOverlay = document
            .Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "PenSettingsOverlay");
        TestAssert.True(
            penSettingsOverlay is not null &&
            (string?)penSettingsOverlay.Attribute("EditorViewModel") is { } editorBinding &&
            editorBinding.Contains("DataContext", StringComparison.Ordinal),
            "The pen settings overlay must receive the editor view model through an explicit binding; " +
            "a plain {Binding} next to a local DataContext silently leaves the property null and kills every button.");

        TestAssert.True(
            penSettingsOverlay!.Attribute("DataContext") is null,
            "The overlay resolves its own content data context, so the host must not shadow it with a local DataContext.");

        var penSettingsLayer = document
            .Descendants(ns + "Grid")
            .FirstOrDefault(grid => (string?)grid.Attribute(xamlNs + "Name") == "PenSettingsLayer");
        TestAssert.True(
            penSettingsLayer is not null &&
            (string?)penSettingsLayer.Attribute("PreviewMouseLeftButtonDown") == "PenSettingsLayer_PreviewMouseLeftButtonDown" &&
            (string?)penSettingsLayer.Attribute("Background") == "Transparent",
            "Clicking outside the pen settings card must close it through the layer preview handler.");

        TestAssert.True(
            source.Contains("IsPenSettingsOpen", StringComparison.Ordinal) &&
            source.Contains("PenSettingsLayer_PreviewMouseLeftButtonDown", StringComparison.Ordinal) &&
            source.Contains("EditorLayout_PreviewStylusButtonDownDetect", StringComparison.Ordinal),
            "The pen settings layer must be dismissible and must report stylus buttons pressed above the workspace.");
    }

    private static string LoadPenButtonMappingSource()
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
            "Services",
            "Input",
            "PenButtonMapping.cs"));
        return File.ReadAllText(path);
    }

    private static void EditorLayout_ShouldExposeStandaloneCommentSettingsLayer()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xamlNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var source = LoadEditorLayoutSource();

        TestAssert.True(
            document.Descendants(ns + "Grid").Any(grid =>
                (string?)grid.Attribute(xamlNs + "Name") == "CommentSettingsLayer"),
            "Comment settings should have a dedicated editor-level layer instead of depending on the floating toolbar.");

        TestAssert.True(
            document.Descendants().Any(popover =>
                popover.Name.LocalName == "ToolSettingsPopover" &&
                (string?)popover.Attribute("DataContext") == "{Binding ActiveToolSettings}"),
            "The standalone comment settings layer should bind the active comment settings model.");

        TestAssert.True(
            source.Contains("IsCommentSettingsOpen", StringComparison.Ordinal) &&
            source.Contains("CommentSettingsBackdrop_MouseLeftButtonDown", StringComparison.Ordinal),
            "The editor should expose and dismiss the standalone comment settings layer.");
    }
}
