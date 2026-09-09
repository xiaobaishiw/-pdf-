using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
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
        DrawingAttributes_ShouldUseRoundHighlighterTipsAndSyncStylusEraserSize();
        TemporarySelection_ShouldOverrideInputOnlyUntilReleased();
        RibbonTabSelection_ShouldDefaultToStart();
        RibbonTabSelection_ShouldChangeWhenSelected();
        ToggleFullscreen_ShouldExposeTriggerState();
        EscapeCommand_ShouldCloseSettingsAndExitFullscreen();
        ToggleThumbnailSidebar_ShouldHideAndRestoreSidebar();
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
        RestoreHandwritingDocumentState_ShouldReplaceLayersInsteadOfAccumulatingThem();
       DeleteCurrentPage_ShouldUseTransactionalPdfAndEditableStateRollback();
        DocumentKindSpecificCommands_ShouldStayIsolated();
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
        viewModel.ActiveToolSettings.TemporaryEraserSyncsTipSize = false;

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
            ".delete-page.backup",
            "File.Copy(documentPath, backupPath, overwrite: false)",
            "Task.Run(() => _pageOperationService.DeletePage",
            "RestoreHandwritingDocumentState(originalState)",
            "Delete page backup cleanup failed",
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

    private static EditorViewModel CreateViewModel()
        => new(new StubPdfDocumentService(), new StubPdfFileDialogService(null), new StubPdfThumbnailService(), new StubPdfPageImageService());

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
        public Task<IReadOnlyList<PdfThumbnailPreview>> RenderThumbnailsAsync(PdfDocumentInfo document, CancellationToken cancellationToken = default)
        {
            var previews = Enumerable.Range(1, document.PageCount)
                .Select(pageNumber => new PdfThumbnailPreview(pageNumber, CreateThumbnail(pageNumber)))
                .ToList();

            return Task.FromResult<IReadOnlyList<PdfThumbnailPreview>>(previews);
        }

        public Task RenderThumbnailsIncrementalAsync(PdfDocumentInfo document, Action<int, System.Windows.Media.ImageSource> onPageRendered, CancellationToken cancellationToken = default)
        {
            for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
            {
                onPageRendered(pageNumber, CreateThumbnail(pageNumber));
            }

            return Task.CompletedTask;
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
