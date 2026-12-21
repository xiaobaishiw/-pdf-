using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class EditorViewModelTests
{
    public static void Run()
    {
        ToolbarSequence_ShouldInsertSettingsButtonAfterSelectedTool();
        RecognitionMode_ShouldDefaultOffAndToggleFromExistingToolbarAction();
        SelectTool_ShouldDriveTouchPanningState();
        ToggleSelectionTool_ShouldRestoreThePreviousToolPerDocument();
        ToggleSelectionTool_ShouldNotPersistTheOverride();
        DrawingAttributes_ShouldUseRoundHighlighterTipsAndSyncStylusEraserSize();
        TemporarySelection_ShouldOverrideInputOnlyUntilReleased();
        TemporaryLasso_ShouldOverrideInputOnlyUntilReleased();
        RibbonTabSelection_ShouldDefaultToStart();
        RibbonTabSelection_ShouldChangeWhenSelected();
        ToggleFullscreen_ShouldExposeTriggerState();
        EscapeCommand_ShouldCloseSettingsAndExitFullscreen();
        ToggleThumbnailSidebar_ShouldHideAndRestoreSidebar();
        Sidebars_ShouldCloseWithoutOpeningEachOther();
        MoveToolbar_ShouldUpdateDockState();
        ToolbarDockState_ShouldBePubliclySettable();
        Constructor_ShouldExposeEmptyStateUntilInitialized();
        EnsureInitialDocumentLoadedAsync_ShouldLoadInitialDocumentState();
        EnsureInitialDocumentLoadedAsync_ShouldPopulateThumbnailPreviews();
        EnsureInitialDocumentLoadedAsync_ShouldExposeFailureState();
        SelectPage_ShouldUpdateActiveThumbnailAndCurrentPageImage();
        SelectPage_ShouldReuseARecentlyRenderedPageImage();
        OpenDocumentFromDialog_ShouldReplaceCurrentDocument();
        SelectTextAsync_ShouldCopyOnlyTheCurrentPageSelection();
        SelectTextAsync_WhenTextLayerIsEmpty_ShouldNotUseOfflineOcr();
        SelectTextAsync_ShouldReanchorHighlightsWhenPageScaleChanges();
        HasTextAtAsync_ShouldProbeTheNativeTextLayerWithoutChangingSelectionState();
        CommentPlacement_ShouldCreateOnlyAfterClickAndCancelPendingBubbleOnClose();
        CommentZoom_ShouldKeepTheBubbleOnItsAnchorPoint();
        CommentZoom_ShouldRefreshBubblesOnPagesThatAreNotCurrent();
        CommentMarkerSize_ShouldDriveTheInteractionBounds();
        InlineCommentSettings_ShouldCloseOtherCommentLayers();
        LassoSelection_ShouldSelectObjectsIntersectingTheBoundary();
        CommentSettings_ShouldApplyToNewAndExistingComments();
        CommentBoundaryRadius_ShouldGateNeighbourPlacement();
        CommentPresets_ShouldSaveApplyAndDelete();
        WhiteboardThemeMapping_ShouldFlipLightBackgroundInDarkMode();
        EmbeddedWhiteboard_ShouldUseTheMainWorkspaceAndRestoreThePdfState();
        MultipleEmbeddedLayers_ShouldKeepEachLayerContentIsolated();
        CreatingAnotherLayerInsideAChildLayer_ShouldBeRefused();
        LayerRenaming_ShouldIsolateTargetAndNormalizeName();
        RestoreHandwritingDocumentState_ShouldReplaceLayersInsteadOfAccumulatingThem();
       DeleteCurrentPage_ShouldUseTransactionalPdfAndEditableStateRollback();
        DocumentKindSpecificCommands_ShouldStayIsolated();
        PdfDocuments_ShouldDefaultToContinuousPageMode();
        ContinuousNavigation_ShouldPrioritizeDistinctPagesAndRejectOldResults();
        ReloadedPages_ShouldUseOnlyFreshPreviewsInTheWorkspace();
        DelayedTextSelection_ShouldNotOverrideNavigationOrNewerRequests();
        ReplacingDocument_ShouldUnsubscribeOldInkAndRebindContinuousPages();
        DeferredOpen_ShouldPublishOnlyTheLatestCompleteDocument();
        PenButtonBindings_ShouldDriveTheEditorActionLookup();
        HoldToShapeSettings_ShouldDefaultOffAndPersist();
        ToolThickness_ShouldClampAndPersist();
    }

    private static void HoldToShapeSettings_ShouldDefaultOffAndPersist()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hold-to-shape-{Guid.NewGuid():N}.json");
        try
        {
            var first = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            TestAssert.True(!first.HoldToShapeEnabled, "停顿成形 must default to off.");
            TestAssert.Equal(450, first.HoldToShapeDwellMilliseconds);

            first.HoldToShapeEnabled = true;
            first.HoldToShapeDwellMilliseconds = 1_000;
            TestAssert.True(first.HoldToShapeEnabled);
            TestAssert.Equal(900, first.HoldToShapeDwellMilliseconds);

            var second = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            TestAssert.True(second.HoldToShapeEnabled);
            TestAssert.Equal(900, second.HoldToShapeDwellMilliseconds);

            second.HoldToShapeDwellMilliseconds = 200;
            TestAssert.Equal(250, second.HoldToShapeDwellMilliseconds);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void ToolThickness_ShouldClampAndPersist()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tool-thickness-{Guid.NewGuid():N}.json");
        try
        {
            var first = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            first.SelectTool(EditorToolKind.Pen);
            var settings = first.ActiveToolSettings!;
            settings.Thickness = 99;
            TestAssert.Equal(24d, settings.Thickness);
            settings.Thickness = 0.01;
            TestAssert.Equal(0.5d, settings.Thickness);
            settings.Thickness = 7.25;

            var second = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            second.SelectTool(EditorToolKind.Pen);
            TestAssert.Equal(7.25d, second.ActiveToolSettings!.Thickness);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void PenButtonBindings_ShouldDriveTheEditorActionLookup()
    {
        // This case intentionally disables a side button. Give it its own file
        // so a later overlay test starts with its own default bindings.
        var path = Path.Combine(Path.GetTempPath(), $"pen-action-{Guid.NewGuid():N}.json");
        try
        {
            VerifyPenActionLookup(new ToolSettingsStore(path));
        }
        finally
        {
            ToolSettingsStore.FlushPenWrites();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void VerifyPenActionLookup(ToolSettingsStore store)
    {
        var viewModel = CreateViewModelWithToolSettingsStore(store);
        var key = PenButtonMapping.BuildStylusButtonKey(Guid.NewGuid(), "Barrel Button 2");

        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            viewModel.ResolvePenButtonAction(key, "Barrel Button 2"),
            "An unmapped pen button must keep the historical default action.");
        TestAssert.True(!viewModel.IsPenButtonExplicitlyDisabled(key));

        viewModel.ObservePenButtonInput(key, "Barrel Button 2");
        // 行身份已统一到物理槽位（pen:side2），同一物理按键的各通道原始键只作别名。
        var button = viewModel.PenSettings.Buttons.Single(candidate =>
            candidate.Key == PenButtonMapping.GetCanonicalButtonId(key, "Barrel Button 2"));
        TestAssert.True(button.IsDetected, "A reported pen button must appear in the settings list.");
        TestAssert.Equal("笔侧键 2（上）", button.FriendlyName);

        button.Action = PenButtonAction.Undo;
        TestAssert.Equal(PenButtonAction.Undo, viewModel.ResolvePenButtonAction(key, "Barrel Button 2"));
        TestAssert.True(viewModel.IsPenButtonCustomized(key));

        button.Action = PenButtonAction.None;
        TestAssert.True(
            viewModel.IsPenButtonExplicitlyDisabled(key),
            "Choosing 无操作 must be recorded so the input layer can swallow the button.");

        viewModel.OpenPenSettings();
        TestAssert.True(viewModel.IsPenSettingsOpen, "The pen settings panel must open from the settings popover entry.");
        TestAssert.True(!viewModel.IsSettingsOpen, "Opening the pen settings must close the tool settings popover.");
        viewModel.ClosePenSettings();
        TestAssert.True(!viewModel.IsPenSettingsOpen);
        viewModel.SelectTool(EditorToolKind.Pen);
        var pen = viewModel.ActiveToolSettings!;
        pen.ThicknessPresets[3].ChooseCommand.Execute(null);
        pen.Thickness = 7.25;
        var reopened = CreateViewModelWithToolSettingsStore(store);
        // The random hardware GUID is only an alias during a session.
        // A fresh stylus report supplies the raw name again.
        TestAssert.True(reopened.IsPenButtonExplicitlyDisabled(key, rawName: "Barrel Button 2"));
        TestAssert.True(reopened.IsPenButtonExplicitlyDisabled(button.Key));
        TestAssert.Equal(3, reopened.ActiveToolSettings!.ActiveThicknessPreset);
        TestAssert.Equal(7.25, reopened.ActiveToolSettings.Thickness);
        TestAssert.Equal(1, store.Load()!.PenButtonBindings.Count);
    }

    private static void ToolbarSequence_ShouldInsertSettingsButtonAfterSelectedTool()
    {
        var viewModel = CreateViewModel();

        viewModel.SelectTool(EditorToolKind.Pen);

        var items = viewModel.ToolbarEntries.ToList();
        TestAssert.Collection(items,
            item =>
            {
                TestAssert.Equal(EditorToolKind.Select, item.Tool);
                TestAssert.True(!item.IsSettingsButton);
            },
            item =>
            {
                TestAssert.Equal(EditorToolKind.Pen, item.Tool);
                TestAssert.True(!item.IsSettingsButton);
                TestAssert.True(item.IsSelected);
            },
            item =>
            {
                TestAssert.True(item.IsSettingsButton);
            },
            item =>
            {
                TestAssert.Equal(EditorToolKind.Highlighter, item.Tool);
                TestAssert.True(!item.IsSelected);
            },
            item => TestAssert.Equal(EditorToolKind.Eraser, item.Tool),
            item => TestAssert.Equal(EditorToolKind.Shape, item.Tool),
            item => TestAssert.Equal(EditorToolKind.Lasso, item.Tool),
            item => TestAssert.Equal(EditorToolKind.Comment, item.Tool)
        );

        TestAssert.Equal(8, items.Count);
    }

    private static void RecognitionMode_ShouldDefaultOffAndToggleFromExistingToolbarAction()
    {
        var viewModel = CreateViewModel();

        TestAssert.True(!viewModel.IsRecognitionModeEnabled, "Recognition mode should stay off until the existing OCR button is clicked.");

        viewModel.ToggleRecognitionModeCommand.Execute(null);
        TestAssert.True(viewModel.IsRecognitionModeEnabled, "The existing OCR button should switch recognition mode on.");

        viewModel.ToggleRecognitionModeCommand.Execute(null);
        TestAssert.True(!viewModel.IsRecognitionModeEnabled, "The same OCR button should toggle recognition mode back off.");
    }

    private static void ToggleSelectionTool_ShouldRestoreThePreviousToolPerDocument()
    {
        var first = CreateViewModel();
        var second = CreateViewModel();
        foreach (var tool in Enum.GetValues<EditorToolKind>().Where(t => t != EditorToolKind.Select))
        {
            first.SelectTool(tool);
            var settings = first.ActiveToolSettings;
            first.ToggleSelectionTool();
            TestAssert.Equal(EditorToolKind.Select, first.SelectedTool);
            TestAssert.Equal(EditorToolKind.Select, first.InputTool);
            TestAssert.Equal(EditorToolKind.Select, first.DisplayedTool);
            var selectionSettings = first.ActiveToolSettings;
            first.SelectToolCommand.Execute(EditorToolKind.Select);
            TestAssert.True(ReferenceEquals(selectionSettings, first.ActiveToolSettings));
            first.ToggleSelectionTool();
            TestAssert.Equal(tool, first.SelectedTool);
            TestAssert.True(ReferenceEquals(settings, first.ActiveToolSettings));
        }

        first.SelectTool(EditorToolKind.Lasso);
        first.SelectToolCommand.Execute(EditorToolKind.Select);
        second.SelectTool(EditorToolKind.Shape);
        second.ToggleSelectionTool();
        first.ToggleSelectionTool();
        TestAssert.Equal(EditorToolKind.Lasso, first.SelectedTool);
        TestAssert.Equal(EditorToolKind.Select, second.SelectedTool);
        second.ToggleSelectionTool();
        TestAssert.Equal(EditorToolKind.Shape, second.SelectedTool);

        first.ToggleSelectionTool();
        first.BeginTemporaryEraser();
        TestAssert.Equal(EditorToolKind.Eraser, first.InputTool);
        first.EndTemporaryEraser();
        TestAssert.Equal(EditorToolKind.Select, first.InputTool);
        first.SelectTool(EditorToolKind.Eraser);
        first.ToggleSelectionTool();
        first.ToggleSelectionTool();
        TestAssert.Equal(EditorToolKind.Eraser, first.InputTool);
    }

    private static void ToggleSelectionTool_ShouldNotPersistTheOverride()
    {
        var path = Path.Combine(Path.GetTempPath(), $"space-hand-{Guid.NewGuid():N}.json");
        try
        {
            var first = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            first.SelectTool(EditorToolKind.Highlighter);
            first.ToggleSelectionTool();
            first.HoldToShapeEnabled = !first.HoldToShapeEnabled;

            var reopened = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            TestAssert.Equal(EditorToolKind.Highlighter, reopened.SelectedTool);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void SelectTool_ShouldDriveTouchPanningState()
    {
        var viewModel = new EditorViewModel(
            new StubPdfDocumentServiceWithNativeTextState(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Select);

        TestAssert.True(viewModel.CurrentPageHasNativeText, "The first page should report native text.");
        TestAssert.True(viewModel.CanPanPageWithTouch, "Select should keep touch panning available for blank-space drag.");

        viewModel.SelectPage(2);
        TestAssert.True(!viewModel.CurrentPageHasNativeText, "The second page should not report native text.");
        TestAssert.True(viewModel.CanPanPageWithTouch, "Select should keep touch panning available even on a page without native text.");

        viewModel.SelectTool(EditorToolKind.Pen);
        TestAssert.True(!viewModel.CanPanPageWithTouch, "Any non-Select tool should disable touch panning.");
    }

    private static void DrawingAttributes_ShouldUseRoundHighlighterTipsAndSyncStylusEraserSize()
    {
        var viewModel = CreateViewModel();

        viewModel.SelectTool(EditorToolKind.Pen);
        viewModel.ActiveToolSettings!.Thickness = 7;

        TestAssert.Equal(7d, viewModel.GetTemporaryEraserHitDiameter() ?? 0);

        viewModel.SelectTool(EditorToolKind.Highlighter);
        TestAssert.Equal(StylusTip.Ellipse, viewModel.CurrentDrawingAttributes.StylusTip);
        TestAssert.Equal(viewModel.CurrentDrawingAttributes.Width, viewModel.CurrentDrawingAttributes.Height);
        TestAssert.Equal(viewModel.CurrentDrawingAttributes.Height, viewModel.GetTemporaryEraserHitDiameter() ?? 0);

        var highlighterDiameter = viewModel.CurrentDrawingAttributes.Height;
        viewModel.SelectTool(EditorToolKind.Eraser);
        TestAssert.Equal(highlighterDiameter, viewModel.EraserHitDiameter);
        TestAssert.Equal(highlighterDiameter, viewModel.GetTemporaryEraserHitDiameter() ?? 0);
    }

    private static void TemporarySelection_ShouldOverrideInputOnlyUntilReleased()
    {
        var viewModel = CreateViewModel();
        viewModel.SelectTool(EditorToolKind.Pen);

        viewModel.BeginTemporarySelection();

        TestAssert.True(viewModel.IsTemporarySelectionActive);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.SelectedTool);
        TestAssert.Equal(EditorToolKind.Select, viewModel.InputTool);
        TestAssert.Equal(EditorToolKind.Select, viewModel.DisplayedTool);

        viewModel.EndTemporarySelection();

        TestAssert.True(!viewModel.IsTemporarySelectionActive);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.InputTool);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.DisplayedTool);
    }

    private static void TemporaryLasso_ShouldOverrideInputOnlyUntilReleased()
    {
        var viewModel = CreateViewModel();
        viewModel.SelectTool(EditorToolKind.Pen);

        viewModel.BeginTemporaryLasso();

        TestAssert.True(viewModel.IsTemporaryLassoActive);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.SelectedTool);
        TestAssert.Equal(EditorToolKind.Lasso, viewModel.InputTool);
        TestAssert.Equal(EditorToolKind.Lasso, viewModel.DisplayedTool);

        viewModel.EndTemporaryLasso();

        TestAssert.True(!viewModel.IsTemporaryLassoActive);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.InputTool);
        TestAssert.Equal(EditorToolKind.Pen, viewModel.DisplayedTool);
    }

    private static void DeleteCurrentPage_ShouldUseTransactionalPdfAndEditableStateRollback()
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
            "ViewModels",
            "EditorViewModel.cs"));
        var source = File.ReadAllText(path);

        foreach (var requirement in new[]
        {
            "CaptureCurrentHandwritingDocumentState()",
            "_ => DeletePageTransactionalAsync(CurrentPageNumber)",
            "_pageOperationService.DeletePage(documentPath, deletedPage)",
            "change.MoveAnnotations(originalState)",
            "PdfHandwritingPersistenceService.ChangePages(",
            "await ReloadAfterPageChange()",
        })
        {
            TestAssert.True(source.Contains(requirement, StringComparison.Ordinal),
                $"Deleting a page should keep PDF and editable state transactional for {requirement}.");
        }
    }

    private static void CommentPlacement_ShouldCreateOnlyAfterClickAndCancelPendingBubbleOnClose()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var comment = viewModel.AddCommentAnnotation(new Point(60, 60));
        TestAssert.True(comment is not null);
        TestAssert.True(viewModel.IsCommentActionOpen);
        TestAssert.Equal(1, viewModel.CurrentPageCommentAnnotations.Count);

        viewModel.CloseAllPopups();

        TestAssert.True(!viewModel.IsCommentActionOpen);
        TestAssert.True(!viewModel.IsCommentEditorOpen);
        TestAssert.Equal(0, viewModel.CurrentPageCommentAnnotations.Count);

        var opened = viewModel.AddCommentAnnotation(new Point(60, 60));
        TestAssert.True(opened is not null);
        viewModel.CreateTextComment();
        TestAssert.True(ReferenceEquals(opened, viewModel.ActiveComment));
        TestAssert.True(viewModel.IsCommentEditorOpen);
    }

    private static void CommentZoom_ShouldKeepTheBubbleOnItsAnchorPoint()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var comment = viewModel.AddCommentAnnotation(new Point(60, 60));
        TestAssert.True(comment is not null);

        var scaleBefore = viewModel.PageScale;
        viewModel.ZoomInCommand.Execute(null);
        var scaleAfter = viewModel.PageScale;
        TestAssert.True(scaleAfter > scaleBefore, "Zooming in should increase the page scale.");

        var ratio = scaleAfter / scaleBefore;
        AssertClose(60 * ratio, comment!.X + (comment.DisplayMarkerSize / 2), "The bubble should stay centered on its anchor point.");
        AssertClose(60 * ratio, comment.Y + (comment.DisplayMarkerSize / 2), "The bubble should stay centered on its anchor point.");
        AssertClose(
            CommentAnnotationViewModel.DefaultMarkerSize * scaleAfter,
            comment.DisplayMarkerSize,
            "The bubble is document sized and should grow with the page scale.");
    }

    private static void CommentZoom_ShouldRefreshBubblesOnPagesThatAreNotCurrent()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectPage(2);
        var comment = viewModel.AddCommentAnnotation(new Point(60, 60));
        TestAssert.True(comment is not null);
        viewModel.SelectPage(1);

        var scaleBefore = viewModel.PageScale;
        viewModel.ZoomInCommand.Execute(null);
        var scaleAfter = viewModel.PageScale;
        TestAssert.True(scaleAfter > scaleBefore, "Zooming in should increase the page scale.");

        // Continuous page mode renders every page at once, so a page that is not current
        // must still follow the shared display scale.
        var ratio = scaleAfter / scaleBefore;
        AssertClose(60 * ratio, comment!.X + (comment.DisplayMarkerSize / 2), "Off-screen page bubbles should follow the zoom.");
        AssertClose(60 * ratio, comment.Y + (comment.DisplayMarkerSize / 2), "Off-screen page bubbles should follow the zoom.");
    }

    private static void CommentMarkerSize_ShouldDriveTheInteractionBounds()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var comment = viewModel.AddCommentAnnotation(new Point(60, 60));
        TestAssert.True(comment is not null);
        comment!.MarkerSize = 56;
        comment.IsSelected = true;

        var bounds = viewModel.GetSelectedAnnotationBounds();
        AssertClose(60 - (comment.DisplayMarkerSize / 2), bounds.X, "The interaction box should follow the bubble size.");
        AssertClose(comment.DisplayMarkerSize, bounds.Width, "The interaction box should follow the bubble size.");
        TestAssert.True(
            viewModel.IsAnnotationAt(new Point(60 + (comment.DisplayMarkerSize / 2) - 2, 60)),
            "Hit testing should follow the bubble size instead of a fixed marker size.");
    }

    private static void CommentSettings_ShouldApplyToNewAndExistingComments()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Comment);
        var settings = viewModel.ActiveToolSettings!;
        settings.CommentBorderColor = Color.FromRgb(217, 164, 65);
        settings.CommentFillColor = Color.FromRgb(255, 249, 232);
        settings.CommentBorderThickness = 3;
        settings.CommentCardWidth = 480;
        settings.CommentCardMinHeight = 180;
        settings.CommentCardPadding = 18;
        settings.CommentCardCornerRadius = 8;
        settings.CommentFontSize = 16;
        settings.CommentShowHoverPreview = false;

        var comment = viewModel.AddCommentAnnotation(new Point(80, 80));

        TestAssert.True(comment is not null);
        TestAssert.Equal(settings.Color, comment!.MarkerColor);
        TestAssert.Equal(settings.CommentBorderColor, comment.BorderColor);
        TestAssert.Equal(settings.CommentFillColor, comment.FillColor);
        TestAssert.Equal(settings.CommentBorderThickness, comment.BorderThickness);
        TestAssert.Equal(settings.CommentCardWidth, comment.CardWidth);
        TestAssert.Equal(settings.CommentCardMinHeight, comment.CardMinHeight);
        TestAssert.Equal(settings.CommentCardPadding, comment.CardPadding);
        TestAssert.Equal(settings.CommentCardCornerRadius, comment.CardCornerRadius);
        TestAssert.Equal(settings.CommentFontSize, comment.FontSize);
        TestAssert.True(!comment.ShowHoverPreview);
        TestAssert.True(!viewModel.IsCommentHoverPreviewEnabled);

        settings.CommentFillColor = Color.FromRgb(238, 247, 244);
        settings.CommentCardWidth = 520;

        TestAssert.Equal(settings.CommentFillColor, comment.FillColor);
        TestAssert.Equal(settings.CommentCardWidth, comment.CardWidth);

        viewModel.ResetCommentSettingsCommand.Execute(null);
        TestAssert.Equal(Color.FromRgb(247, 250, 252), settings.CommentFillColor);
        TestAssert.Equal(390d, settings.CommentCardWidth);
        TestAssert.True(settings.CommentShowHoverPreview);
    }

    private static void CommentBoundaryRadius_ShouldGateNeighbourPlacement()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Comment);

        var settings = viewModel.ActiveToolSettings!;
        settings.CommentMarkerSize = 28;
        settings.CommentBoundaryRadius = 30;

        var first = viewModel.AddCommentAnnotation(new Point(40, 40));
        TestAssert.True(first is not null);
        AssertClose(30, first!.BoundaryRadius, "A new comment should inherit the default boundary radius.");

        // 避让区半径 = (图标尺寸/2 + 避让半径) * PageScale，这里取区内的点。
        var scale = viewModel.PageScale;
        var near = new Point(40, 40 + ((14 + 30) * scale * 0.5));
        TestAssert.True(
            viewModel.AddCommentAnnotation(near) is null,
            "半径范围内必须拒绝第二条注释。");

        first.BoundaryRadius = 0;
        var second = viewModel.AddCommentAnnotation(near);
        TestAssert.True(second is not null, "把半径调小后，同一位置应可放置。");
        AssertClose(30, second!.BoundaryRadius, "新注释仍应继承工具默认避让半径。");

        second.BoundaryRadius = 0;
        first.BoundaryRadius = 30;
        var far = new Point(40, 40 + ((14 + 30) * scale * 1.3));
        TestAssert.True(viewModel.AddCommentAnnotation(far) is not null, "半径范围外应可放置第二条注释。");
    }

    private static void CommentPresets_ShouldSaveApplyAndDelete()
    {
        var path = Path.Combine(Path.GetTempPath(), $"comment-presets-{Guid.NewGuid():N}.json");
        try
        {
            var viewModel = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
            viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            viewModel.SelectTool(EditorToolKind.Comment);

            var comment = viewModel.AddCommentAnnotation(new Point(40, 40));
            TestAssert.True(comment is not null);
            comment!.MarkerSize = 48;
            comment.BoundaryRadius = 90;
            comment.MarkerColor = Color.FromRgb(10, 20, 30);
            comment.IsSelected = true;

            viewModel.CommentPresetName = "会议红";
            viewModel.SaveCommentPreset();
            TestAssert.Equal(1, viewModel.CommentPresets.Count);
            TestAssert.True(viewModel.SelectedCommentPreset is not null);

            comment.MarkerSize = 20;
            comment.BoundaryRadius = 5;
            comment.MarkerColor = Color.FromRgb(1, 1, 1);

            viewModel.ApplyPresetToCurrentComment = true;
            viewModel.ApplyCommentPreset();
            AssertClose(48, comment.MarkerSize, "应用预设应恢复图标尺寸。");
            AssertClose(90, comment.BoundaryRadius, "应用预设应恢复避让半径。");
            TestAssert.Equal((byte)10, comment.MarkerColor.R);
            TestAssert.Equal((byte)20, comment.MarkerColor.G);
            TestAssert.Equal((byte)30, comment.MarkerColor.B);

            var defaults = viewModel.ActiveToolSettings!;
            AssertClose(48, defaults.CommentMarkerSize, "应用预设应写入新注释默认图标尺寸。");
            AssertClose(90, defaults.CommentBoundaryRadius, "应用预设应写入新注释默认避让半径。");
            TestAssert.Equal((byte)10, defaults.Red);
            TestAssert.Equal((byte)20, defaults.Green);
            TestAssert.Equal((byte)30, defaults.Blue);

            // 不勾选“同时应用到当前批注”时只更新默认。
            comment.MarkerSize = 20;
            viewModel.ApplyPresetToCurrentComment = false;
            viewModel.ApplyCommentPreset();
            AssertClose(20, comment.MarkerSize, "未勾选时预设不应改动当前批注。");
            AssertClose(48, defaults.CommentMarkerSize, "预设仍应写入新注释默认。");

            // 同名覆盖而不是追加：以当前批注设定（此刻图标尺寸为 20）覆盖旧预设。
            viewModel.CommentPresetName = "会议红";
            viewModel.SaveCommentPreset();
            TestAssert.Equal(1, viewModel.CommentPresets.Count);
            AssertClose(20, viewModel.CommentPresets[0].MarkerSize, "同名保存应以当前设定覆盖旧预设。");

            // 工具默认与预设列表持久化往返。
            var reloaded = CreateViewModelWithToolSettingsStore(new ToolSettingsStore(path));
            TestAssert.Equal(1, reloaded.CommentPresets.Count);
            AssertClose(20, reloaded.CommentPresets[0].MarkerSize, "预设图标尺寸应随设置持久化。");
            AssertClose(90, reloaded.CommentPresets[0].BoundaryRadius, "预设避让半径应随设置持久化。");
            reloaded.SelectTool(EditorToolKind.Comment);
            AssertClose(48, reloaded.ActiveToolSettings!.CommentMarkerSize, "工具默认图标尺寸应随设置持久化。");
            AssertClose(90, reloaded.ActiveToolSettings.CommentBoundaryRadius, "工具默认避让半径应随设置持久化。");

            reloaded.SelectedCommentPreset = reloaded.CommentPresets[0];
            reloaded.DeleteCommentPreset();
            TestAssert.Equal(0, reloaded.CommentPresets.Count);
            TestAssert.True(reloaded.SelectedCommentPreset is null);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void WhiteboardThemeMapping_ShouldFlipLightBackgroundInDarkMode()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        try
        {
            ThemeDisplayColor.IsDarkOverride = true;

            // 产品策略：颜色翻转只作用于白板文档。示例文档是 PDF——白纸页保持
            // 文档本色，背景不翻黑、黑色字迹不翻白（翻白会在白纸上“消失”）。
            TestAssert.Equal("#FFF9FAFC", viewModel.EffectiveWhiteboardBackgroundColor, "PDF 场景不得翻转白板背景。");
            TestAssert.True(!viewModel.IsWhiteboardDarkSurface, "PDF 不是可翻转的深色书写表面。");

            // 白板文档：默认背景 #F9FAFC（浅色）：暗色下显示为纯黑，且判定为深色表面。
            var directory = Path.Combine(Path.GetTempPath(), $"inkboard-theme-{Guid.NewGuid():N}");
            var path = Path.Combine(directory, "canvas.inkboard");
            try
            {
                new WhiteboardDocumentService().Create(path);
                viewModel.OpenDocument(path);
                TestAssert.Equal("#FF000000", viewModel.EffectiveWhiteboardBackgroundColor, "暗色下浅色白板背景应显示纯黑。");
                TestAssert.True(viewModel.IsWhiteboardDarkSurface, "翻黑后的白板应判定为深色表面（黑色字迹翻白的开关）。");

                // 存储值不动（显示层翻转）。
                TestAssert.Equal("#F9FAFC", viewModel.WhiteboardBackgroundColor, "存储的背景色不能被主题改动。");

                ThemeDisplayColor.IsDarkOverride = false;
                TestAssert.Equal("#FFF9FAFC", viewModel.EffectiveWhiteboardBackgroundColor, "浅色主题下背景恢复原色。");
                TestAssert.True(!viewModel.IsWhiteboardDarkSurface, "浅色白板不是深色表面。");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }
        finally
        {
            ThemeDisplayColor.IsDarkOverride = null;
        }
    }

    private static void InlineCommentSettings_ShouldCloseOtherCommentLayers()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var comment = viewModel.AddCommentAnnotation(new Point(80, 80));
        TestAssert.True(comment is not null);

        viewModel.CreateTextComment();
        TestAssert.True(viewModel.IsCommentEditorOpen);

        viewModel.OpenInlineCommentSettings(comment);

        TestAssert.True(viewModel.IsInlineCommentSettingsOpen);
        TestAssert.True(!viewModel.IsCommentActionOpen);
        TestAssert.True(!viewModel.IsCommentEditorOpen);
        TestAssert.True(!viewModel.IsCommentSettingsOpen);
        TestAssert.True(!viewModel.IsSettingsOpen);
        TestAssert.True(!viewModel.IsDeleteConfirmationOpen);

        viewModel.CloseInlineCommentSettings();

        TestAssert.True(!viewModel.IsInlineCommentSettingsOpen);
        TestAssert.True(viewModel.ActiveComment is null);

        comment!.CardWidth = double.NaN;
        comment.FontSize = double.PositiveInfinity;
        TestAssert.Equal(390d, comment.CardWidth);
        TestAssert.Equal(14d, comment.FontSize);
    }

    private static void LassoSelection_ShouldSelectObjectsIntersectingTheBoundary()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var shape = viewModel.AddShapeAnnotation(new Rect(40, 40, 30, 30));
        TestAssert.True(shape is not null);

        var selectedCount = viewModel.ApplyLassoSelection(new[]
        {
            new Point(30, 50),
            new Point(45, 50),
            new Point(45, 65),
            new Point(30, 65),
        });

        TestAssert.Equal(1, selectedCount);
        TestAssert.True(shape!.IsSelected);
    }

    private static void EmbeddedWhiteboard_ShouldUseTheMainWorkspaceAndRestoreThePdfState()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        var originalPage = viewModel.CurrentPageNumber;

        var comment = viewModel.AddCommentAnnotation(new Point(90, 90));
        TestAssert.True(comment is not null);
        viewModel.LayerNameDraft = "嵌入白板";
        viewModel.LayerCreationCanvasWidth = 1_200;
        viewModel.LayerCreationCanvasHeight = 900;
        viewModel.CreateLayerCommand.Execute(null);

        TestAssert.True(viewModel.IsEmbeddedWhiteboardDocument);
        TestAssert.True(viewModel.IsWhiteboardDocument);
        TestAssert.Equal(1, viewModel.DocumentLayers.Count);
        TestAssert.Equal(1_200d, viewModel.WhiteboardCanvasWidth);
        TestAssert.Equal(900d, viewModel.WhiteboardCanvasHeight);

        var previewBeforeEdit = viewModel.DocumentLayers[0].PreviewImage;
        viewModel.MarkCurrentPageInkEdited();
        // 预览不再逐笔刷新（避免大图层每笔做全量缩略图），
        // 退出/切换图层时提交并重建。
        TestAssert.True(viewModel.DocumentLayers[0].PreviewImage is not null);

        viewModel.SetWhiteboardViewport(1.75, 620, 410, markDirty: false);
        TestAssert.True(viewModel.IsLayerPanelOpen);
        viewModel.CloseLayerPanel();
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);
        viewModel.CloseLayerEditor();
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);
        TestAssert.True(!ReferenceEquals(previewBeforeEdit, viewModel.DocumentLayers[0].PreviewImage));

        TestAssert.True(!viewModel.IsEmbeddedWhiteboardDocument);
        TestAssert.True(viewModel.IsPdfDocument);
        TestAssert.Equal(originalPage, viewModel.CurrentPageNumber);
        TestAssert.Equal(1.75d, viewModel.DocumentLayers[0].ViewportZoom);
        TestAssert.Equal(620d, viewModel.DocumentLayers[0].ViewportOffsetX);
        TestAssert.Equal(410d, viewModel.DocumentLayers[0].ViewportOffsetY);
        TestAssert.True(string.Equals(comment?.LayerId, viewModel.DocumentLayers[0].Id, StringComparison.Ordinal));
    }

    private static void MultipleEmbeddedLayers_ShouldKeepEachLayerContentIsolated()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.AddCommentAnnotation(new Point(90, 90));
        viewModel.LayerNameDraft = "图层一";
        viewModel.CreateLayerCommand.Execute(null);
        var firstLayer = viewModel.DocumentLayers[0];
        viewModel.CloseLayerEditor();

        viewModel.AddCommentAnnotation(new Point(300, 300));
        viewModel.LayerNameDraft = "图层二";
        viewModel.CreateLayerCommand.Execute(null);
        var secondLayer = viewModel.DocumentLayers[1];
        viewModel.CloseLayerEditor();
        TestAssert.True(ReferenceEquals(firstLayer, viewModel.DocumentLayers[0]));
        TestAssert.True(ReferenceEquals(secondLayer, viewModel.DocumentLayers[1]));

        viewModel.OpenLayer(firstLayer);
        TestAssert.Equal(0, viewModel.CurrentPageCommentAnnotations.Count);
        var firstLayerComment = viewModel.AddCommentAnnotation(new Point(150, 150));
        TestAssert.True(firstLayerComment is not null);
        viewModel.CreateTextComment();
        viewModel.ActiveComment!.Text = "图层一内容";
        viewModel.CloseLayerEditor();

        viewModel.OpenLayer(secondLayer);
        TestAssert.Equal(0, viewModel.CurrentPageCommentAnnotations.Count);
        var secondLayerComment = viewModel.AddCommentAnnotation(new Point(450, 450));
        TestAssert.True(secondLayerComment is not null);
        viewModel.CreateTextComment();
        viewModel.ActiveComment!.Text = "图层二内容";
        viewModel.CloseLayerEditor();

        TestAssert.Equal(1, firstLayer.Content.Comments?.Count ?? 0);
        TestAssert.Equal("图层一内容", firstLayer.Content.Comments![0].Text);
        TestAssert.Equal(1, secondLayer.Content.Comments?.Count ?? 0);
        TestAssert.Equal("图层二内容", secondLayer.Content.Comments![0].Text);
    }
    private static void CreatingAnotherLayerInsideAChildLayer_ShouldBeRefused()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.AddCommentAnnotation(new Point(90, 90));
        viewModel.LayerNameDraft = "外层一";
        viewModel.CreateLayerCommand.Execute(null);
        var firstLayer = viewModel.DocumentLayers[0];

        var firstLayerComment = viewModel.AddCommentAnnotation(new Point(150, 150));
        TestAssert.True(firstLayerComment is not null);
        viewModel.CreateTextComment();
        viewModel.ActiveComment!.Text = "外层一内容";

        // Whiteboard comments cannot be nested inside a child layer: the request is refused
        // and the layer being edited keeps its own content.
        viewModel.AddCommentAnnotation(new Point(450, 450));
        viewModel.LayerNameDraft = "外层二";
        viewModel.CreateLayerCommand.Execute(null);

        TestAssert.Equal(1, viewModel.DocumentLayers.Count);
        TestAssert.True(!viewModel.IsLayerNameOpen, "The layer name step must not open inside a child layer.");
        TestAssert.True(!viewModel.CanCreateCommentLayer, "A child layer must not offer whiteboard comments.");
        TestAssert.True(firstLayer.IsActive, "The layer being edited stays active when nesting is refused.");

        viewModel.CancelCommentAction();
        TestAssert.True(viewModel.IsEmbeddedWhiteboardDocument, "Cancelling the bubble must keep the child layer open.");
        TestAssert.Equal(1, viewModel.CurrentPageCommentAnnotations.Count);
        TestAssert.Equal("外层一内容", viewModel.CurrentPageCommentAnnotations[0].Text);
        viewModel.CloseLayerEditor();

        TestAssert.Equal(1, firstLayer.Content.Comments?.Count ?? 0);
        TestAssert.Equal("外层一内容", firstLayer.Content.Comments![0].Text);
    }

    private static void LayerRenaming_ShouldIsolateTargetAndNormalizeName()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.AddCommentAnnotation(new Point(90, 90));
        viewModel.LayerNameDraft = "图层一";
        viewModel.CreateLayerCommand.Execute(null);
        var firstLayer = viewModel.DocumentLayers[0];
        viewModel.CloseLayerEditor();

        viewModel.AddCommentAnnotation(new Point(300, 300));
        viewModel.LayerNameDraft = "图层二";
        viewModel.CreateLayerCommand.Execute(null);
        var secondLayer = viewModel.DocumentLayers[1];
        viewModel.CloseLayerEditor();

        viewModel.BeginRenameLayerCommand.Execute(firstLayer);

        TestAssert.True(firstLayer.IsRenaming);
        TestAssert.True(!secondLayer.IsRenaming);

        firstLayer.Name = "  新名称  ";
        viewModel.CommitRenameLayerCommand.Execute(firstLayer);

        TestAssert.Equal("新名称", firstLayer.Name);
        TestAssert.True(!firstLayer.IsRenaming);
        TestAssert.True(!secondLayer.IsRenaming);
        TestAssert.True(viewModel.HasUnsavedChanges);

        viewModel.BeginRenameLayerCommand.Execute(secondLayer);
        secondLayer.Name = "   ";
        viewModel.CommitRenameLayerCommand.Execute(secondLayer);

        TestAssert.Equal("未命名图层", secondLayer.Name);
        TestAssert.True(!secondLayer.IsRenaming);
    }

    private static void RestoreHandwritingDocumentState_ShouldReplaceLayersInsteadOfAccumulatingThem()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var state = new InkboardPdfStudio.Editor.Ink.HandwritingDocumentState(
            viewModel.DocumentPath,
            Array.Empty<InkboardPdfStudio.Editor.Ink.HandwritingPageState>(),
            Layers: new[]
            {
                new InkboardPdfStudio.Editor.Ink.HandwritingLayerState(
                    "layer-1",
                    "One",
                    new InkboardPdfStudio.Editor.Ink.HandwritingDocumentState(
                        viewModel.DocumentPath + "#layer-1",
                        Array.Empty<InkboardPdfStudio.Editor.Ink.HandwritingPageState>())),
            });

        viewModel.RestoreHandwritingDocumentState(state);
        viewModel.RestoreHandwritingDocumentState(state);

        TestAssert.Equal(1, viewModel.DocumentLayers.Count);
        TestAssert.Equal("layer-1", viewModel.DocumentLayers[0].Id);
    }

    private static void RibbonTabSelection_ShouldDefaultToStart()
    {
        var viewModel = CreateViewModel();

        TestAssert.Equal(EditorRibbonTab.Start, viewModel.SelectedRibbonTab);
    }

    private static void RibbonTabSelection_ShouldChangeWhenSelected()
    {
        var viewModel = CreateViewModel();

        viewModel.SelectedRibbonTab = EditorRibbonTab.Insert;

        TestAssert.Equal(EditorRibbonTab.Insert, viewModel.SelectedRibbonTab);
    }

    private static void ToggleFullscreen_ShouldExposeTriggerState()
    {
        var viewModel = CreateViewModel();

        viewModel.ToggleFullscreen();

        TestAssert.True(viewModel.IsFullscreenFocusMode);
        TestAssert.True(viewModel.ShowFullscreenTrigger);
    }

    private static void EscapeCommand_ShouldCloseSettingsAndExitFullscreen()
    {
        var viewModel = CreateViewModel();

        viewModel.OpenSettings();
        viewModel.EscapeCommand.Execute(null);

        TestAssert.True(!viewModel.IsSettingsOpen);

        viewModel.ToggleFullscreen();
        viewModel.EscapeCommand.Execute(null);

        TestAssert.True(!viewModel.IsFullscreenFocusMode);
        TestAssert.True(!viewModel.ShowFullscreenTrigger);
    }

    private static void ToggleThumbnailSidebar_ShouldHideAndRestoreSidebar()
    {
        var viewModel = CreateViewModel();

        TestAssert.True(viewModel.IsThumbnailSidebarVisible);

        viewModel.ToggleThumbnailSidebar();
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible);

        viewModel.ToggleThumbnailSidebar();
        TestAssert.True(viewModel.IsThumbnailSidebarVisible);
    }

    private static void Sidebars_ShouldCloseWithoutOpeningEachOther()
    {
        var viewModel = CreateViewModel();

        viewModel.ToggleThumbnailSidebarCommand.Execute(null);
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);

        viewModel.ToggleLayerPanelCommand.Execute(null);
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && viewModel.IsLayerPanelOpen);
        viewModel.CloseLayerPanelCommand.Execute(null);
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);

        viewModel.ToggleThumbnailSidebar();
        viewModel.ToggleLayerPanel();
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && viewModel.IsLayerPanelOpen);
        viewModel.ToggleThumbnailSidebar();
        TestAssert.True(viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);

        viewModel.ToggleLayerPanel();
        viewModel.ToggleLayerPanel();
        TestAssert.True(!viewModel.IsThumbnailSidebarVisible && !viewModel.IsLayerPanelOpen);
    }

    private static void MoveToolbar_ShouldUpdateDockState()
    {
        var viewModel = CreateViewModel();

        viewModel.MoveToolbar(new Point(6, 28), new Size(1280, 900), new Size(72, 280));

        TestAssert.Equal(ToolbarDockEdge.Left, viewModel.ToolbarDockState.Edge);
    }

    private static void ToolbarDockState_ShouldBePubliclySettable()
    {
        var setter = typeof(EditorViewModel).GetProperty(nameof(EditorViewModel.ToolbarDockState))?.SetMethod;

        TestAssert.True(setter is not null, "ToolbarDockState should expose a setter for WPF docking bindings.");
        TestAssert.True(setter!.IsPublic, "ToolbarDockState setter must be public so the floating toolbar can update it.");
    }

    private static void Constructor_ShouldExposeEmptyStateUntilInitialized()
    {
        var viewModel = CreateViewModel();

        TestAssert.Equal("\u672A\u6253\u5F00 PDF", viewModel.DocumentTitle);
        TestAssert.Equal(0, viewModel.TotalPages);
        TestAssert.Equal(0, viewModel.CurrentPageNumber);
        TestAssert.Equal(0, viewModel.Thumbnails.Count);
        TestAssert.True(viewModel.CurrentPageImage is null);
        TestAssert.True(!viewModel.IsCurrentPageRendering);
        TestAssert.True(viewModel.ShowWorkspacePlaceholder);
    }

    private static void EnsureInitialDocumentLoadedAsync_ShouldLoadInitialDocumentState()
    {
        var viewModel = CreateViewModel();

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.Equal("acceptance-sample.pdf", viewModel.DocumentTitle);
        TestAssert.Equal(4, viewModel.TotalPages);
        TestAssert.Equal(1, viewModel.CurrentPageNumber);
        TestAssert.Equal(4, viewModel.Thumbnails.Count);
        TestAssert.True(viewModel.Thumbnails[0].IsActive);
        TestAssert.True(viewModel.CurrentPageImage is BitmapSource);
        TestAssert.Equal("\u7B2C 1 / \u5171 4 \u9875", viewModel.CurrentPageStatus);
        TestAssert.True(!viewModel.ShowWorkspacePlaceholder);
    }

    private static void EnsureInitialDocumentLoadedAsync_ShouldPopulateThumbnailPreviews()
    {
        var viewModel = CreateViewModel();

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(
            viewModel.Thumbnails.All(thumbnail => thumbnail.PreviewImage is not null),
            "Expected every thumbnail card to receive a real preview image.");
    }

    private static void EnsureInitialDocumentLoadedAsync_ShouldExposeFailureState()
    {
        var viewModel = new EditorViewModel(
            new FailingPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        TestAssert.Equal(0, viewModel.TotalPages);
        TestAssert.True(viewModel.ShowWorkspacePlaceholder);
        TestAssert.True(viewModel.HasDocumentLoadError);
    }

    private static void SelectPage_ShouldUpdateActiveThumbnailAndCurrentPageImage()
    {
        var viewModel = CreateViewModel();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectPage(3);
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.Equal(3, viewModel.CurrentPageNumber);
        TestAssert.True(viewModel.Thumbnails[2].IsActive);
        TestAssert.True(!viewModel.Thumbnails[0].IsActive);
        TestAssert.True(viewModel.CurrentPageImage is BitmapSource);
        TestAssert.Equal("\u7B2C 3 / \u5171 4 \u9875", viewModel.CurrentPageStatus);
    }

    private static void SelectPage_ShouldReuseARecentlyRenderedPageImage()
    {
        var pageImageService = new CountingPdfPageImageService();
        var viewModel = new EditorViewModel(
            new StubPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            pageImageService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectPage(2);
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        var renderCountAfterTwoPages = pageImageService.RenderCount;

        viewModel.SelectPage(1);
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.Equal(renderCountAfterTwoPages, pageImageService.RenderCount,
            "Returning to a recently rendered page at the same zoom should use the bounded page-image cache.");
    }

    private static void OpenDocumentFromDialog_ShouldReplaceCurrentDocument()
    {
        var documentService = new StubPdfDocumentService();
        var viewModel = new EditorViewModel(
            documentService,
            new StubPdfFileDialogService("C:\\docs\\proposal.pdf"),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService());

        var opened = viewModel.OpenDocumentFromDialog();
        viewModel.EnsureThumbnailPreviewsLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(opened);
        TestAssert.Equal("proposal.pdf", viewModel.DocumentTitle);
        TestAssert.Equal(2, viewModel.TotalPages);
        TestAssert.True(viewModel.CurrentPageImage is BitmapSource);
        TestAssert.True(
            viewModel.Thumbnails.All(thumbnail => thumbnail.PreviewImage is not null),
            "OpenDocumentFromDialog should keep the thumbnail previews populated.");
    }

    private static void SelectTextAsync_ShouldCopyOnlyTheCurrentPageSelection()
    {
        var clipboardService = new StubClipboardService();
        var selectionService = new StubPdfTextSelectionService(
            new PdfTextSelectionResult(
                "Inkboard PDF Studio",
                new[]
                {
                    new Rect(24, 32, 112, 18),
                    new Rect(24, 54, 98, 18),
                }));

        var viewModel = new EditorViewModel(
            new StubPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService(),
            selectionService,
            clipboardService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        var selectedText = viewModel
            .SelectTextAsync(new Rect(0, 0, 240, 220), new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.Equal("Inkboard PDF Studio", selectedText);
        TestAssert.True(viewModel.CopySelectedTextCommand.CanExecute(null));
        viewModel.CopySelectedTextCommand.Execute(null);
        TestAssert.Equal("Inkboard PDF Studio", clipboardService.LastCopiedText);
        TestAssert.Equal(2, viewModel.SelectedTextHighlights.Count);
        TestAssert.Equal(new Rect(24, 32, 112, 18), viewModel.SelectedTextHighlights[0]);

        viewModel.SelectPage(2);

        TestAssert.True(!viewModel.CopySelectedTextCommand.CanExecute(null));
        viewModel.CopySelectedTextCommand.Execute(null);
        TestAssert.Equal("Inkboard PDF Studio", clipboardService.LastCopiedText);
        TestAssert.Equal(string.Empty, viewModel.SelectedText);
        TestAssert.Equal(0, viewModel.SelectedTextHighlights.Count);

        viewModel.SelectPage(1);

        TestAssert.Equal("Inkboard PDF Studio", viewModel.SelectedText);
        TestAssert.Equal(2, viewModel.SelectedTextHighlights.Count);
        TestAssert.True(viewModel.CopySelectedTextCommand.CanExecute(null));
    }

    private static void SelectTextAsync_WhenTextLayerIsEmpty_ShouldNotUseOfflineOcr()
    {
        var ocrService = new StubPdfOcrService(
            new PdfTextSelectionResult(
                "OCR recognized text",
                new[]
                {
                    new Rect(28, 36, 140, 20),
                }));

        var viewModel = new EditorViewModel(
            new StubPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService(),
            new StubPdfTextSelectionService(PdfTextSelectionResult.Empty),
            ocrService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        var selectedText = viewModel
            .SelectTextAsync(new Rect(0, 0, 240, 220), new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.Equal(string.Empty, selectedText);
        TestAssert.Equal(0, viewModel.SelectedTextHighlights.Count);
        TestAssert.Equal(0, ocrService.CallCount);
    }

    private static void SelectTextAsync_ShouldReanchorHighlightsWhenPageScaleChanges()
    {
        var selectionService = new StubPdfTextSelectionService(
            new PdfTextSelectionResult(
                "Anchored text",
                new[]
                {
                    new Rect(30, 30, 60, 30),
                }));

        var viewModel = new EditorViewModel(
            new StubPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService(),
            selectionService,
            new StubPdfOcrService(PdfTextSelectionResult.Empty));

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        viewModel
            .SelectTextAsync(new Rect(0, 0, 120, 120), new Size(120, 120))
            .GetAwaiter()
            .GetResult();

        TestAssert.Equal(new Rect(30, 30, 60, 30), viewModel.SelectedTextHighlights[0]);

        viewModel.ZoomIn();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.Equal(138, viewModel.CurrentPageDisplayWidth);
        TestAssert.Equal(138, viewModel.CurrentPageDisplayHeight);
        TestAssert.Equal(new Rect(34.5, 34.5, 69, 34.5), viewModel.SelectedTextHighlights[0]);
    }

    private static void HasTextAtAsync_ShouldProbeTheNativeTextLayerWithoutChangingSelectionState()
    {
        var selectionService = new RegionAwarePdfTextSelectionService(
            new Rect(80, 80, 60, 30),
            "Native text");

        var viewModel = new EditorViewModel(
            new StubPdfDocumentServiceWithNativeTextState(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService(),
            selectionService,
            new StubClipboardService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        var blankAreaHasText = viewModel
            .HasTextAtAsync(new Rect(0, 0, 24, 24), new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.True(!blankAreaHasText);
        TestAssert.Equal(string.Empty, viewModel.SelectedText);
        TestAssert.Equal(0, viewModel.SelectedTextHighlights.Count);

        var textAreaHasText = viewModel
            .HasTextAtAsync(new Rect(86, 86, 16, 16), new Size(595, 842))
            .GetAwaiter()
            .GetResult();

        TestAssert.True(textAreaHasText);
        TestAssert.Equal(string.Empty, viewModel.SelectedText);
        TestAssert.Equal(0, viewModel.SelectedTextHighlights.Count);
    }

    private static void ContinuousNavigation_ShouldPrioritizeDistinctPagesAndRejectOldResults()
    {
        var renderer = new PausedPageRenderer();
        var editor = new EditorViewModel(new StubPdfDocumentService(), new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(), renderer);
        editor.OpenDocument(@"C:\samples\first.pdf");
        TestAssert.Equal(1, renderer.Requests.Count(p => p == 1));
        TestAssert.True(renderer.Requests.Contains(2), "A slow first page must not block the adjacent preview.");
        TestAssert.True(editor.CurrentPageImage is null && editor.ContinuousPages[0].PageImage is null,
            "A thumbnail must never count as the final render.");
        var thumbnail = editor.Thumbnails[0];
        TestAssert.Same(thumbnail, editor.CurrentPageThumbnail!);
        TestAssert.Same(thumbnail, editor.ContinuousPages[0].Thumbnail!);
        TestAssert.True(thumbnail.RenderedPreview is not null);

        editor.SelectPage(4);
        editor.RefreshContinuousPagesAroundCurrent();
        TestAssert.Equal(1, renderer.Requests.Count(p => p == 4), "The current page has a dedicated render request.");
        TestAssert.Same(editor.Thumbnails[3], editor.CurrentPageThumbnail!);
        TestAssert.True(editor.ContinuousPages[2].PageImage is not null, "Jumping by page number must prefetch neighbours.");

        editor.OpenDocument(@"C:\samples\proposal.pdf");
        var expected = editor.CurrentPageImage;
        TestAssert.True(!ReferenceEquals(thumbnail, editor.ContinuousPages[0].Thumbnail));
        renderer.ReleaseFirstPage();
        TestAssert.True(expected is not null);
        TestAssert.Same(expected!, editor.CurrentPageImage!);
        TestAssert.Same(expected!, editor.ContinuousPages[0].PageImage!);
        TestAssert.True(editor.Thumbnails[0].IsActive && !editor.Thumbnails[1].IsActive);
    }

    private static void ReloadedPages_ShouldUseOnlyFreshPreviewsInTheWorkspace()
    {
        var service = new StubPdfThumbnailService();
        var editor = new EditorViewModel(new StubPdfDocumentService(), new StubPdfFileDialogService(null),
            service, new StubPdfPageImageService());
        editor.OpenDocument(@"C:\samples\first.pdf");
        editor.OpenPageManager();
        var first = editor.Thumbnails[0].PreviewImage;
        var second = editor.Thumbnails[1].PreviewImage;
        editor.CacheThumbnailPreviews();
        service.PauseAfterFirst = true;
        editor.ReloadAfterPageChange().GetAwaiter().GetResult();
        TestAssert.Equal(2, service.BatchCount, "Reload should not start a second refresh.");
        TestAssert.True(!ReferenceEquals(first, editor.Thumbnails[0].PreviewImage),
            "A fast render must not be replaced by an old preview.");
        TestAssert.Same(second!, editor.Thumbnails[1].PreviewImage!);
        TestAssert.True(editor.ContinuousPages[1].Thumbnail!.RenderedPreview is null,
            "A cached sidebar row may be a different page after a deletion or move.");
        service.Resume();
        editor.EnsureThumbnailPreviewsLoadedAsync().GetAwaiter().GetResult();
        var preview = editor.ContinuousPages[1].Thumbnail!.RenderedPreview;
        TestAssert.True(preview is not null && !ReferenceEquals(second, preview));
        TestAssert.Same(preview!, editor.PageManagerItems[1].PreviewImage!);
    }

    private static void DelayedTextSelection_ShouldNotOverrideNavigationOrNewerRequests()
    {
        var service = new PausedTextSelection();
        var editor = new EditorViewModel(new StubPdfDocumentService(), new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(), new StubPdfPageImageService(), service);
        editor.OpenDocument(@"C:\samples\first.pdf");
        var bounds = new Rect(1, 1, 10, 10);
        var size = new Size(120, 120);
        var first = editor.SelectTextOnPageAsync(1, bounds, size);
        var second = editor.SelectTextOnPageAsync(1, bounds, size);
        service.Complete(1, "new");
        second.GetAwaiter().GetResult();
        service.Complete(0, "old");
        first.GetAwaiter().GetResult();
        TestAssert.Equal("new", editor.SelectedText);

        var pending = editor.SelectTextAsync(bounds, size);
        editor.SelectPage(2);
        service.Complete(2, "previous page");
        pending.GetAwaiter().GetResult();
        TestAssert.Equal(string.Empty, editor.SelectedText);
        TestAssert.Equal(0, editor.SelectedTextHighlights.Count);
    }

    private sealed class PausedTextSelection : IPdfTextSelectionService
    {
        private readonly List<TaskCompletionSource<PdfTextSelectionResult>> _pending = new();

        public Task<PdfTextSelectionResult> SelectTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds,
            Size displaySize, CancellationToken cancellationToken = default)
        {
            var result = new TaskCompletionSource<PdfTextSelectionResult>();
            _pending.Add(result);
            return result.Task;
        }

        public Task<string> ExtractTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds,
            Size displaySize, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Complete(int index, string text)
            => _pending[index].SetResult(new PdfTextSelectionResult(text, [new Rect(1, 1, 2, 2)]));
    }

    private static void ReplacingDocument_ShouldUnsubscribeOldInkAndRebindContinuousPages()
    {
        var editor = CreateViewModel();
        editor.OpenDocument(@"C:\samples\first.pdf");
        var old = editor.CurrentPageInkStrokes;
        var stroke = new Stroke(new System.Windows.Input.StylusPointCollection
        {
            new System.Windows.Input.StylusPoint(2, 2),
            new System.Windows.Input.StylusPoint(28, 39),
        });
        old.Add(stroke);
        var state = editor.CaptureCurrentHandwritingDocumentState();
        editor.RestoreHandwritingDocumentState(state);
        TestAssert.Same(editor.CurrentPageInkStrokes, editor.ContinuousPages[0].InkStrokes);
        TestAssert.Equal(1, editor.CurrentPageInkStrokes.Count);
        var restored = editor.CurrentPageInkStrokes;
        editor.OpenDocument(@"C:\samples\proposal.pdf");
        old.Clear();
        restored.Clear();
        TestAssert.True(!editor.HasUnsavedChanges, "An old InkCanvas must not mark the replacement PDF dirty.");
        TestAssert.Equal(0, editor.CurrentPageInkStrokes.Count);
    }

    private static void DeferredOpen_ShouldPublishOnlyTheLatestCompleteDocument()
    {
        using var state = new PausedAttachmentReader();
        var editor = new EditorViewModel(new StubPdfDocumentService(), new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(), new StubPdfPageImageService(),
            new StubPdfTextSelectionService(PdfTextSelectionResult.Empty), new StubPdfOcrService(PdfTextSelectionResult.Empty),
            new StubClipboardService(), state);
        var prior = editor.OpenDocumentDeferredAsync(@"C:\samples\first.pdf");
        try
        {
            TestAssert.True(state.Requested.Wait(TimeSpan.FromSeconds(5)));
            TestAssert.True(!editor.HasDocument, "Do not publish empty editing collections before reading the attachment.");
            editor.OpenDocument(@"C:\samples\proposal.pdf");
        }
        finally
        {
            state.Release.Set();
        }
        prior.GetAwaiter().GetResult();
        TestAssert.Equal("proposal.pdf", editor.DocumentTitle);
        TestAssert.Equal(2, editor.ContinuousPages.Count);
        TestAssert.Same(editor.CurrentPageInkStrokes, editor.ContinuousPages[0].InkStrokes);
    }

    private sealed class PausedAttachmentReader : IHandwritingPersistenceService, IDisposable
    {
        internal readonly ManualResetEventSlim Requested = new();
        internal readonly ManualResetEventSlim Release = new();

        public HandwritingDocumentState LoadEditableState(string path)
        {
            if (Path.GetFileName(path) == "first.pdf")
            {
                Requested.Set();
                Release.Wait(TimeSpan.FromSeconds(10));
            }
            return new HandwritingDocumentState(path, []);
        }

        public void SaveEditableState(string pdfPath, HandwritingDocumentState state) => throw new NotSupportedException();
        public void MergeIntoPdf(string pdfPath, HandwritingDocumentState state) => throw new NotSupportedException();
        public void Dispose()
        {
            Requested.Dispose();
            Release.Dispose();
        }
    }

    private sealed class PausedPageRenderer : IPdfPageImageService
    {
        private readonly TaskCompletionSource<ImageSource> _first = new();
        private readonly StubPdfPageImageService _renderer = new();
        public List<int> Requests { get; } = new();
        private ImageSource? _oldImage;

        public Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(pageNumber);
            var result = _renderer.RenderPageAsync(document, pageNumber, scale, cancellationToken);
            if (document.Title == "first.pdf" && pageNumber == 1)
            {
                _oldImage = result.Result;
                return _first.Task; // deliberately ignore cancellation, like a busy native renderer
            }
            return result;
        }

        public void ReleaseFirstPage() => _first.SetResult(_oldImage!);
    }

    private static void PdfDocuments_ShouldDefaultToContinuousPageMode()
    {
        var viewModel = CreateViewModel();
        TestAssert.True(
            viewModel.IsContinuousPageMode,
            "PDF documents should start in continuous page mode.");

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        TestAssert.True(viewModel.IsContinuousPageMode);
        TestAssert.Equal(4, viewModel.ContinuousPages.Count);
    }

    private static void DocumentKindSpecificCommands_ShouldStayIsolated()
    {
        var pdfViewModel = CreateViewModel();
        pdfViewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(pdfViewModel.IsPdfDocument);
        TestAssert.True(pdfViewModel.ToggleRecognitionModeCommand.CanExecute(null));
        TestAssert.True(pdfViewModel.SetPageDisplayModeCommand.CanExecute(PageDisplayMode.SinglePage));
        TestAssert.True(pdfViewModel.MergeDocumentCommand.CanExecute(null));
        TestAssert.True(pdfViewModel.OpenPageManagerCommand.CanExecute(null));
        TestAssert.True(pdfViewModel.OpenAddPageCommand.CanExecute(null));
        TestAssert.True(pdfViewModel.OpenWhiteMarginCommand.CanExecute(null));
        TestAssert.True(!pdfViewModel.ToggleWhiteboardAppearancePickerCommand.CanExecute(null));

        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-document-kind-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "board.inkboard");
        try
        {
            Directory.CreateDirectory(directory);
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var whiteboardViewModel = new EditorViewModel(
                new StubPdfDocumentService(),
                new StubPdfFileDialogService(null),
                new StubPdfThumbnailService(),
                new StubPdfPageImageService(),
                new StubPdfTextSelectionService(PdfTextSelectionResult.Empty),
                new WindowsOfflineOcrService(),
                new StubClipboardService(),
                new PdfHandwritingPersistenceService(),
                whiteboardDocumentService: whiteboardService,
                whiteboardRecoveryService: new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService));
            whiteboardViewModel.OpenDocument(path);

            TestAssert.True(whiteboardViewModel.IsWhiteboardDocument);
            TestAssert.True(!whiteboardViewModel.ToggleRecognitionModeCommand.CanExecute(null));
            TestAssert.True(!whiteboardViewModel.SetPageDisplayModeCommand.CanExecute(PageDisplayMode.Continuous));
            TestAssert.True(!whiteboardViewModel.MergeDocumentCommand.CanExecute(null));
            TestAssert.True(!whiteboardViewModel.OpenPageManagerCommand.CanExecute(null));
            TestAssert.True(!whiteboardViewModel.OpenAddPageCommand.CanExecute(null));
            TestAssert.True(!whiteboardViewModel.OpenWhiteMarginCommand.CanExecute(null));
            TestAssert.True(whiteboardViewModel.ToggleWhiteboardAppearancePickerCommand.CanExecute(null));

            whiteboardViewModel.ToggleRecognitionModeCommand.Execute(null);
            whiteboardViewModel.SetPageDisplayModeCommand.Execute(PageDisplayMode.Continuous);
            whiteboardViewModel.OpenPageManagerCommand.Execute(null);
            whiteboardViewModel.OpenAddPageCommand.Execute(null);
            TestAssert.True(!whiteboardViewModel.IsRecognitionModeEnabled);
            TestAssert.True(whiteboardViewModel.IsSinglePageMode);
            TestAssert.True(!whiteboardViewModel.IsPageManagerOpen);
            TestAssert.True(!whiteboardViewModel.IsAddPageOpen);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void AssertClose(double expected, double actual, string message)
        => TestAssert.True(
            Math.Abs(expected - actual) < 0.0001,
            $"{message} Expected {expected}, got {actual}.");

    private static EditorViewModel CreateViewModel()
        => new(new StubPdfDocumentService(), new StubPdfFileDialogService(null), new StubPdfThumbnailService(), new StubPdfPageImageService());

    private static EditorViewModel CreateViewModelWithToolSettingsStore(IToolSettingsStore store)
        => new(
            new StubPdfDocumentService(),
            new StubPdfFileDialogService(null),
            new StubPdfThumbnailService(),
            new StubPdfPageImageService(),
            new StubPdfTextSelectionService(PdfTextSelectionResult.Empty),
            new WindowsOfflineOcrService(),
            new StubClipboardService(),
            new PdfHandwritingPersistenceService(),
            toolSettingsStore: store);

    private sealed class StubPdfDocumentService : IPdfDocumentService
    {
        public PdfDocumentInfo LoadInitialDocument() => CreateDocument("C:\\samples\\acceptance-sample.pdf", 4, true);

        public PdfDocumentInfo LoadDocument(string path)
        {
            var pageCount = Path.GetFileName(path).Equals("proposal.pdf", StringComparison.OrdinalIgnoreCase) ? 2 : 4;
            return CreateDocument(path, pageCount, false);
        }

        private static PdfDocumentInfo CreateDocument(string path, int pageCount, bool isSampleDocument)
            => new(
                path,
                Path.GetFileName(path),
                pageCount,
                isSampleDocument,
                Enumerable.Range(0, pageCount)
                    .Select(_ => new PdfPageLayoutInfo(120, 120, false))
                    .ToArray());
    }

    private sealed class StubPdfDocumentServiceWithNativeTextState : IPdfDocumentService
    {
        public PdfDocumentInfo LoadInitialDocument()
            => new(
                "C:\\samples\\acceptance-sample.pdf",
                "acceptance-sample.pdf",
                2,
                true,
                new[]
                {
                    new PdfPageLayoutInfo(120, 120, true),
                    new PdfPageLayoutInfo(120, 120, false),
                });

        public PdfDocumentInfo LoadDocument(string path)
            => new(
                path,
                Path.GetFileName(path),
                2,
                false,
                new[]
                {
                    new PdfPageLayoutInfo(120, 120, true),
                    new PdfPageLayoutInfo(120, 120, false),
                });
    }

    private sealed class StubPdfThumbnailService : IPdfThumbnailService
    {
        public bool PauseAfterFirst { get; set; }
        public int BatchCount { get; private set; }
        private readonly TaskCompletionSource _resume = new();
        public void Resume() => _resume.TrySetResult();

        public Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default)
        {
            var previews = Enumerable.Range(1, document.PageCount)
                .Select(pageNumber => new PdfThumbnailPreview(pageNumber, CreateThumbnail(pageNumber)))
                .ToList();

            return Task.FromResult<IReadOnlyList<PdfThumbnailPreview>>(previews);
        }

        public async Task RenderThumbnailsIncrementalAsync(PdfDocumentInfo document, Action<int, System.Windows.Media.ImageSource> onPageRendered, CancellationToken cancellationToken = default)
        {
            BatchCount++;
            for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
            {
                if (pageNumber == 2 && PauseAfterFirst) await _resume.Task.WaitAsync(cancellationToken);
                onPageRendered(pageNumber, CreateThumbnail(pageNumber));
            }
        }

        private static BitmapSource CreateThumbnail(int pageNumber)
        {
            var pixels = new byte[4]
            {
                (byte)(40 + (pageNumber * 30) % 180),
                (byte)(120 + (pageNumber * 20) % 100),
                (byte)(220 - (pageNumber * 18) % 120),
                255,
            };

            var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    private sealed class StubPdfPageImageService : IPdfPageImageService
    {
        public Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
            => Task.FromResult<ImageSource>(CreatePageImage(pageNumber));

        private static BitmapSource CreatePageImage(int pageNumber)
        {
            var pixels = new byte[4]
            {
                (byte)(220 - (pageNumber * 17) % 120),
                (byte)(100 + (pageNumber * 33) % 120),
                (byte)(70 + (pageNumber * 25) % 130),
                255,
            };

            var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    private sealed class CountingPdfPageImageService : IPdfPageImageService
    {
        private int _renderCount;

        public int RenderCount => Volatile.Read(ref _renderCount);

        public Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _renderCount);
            var pixels = new byte[] { (byte)(40 + pageNumber), 120, 220, 255 };
            var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
            bitmap.Freeze();
            return Task.FromResult<ImageSource>(bitmap);
        }
    }

    private sealed class ScalingPdfPageImageService : IPdfPageImageService
    {
        public Task<ImageSource> RenderPageAsync(PdfDocumentInfo document, int pageNumber, double scale = 1.0, CancellationToken cancellationToken = default)
            => Task.FromResult<ImageSource>(CreatePageImage(scale));

        private static BitmapSource CreatePageImage(double scale)
        {
            var width = Math.Max(1, (int)Math.Round(120 * scale));
            var height = Math.Max(1, (int)Math.Round(120 * scale));
            var pixels = new byte[width * height * 4];

            for (var index = 0; index < pixels.Length; index += 4)
            {
                pixels[index] = 230;
                pixels[index + 1] = 240;
                pixels[index + 2] = 250;
                pixels[index + 3] = 255;
            }

            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }

    private sealed class FailingPdfDocumentService : IPdfDocumentService
    {
        public PdfDocumentInfo LoadInitialDocument() => throw new InvalidOperationException("sample failed");

        public PdfDocumentInfo LoadDocument(string path) => throw new NotSupportedException();
    }

    private sealed class StubPdfFileDialogService : IPdfFileDialogService
    {
        private readonly string? _path;

        public StubPdfFileDialogService(string? path)
        {
            _path = path;
        }

        public string? PickPdfFile() => _path;
    }

    private sealed class StubPdfTextSelectionService : IPdfTextSelectionService
    {
        private readonly PdfTextSelectionResult _selectionResult;

        public StubPdfTextSelectionService(PdfTextSelectionResult selectionResult)
        {
            _selectionResult = selectionResult;
        }

        public Task<string> ExtractTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
            => Task.FromResult(_selectionResult.Text);

        public Task<PdfTextSelectionResult> SelectTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
            => Task.FromResult(_selectionResult);
    }

    private sealed class RegionAwarePdfTextSelectionService : IPdfTextSelectionService
    {
        private readonly Rect _textRegion;
        private readonly PdfTextSelectionResult _selectionResult;

        public RegionAwarePdfTextSelectionService(Rect textRegion, string selectedText)
        {
            _textRegion = textRegion;
            _selectionResult = new PdfTextSelectionResult(
                selectedText,
                new[]
                {
                    textRegion,
                });
        }

        public Task<string> ExtractTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
            => Task.FromResult(Intersects(selectionBounds) ? _selectionResult.Text : string.Empty);

        public Task<PdfTextSelectionResult> SelectTextAsync(PdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
            => Task.FromResult(Intersects(selectionBounds) ? _selectionResult : PdfTextSelectionResult.Empty);

        private bool Intersects(Rect selectionBounds)
            => selectionBounds.IntersectsWith(_textRegion);
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public string LastCopiedText { get; private set; } = string.Empty;

        public void CopyText(string text)
        {
            LastCopiedText = text;
        }
    }

    private sealed class StubPdfOcrService : IPdfOfflineOcrService
    {
        private readonly PdfTextSelectionResult _result;

        public StubPdfOcrService(PdfTextSelectionResult result)
        {
            _result = result;
        }

        public int CallCount { get; private set; }

        public Task<PdfTextSelectionResult> RecognizeAsync(ImageSource pageImage, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(_result);
        }
    }
}
