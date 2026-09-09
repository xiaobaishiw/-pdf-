using System.Windows;
using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class EditorViewModelHandwritingTests
{
    public static void Run()
    {
        SelectPage_ShouldSwitchTheCurrentHandwritingStrokeCollection();
        InkStrokes_ShouldKeepBaseCoordinatesWhenPageScaleChanges();
        SaveAndMergeCommands_ShouldInvokeThePersistenceService();
        SaveDocument_ShouldPersistInkStrokesInBasePageCoordinates();
        SaveDocument_ShouldCommitPendingInkBeforeSerialization();
        CommentAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        ShapeAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        LassoSelection_ShouldSelectAnnotationsInsideTheLoop();
        DirectSelection_ShouldSelectToggleAndMoveAnnotations();
        SelectAllAnnotations_ShouldSelectEveryAnnotationOnTheCurrentPage();
        LassoMove_ShouldMoveSelectedAnnotationsInBaseCoordinates();
        InkAndCommentChanges_ShouldMarkTheDocumentDirtyAndClearAfterSaving();
        TryCloseDocument_ShouldSaveWhenThePromptRequestsIt();
        TryCloseDocument_ShouldCancelWhenThePromptRequestsIt();
        WhiteboardCanvas_ShouldGrowFromContentAndClampBlankPanning();
        WhiteboardExpansionRestrictions_ShouldApplyPerDirectionAndUpdateLive();
        WhiteboardShapeCreation_ShouldUseWorldCoordinatesWithoutExpandingCanvas();
        WhiteboardRecovery_ShouldRestoreUnsavedInkAndClearAfterSave();
        WhiteboardRecovery_ShouldCommitPendingInkFromCleanDocument();
        WhiteboardClose_ShouldPromptAndDiscardRecoveryAfterClosing();
        WhiteboardClose_ShouldCommitAndSavePendingInkBeforeDirtyCheck();
        WhiteboardReopen_ShouldPreserveExactViewportAndSkipScreenInitialization();
        WhiteboardClose_ShouldPersistViewportWithoutContentChanges();
    }

    private static void SelectPage_ShouldSwitchTheCurrentHandwritingStrokeCollection()
    {
        var viewModel = TestEditorViewModelFactory.Create();

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var firstPageStrokes = viewModel.CurrentPageInkStrokes;

        viewModel.SelectPage(2);
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var secondPageStrokes = viewModel.CurrentPageInkStrokes;

        TestAssert.True(firstPageStrokes is not null);
        TestAssert.True(secondPageStrokes is not null);
        TestAssert.True(!ReferenceEquals(firstPageStrokes, secondPageStrokes));
        TestAssert.True(firstPageStrokes is StrokeCollection);
        TestAssert.True(secondPageStrokes is StrokeCollection);
    }

    private static void InkStrokes_ShouldKeepBaseCoordinatesWhenPageScaleChanges()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new ScalingPdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            new StubHandwritingPersistenceService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var stroke = CreateStroke(20, 30, 40, 60, 4.0);
        viewModel.CurrentPageInkStrokes.Add(stroke);

        viewModel.ZoomIn();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(Math.Abs(20d - viewModel.CurrentPageInkStrokes[0].StylusPoints[0].X) < 0.001);
        TestAssert.True(Math.Abs(30d - viewModel.CurrentPageInkStrokes[0].StylusPoints[0].Y) < 0.001);
        TestAssert.True(Math.Abs(40d - viewModel.CurrentPageInkStrokes[0].StylusPoints[1].X) < 0.001);
        TestAssert.True(Math.Abs(60d - viewModel.CurrentPageInkStrokes[0].StylusPoints[1].Y) < 0.001);
    }

    private static void SaveAndMergeCommands_ShouldInvokeThePersistenceService()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SaveDocumentCommand.Execute(null);
        viewModel.MergeDocumentCommand.Execute(null);

        TestAssert.True(persistenceService.SaveCalled);
        TestAssert.True(persistenceService.MergeCalled);
    }

    private static void SaveDocument_ShouldPersistInkStrokesInBasePageCoordinates()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new ScalingPdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.CurrentPageInkStrokes.Add(CreateStroke(20, 30, 40, 60, 4.0));
        viewModel.ZoomIn();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SaveDocument();

        var savedState = persistenceService.CapturedState;
        TestAssert.True(savedState is not null);
        TestAssert.Equal(1, savedState!.Pages.Count);
        TestAssert.Equal(1, savedState.Pages[0].PageNumber);
        TestAssert.Equal(1, savedState.Pages[0].Strokes.Count);
        TestAssert.True(!string.IsNullOrWhiteSpace(savedState.Pages[0].SerializedInk));

        var savedStroke = savedState.Pages[0].Strokes[0];
        TestAssert.True(Math.Abs(20d - savedStroke.Points[0].X) < 0.001);
        TestAssert.True(Math.Abs(30d - savedStroke.Points[0].Y) < 0.001);
        TestAssert.True(Math.Abs(40d - savedStroke.Points[1].X) < 0.001);
        TestAssert.True(Math.Abs(60d - savedStroke.Points[1].Y) < 0.001);
        TestAssert.True(Math.Abs(4d - savedStroke.Thickness) < 0.001);
    }

    private static void SaveDocument_ShouldCommitPendingInkBeforeSerialization()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inkboard-pending-save-{Guid.NewGuid():N}.inkboard");
        var whiteboardService = new WhiteboardDocumentService();
        try
        {
            whiteboardService.Create(path);
            var viewModel = new EditorViewModel(
                new PdfDocumentService(),
                new PdfFileDialogService(),
                new PdfThumbnailService(),
                new PdfPageImageService(),
                new PdfTextSelectionService(),
                new WindowsOfflineOcrService(),
                new ClipboardService(),
                new StubHandwritingPersistenceService(),
                whiteboardDocumentService: whiteboardService);
            viewModel.OpenDocument(path);

            var callbackCalled = false;
            viewModel.PendingInkCommitProvider = () =>
            {
                callbackCalled = true;
                viewModel.CurrentPageInkStrokes.Add(CreateStroke(8, 12, 64, 24, 3.0));
                return true;
            };

            viewModel.SaveDocument();

            var restored = whiteboardService.Load(path);
            TestAssert.True(callbackCalled, "SaveDocument should commit an in-progress prediction before serializing.");
            TestAssert.Equal(1, restored.Content.Pages[0].Strokes.Count);
            TestAssert.True(!viewModel.HasUnsavedChanges);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void CommentAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Comment);
        viewModel.AddCommentAnnotation(new Point(120, 84), "First page comment");

        TestAssert.Equal(1, viewModel.CurrentPageCommentAnnotations.Count);
        TestAssert.Equal("First page comment", viewModel.CurrentPageCommentAnnotations[0].Text);

        viewModel.SelectPage(2);
        TestAssert.Equal(0, viewModel.CurrentPageCommentAnnotations.Count);

        viewModel.SelectPage(1);
        TestAssert.Equal(1, viewModel.CurrentPageCommentAnnotations.Count);
        TestAssert.Equal("First page comment", viewModel.CurrentPageCommentAnnotations[0].Text);

        viewModel.SaveDocumentCommand.Execute(null);

        var savedState = persistenceService.CapturedState;
        TestAssert.True(savedState is not null);
        var savedComments = savedState!.Comments ?? throw new InvalidOperationException("Expected the comment payload to be saved.");
        TestAssert.Equal(1, savedComments.Count);
        TestAssert.Equal("First page comment", savedComments[0].Text);
        TestAssert.Equal(1, savedComments[0].PageNumber);
    }

    private static void ShapeAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Shape);
        viewModel.AddShapeAnnotation(new Rect(32, 44, 180, 96));

        TestAssert.Equal(1, viewModel.CurrentPageShapeAnnotations.Count);
        TestAssert.Equal(32d, viewModel.CurrentPageShapeAnnotations[0].BaseX);
        TestAssert.Equal(44d, viewModel.CurrentPageShapeAnnotations[0].BaseY);

        viewModel.SelectPage(2);
        TestAssert.Equal(0, viewModel.CurrentPageShapeAnnotations.Count);

        viewModel.SelectPage(1);
        TestAssert.Equal(1, viewModel.CurrentPageShapeAnnotations.Count);
        TestAssert.Equal(180d, viewModel.CurrentPageShapeAnnotations[0].Width);
        TestAssert.Equal(96d, viewModel.CurrentPageShapeAnnotations[0].Height);

        viewModel.SaveDocumentCommand.Execute(null);

        var savedState = persistenceService.CapturedState;
        TestAssert.True(savedState is not null);
        var savedShapes = savedState!.Shapes ?? throw new InvalidOperationException("Expected the shape payload to be saved.");
        TestAssert.Equal(1, savedShapes.Count);
        TestAssert.Equal(1, savedShapes[0].PageNumber);
        TestAssert.Equal(32d, savedShapes[0].X);
        TestAssert.Equal(44d, savedShapes[0].Y);
        TestAssert.Equal(180d, savedShapes[0].Width);
        TestAssert.Equal(96d, savedShapes[0].Height);
    }

    private static void LassoSelection_ShouldSelectAnnotationsInsideTheLoop()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            new StubHandwritingPersistenceService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Comment);
        viewModel.AddCommentAnnotation(new Point(120, 84), "First page comment");

        viewModel.SelectTool(EditorToolKind.Shape);
        viewModel.AddShapeAnnotation(new Rect(260, 150, 120, 80));

        viewModel.SelectTool(EditorToolKind.Lasso);
        var selectedCount = viewModel.ApplyLassoSelection(
            new[]
            {
                new Point(90, 50),
                new Point(420, 50),
                new Point(420, 320),
                new Point(90, 320),
            });

        TestAssert.Equal(2, selectedCount);
        TestAssert.True(viewModel.CurrentPageCommentAnnotations[0].IsSelected);
        TestAssert.True(viewModel.CurrentPageShapeAnnotations[0].IsSelected);
    }

    private static void LassoMove_ShouldMoveSelectedAnnotationsInBaseCoordinates()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new ScalingPdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            new StubHandwritingPersistenceService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Comment);
        var comment = viewModel.AddCommentAnnotation(new Point(120, 84), "Move me")!;

        viewModel.SelectTool(EditorToolKind.Shape);
        var shape = viewModel.AddShapeAnnotation(new Rect(260, 150, 120, 80))!;

        viewModel.SelectTool(EditorToolKind.Lasso);
        viewModel.ApplyLassoSelection(
            new[]
            {
                new Point(90, 50),
                new Point(420, 50),
                new Point(420, 320),
                new Point(90, 320),
            });

        var originalCommentBaseX = comment.BaseX;
        var originalCommentBaseY = comment.BaseY;
        var originalShapeBaseX = shape.BaseX;
        var originalShapeBaseY = shape.BaseY;
        var scaleAtMove = viewModel.PageScale;

        var movedCount = viewModel.MoveSelectedAnnotations(new Vector(30, 45));

        TestAssert.Equal(2, movedCount);
        TestAssert.True(Math.Abs((originalCommentBaseX + (30 / scaleAtMove)) - comment.BaseX) < 0.001);
        TestAssert.True(Math.Abs((originalCommentBaseY + (45 / scaleAtMove)) - comment.BaseY) < 0.001);
        TestAssert.True(Math.Abs((originalShapeBaseX + (30 / scaleAtMove)) - shape.BaseX) < 0.001);
        TestAssert.True(Math.Abs((originalShapeBaseY + (45 / scaleAtMove)) - shape.BaseY) < 0.001);

        viewModel.ZoomIn();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(Math.Abs((comment.BaseX * viewModel.PageScale) - comment.X) < 0.001);
        TestAssert.True(Math.Abs((comment.BaseY * viewModel.PageScale) - comment.Y) < 0.001);
        TestAssert.True(Math.Abs((shape.BaseX * viewModel.PageScale) - shape.X) < 0.001);
        TestAssert.True(Math.Abs((shape.BaseY * viewModel.PageScale) - shape.Y) < 0.001);
    }

    private static void DirectSelection_ShouldSelectToggleAndMoveAnnotations()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            new StubHandwritingPersistenceService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Comment);
        var comment = viewModel.AddCommentAnnotation(new Point(120, 84), "direct")!;
        viewModel.SelectTool(EditorToolKind.Shape);
        var shape = viewModel.AddShapeAnnotation(new Rect(360, 220, 100, 60))!;
        viewModel.SelectTool(EditorToolKind.Select);

        TestAssert.True(viewModel.SelectAnnotationAt(new Point(comment.X + 10, comment.Y + 10)));
        TestAssert.True(comment.IsSelected);
        TestAssert.True(!shape.IsSelected);
        TestAssert.True(viewModel.SelectAnnotationAt(new Point(shape.X + 10, shape.Y + 10), toggleSelection: true));
        TestAssert.True(comment.IsSelected && shape.IsSelected);

        var beforeX = comment.BaseX;
        var moved = viewModel.MoveSelectedAnnotations(new Vector(12, 8));
        TestAssert.Equal(2, moved);
        TestAssert.True(comment.BaseX > beforeX);

        TestAssert.True(viewModel.SelectAnnotationAt(new Point(shape.X + 10, shape.Y + 10), toggleSelection: true));
        TestAssert.True(!shape.IsSelected && comment.IsSelected);
    }

    private static void SelectAllAnnotations_ShouldSelectEveryAnnotationOnTheCurrentPage()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            new StubHandwritingPersistenceService());

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Comment);
        viewModel.AddCommentAnnotation(new Point(80, 80), "one");
        viewModel.AddCommentAnnotation(new Point(360, 180), "two");

        TestAssert.Equal(2, viewModel.SelectAllAnnotations());
        TestAssert.True(viewModel.HasSelectedAnnotations);
        TestAssert.True(viewModel.CurrentPageCommentAnnotations.All(comment => comment.IsSelected));
    }

    private static void InkAndCommentChanges_ShouldMarkTheDocumentDirtyAndClearAfterSaving()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        TestAssert.True(!viewModel.HasUnsavedChanges);

        var points = new StylusPointCollection
        {
            new StylusPoint(12, 12),
            new StylusPoint(36, 36),
        };
        viewModel.CurrentPageInkStrokes.Add(new Stroke(points));

        TestAssert.True(viewModel.HasUnsavedChanges);

        viewModel.SaveDocument();

        TestAssert.True(!viewModel.HasUnsavedChanges);
        TestAssert.True(persistenceService.SaveCalled);

        viewModel.SelectTool(EditorToolKind.Comment);
        var comment = viewModel.AddCommentAnnotation(new Point(120, 84), "First page comment");

        TestAssert.True(viewModel.HasUnsavedChanges);

        comment!.Text = "Edited comment";

        TestAssert.True(viewModel.HasUnsavedChanges);
    }

    private static void TryCloseDocument_ShouldSaveWhenThePromptRequestsIt()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var promptService = new StubUnsavedChangesPromptService(true);
        var viewModel = new EditorViewModel(
            new PdfDocumentService(),
            new PdfFileDialogService(),
            new PdfThumbnailService(),
            new PdfPageImageService(),
            new PdfTextSelectionService(),
            new WindowsOfflineOcrService(),
            new ClipboardService(),
            persistenceService);

        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Comment);
        viewModel.AddCommentAnnotation(new Point(120, 84), "Unsaved note");

        var canClose = viewModel.TryCloseDocument(promptService);

        TestAssert.True(canClose);
        TestAssert.True(promptService.WasCalled);
        TestAssert.True(persistenceService.SaveCalled);
        TestAssert.True(!viewModel.HasUnsavedChanges);
    }

    private static void TryCloseDocument_ShouldCancelWhenThePromptRequestsIt()
    {
        var persistenceService = new StubHandwritingPersistenceService();
        var promptService = new StubUnsavedChangesPromptService(UnsavedChangesDecision.Cancel);
        var viewModel = new EditorViewModel(
            new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
            new ClipboardService(), persistenceService);
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.SelectTool(EditorToolKind.Comment);
        viewModel.AddCommentAnnotation(new Point(120, 84), "Unsaved note");

        var canClose = viewModel.TryCloseDocument(promptService);

        TestAssert.True(!canClose);
        TestAssert.True(promptService.WasCalled);
        TestAssert.True(!persistenceService.SaveCalled);
        TestAssert.True(viewModel.HasUnsavedChanges);
    }

    private static void WhiteboardCanvas_ShouldGrowFromContentAndClampBlankPanning()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-canvas-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "canvas.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var viewModel = new EditorViewModel(
                new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
                new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
                new ClipboardService(), new StubHandwritingPersistenceService(),
                whiteboardDocumentService: whiteboardService,
                whiteboardRecoveryService: new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService));
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_000, 700));

            var initialWidth = viewModel.WhiteboardCanvasWidth;
            viewModel.CurrentPageInkStrokes.Add(CreateStroke(initialWidth - 20, 100, initialWidth + 240, 120, 3));
            viewModel.GrowWhiteboardToContentIfNeeded();
            var constrained = viewModel.ConstrainWhiteboardViewportCenter(new Point(100_000, 100_000), new Size(1_000, 700));

            TestAssert.True(viewModel.WhiteboardCanvasWidth > initialWidth);
            TestAssert.True(constrained.X <= viewModel.WhiteboardCanvasWidth - 500 + 0.001);
            TestAssert.True(constrained.Y <= viewModel.WhiteboardCanvasHeight - 350 + 0.001);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardExpansionRestrictions_ShouldApplyPerDirectionAndUpdateLive()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-expansion-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "expansion.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_000, 700));

            var initialWidth = viewModel.WhiteboardCanvasWidth;
            var initialHeight = viewModel.WhiteboardCanvasHeight;

            viewModel.IsWhiteboardRightExpansionBlocked = true;
            TestAssert.True(!viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(initialWidth - 20, 200, 240, 80)));
            TestAssert.Equal(initialWidth, viewModel.WhiteboardCanvasWidth);
            viewModel.IsWhiteboardRightExpansionBlocked = false;
            TestAssert.True(viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(initialWidth - 20, 200, 240, 80)));
            TestAssert.True(viewModel.WhiteboardCanvasWidth > initialWidth);

            viewModel.IsWhiteboardBottomExpansionBlocked = true;
            var heightAfterRightGrowth = viewModel.WhiteboardCanvasHeight;
            TestAssert.True(!viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(300, heightAfterRightGrowth - 20, 80, 240)));
            TestAssert.Equal(heightAfterRightGrowth, viewModel.WhiteboardCanvasHeight);
            viewModel.IsWhiteboardBottomExpansionBlocked = false;
            TestAssert.True(viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(300, heightAfterRightGrowth - 20, 80, 240)));
            TestAssert.True(viewModel.WhiteboardCanvasHeight > heightAfterRightGrowth);

            var widthBeforeLeft = viewModel.WhiteboardCanvasWidth;
            viewModel.IsWhiteboardLeftExpansionBlocked = true;
            TestAssert.True(!viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(20, 260, 80, 60)));
            TestAssert.Equal(widthBeforeLeft, viewModel.WhiteboardCanvasWidth);
            viewModel.IsWhiteboardLeftExpansionBlocked = false;
            TestAssert.True(viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(20, 260, 80, 60)));
            TestAssert.True(viewModel.WhiteboardCanvasWidth > widthBeforeLeft);

            var heightBeforeTop = viewModel.WhiteboardCanvasHeight;
            viewModel.IsWhiteboardTopExpansionBlocked = true;
            TestAssert.True(!viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(260, 20, 60, 80)));
            TestAssert.Equal(heightBeforeTop, viewModel.WhiteboardCanvasHeight);
            viewModel.IsWhiteboardTopExpansionBlocked = false;
            TestAssert.True(viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(260, 20, 60, 80)));
            TestAssert.True(viewModel.WhiteboardCanvasHeight > heightBeforeTop);

            viewModel.IsWhiteboardTopExpansionBlocked = true;
            viewModel.IsWhiteboardBottomExpansionBlocked = true;
            viewModel.IsWhiteboardLeftExpansionBlocked = true;
            viewModel.IsWhiteboardRightExpansionBlocked = true;
            var reopened = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            reopened.OpenDocument(path);
            TestAssert.True(reopened.IsWhiteboardTopExpansionBlocked);
            TestAssert.True(reopened.IsWhiteboardBottomExpansionBlocked);
            TestAssert.True(reopened.IsWhiteboardLeftExpansionBlocked);
            TestAssert.True(reopened.IsWhiteboardRightExpansionBlocked);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardShapeCreation_ShouldUseWorldCoordinatesWithoutExpandingCanvas()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-shape-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "shape.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(
                whiteboardService,
                new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService));
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_000, 700));
            viewModel.SetWhiteboardViewport(1.75, 500, 350, markDirty: false);

            var initialWidth = viewModel.WhiteboardCanvasWidth;
            var initialHeight = viewModel.WhiteboardCanvasHeight;
            var shape = viewModel.AddShapeAnnotation(new Rect(300, 180, 120, 80));
            TestAssert.True(shape is not null);

            var createdShape = shape!;
            var grew = viewModel.GrowWhiteboardToBoundsIfNeeded(
                new Rect(createdShape.BaseX, createdShape.BaseY, createdShape.BaseWidth, createdShape.BaseHeight));

            TestAssert.Equal(300d, createdShape.BaseX);
            TestAssert.Equal(180d, createdShape.BaseY);
            TestAssert.Equal(120d, createdShape.BaseWidth);
            TestAssert.Equal(80d, createdShape.BaseHeight);
            TestAssert.Equal(300d, createdShape.X);
            TestAssert.Equal(180d, createdShape.Y);
            TestAssert.True(!grew);
            TestAssert.Equal(initialWidth, viewModel.WhiteboardCanvasWidth);
            TestAssert.Equal(initialHeight, viewModel.WhiteboardCanvasHeight);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardRecovery_ShouldRestoreUnsavedInkAndClearAfterSave()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-reopen-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "reopen.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);

            var first = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            first.OpenDocument(path);
            first.CurrentPageInkStrokes.Add(CreateStroke(40, 60, 220, 180, 4));
            first.SaveRecoverySnapshotNow();
            File.SetLastWriteTimeUtc(recoveryService.GetRecoveryPath(path), DateTime.UtcNow.AddSeconds(1));

            var restored = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            restored.OpenDocument(path);

            TestAssert.Equal(1, restored.CurrentPageInkStrokes.Count);
            TestAssert.True(restored.HasUnsavedChanges);

            restored.SaveDocument();
            TestAssert.True(recoveryService.LoadNewerThanSource(path) is null);
            TestAssert.Equal(1, whiteboardService.Load(path).Content.Pages[0].Strokes.Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardRecovery_ShouldCommitPendingInkFromCleanDocument()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-pending-recovery-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "pending-recovery.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            var pendingInk = true;
            viewModel.PendingInkCommitProvider = () =>
            {
                if (!pendingInk) return false;
                pendingInk = false;
                viewModel.CurrentPageInkStrokes.Add(CreateStroke(18, 24, 132, 96, 3));
                return true;
            };

            viewModel.SaveRecoverySnapshotNow();
            File.SetLastWriteTimeUtc(recoveryService.GetRecoveryPath(path), DateTime.UtcNow.AddSeconds(1));
            var recovered = recoveryService.LoadNewerThanSource(path);

            TestAssert.True(recovered is not null);
            TestAssert.Equal(1, recovered!.Content.Pages[0].Strokes.Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardClose_ShouldPromptAndDiscardRecoveryAfterClosing()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-close-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "close.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            viewModel.CurrentPageInkStrokes.Add(CreateStroke(40, 60, 220, 180, 4));
            viewModel.SaveRecoverySnapshotNow();
            File.SetLastWriteTimeUtc(recoveryService.GetRecoveryPath(path), DateTime.UtcNow.AddSeconds(1));
            var prompt = new StubUnsavedChangesPromptService(UnsavedChangesDecision.DontSave);

            var canClose = viewModel.TryCloseDocument(prompt);

            TestAssert.True(canClose);
            TestAssert.True(prompt.WasCalled);
            TestAssert.True(recoveryService.LoadNewerThanSource(path) is not null);
            viewModel.RecordCurrentDocumentClosed();
            TestAssert.True(recoveryService.LoadNewerThanSource(path) is null);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardClose_ShouldCommitAndSavePendingInkBeforeDirtyCheck()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-pending-close-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "pending-close.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            var pendingInk = true;
            viewModel.PendingInkCommitProvider = () =>
            {
                if (!pendingInk) return false;
                pendingInk = false;
                viewModel.CurrentPageInkStrokes.Add(CreateStroke(22, 28, 180, 112, 4));
                return true;
            };
            var prompt = new StubUnsavedChangesPromptService(UnsavedChangesDecision.Save);

            var canClose = viewModel.TryCloseDocument(prompt);
            var persisted = whiteboardService.Load(path);

            TestAssert.True(canClose);
            TestAssert.True(prompt.WasCalled, "Pending ink must make a clean document dirty before close decides whether to prompt.");
            TestAssert.Equal(1, persisted.Content.Pages[0].Strokes.Count);
            TestAssert.True(!viewModel.HasUnsavedChanges);
            TestAssert.True(recoveryService.LoadNewerThanSource(path) is null);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardReopen_ShouldPreserveExactViewportAndSkipScreenInitialization()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-viewport-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "viewport.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var first = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            first.OpenDocument(path);

            TestAssert.True(first.IsInitialWhiteboardViewportPending);
            first.InitializeWhiteboardCanvasForViewport(new Size(1_024, 720));
            TestAssert.Equal(1d, first.WhiteboardZoom);
            TestAssert.Equal(1_024d, first.WhiteboardCanvasWidth);
            TestAssert.Equal(720d, first.WhiteboardCanvasHeight);

            first.SetWhiteboardViewport(2.25, 620, 410, markDirty: false);
            TestAssert.Equal(1d / 2.25d, first.WhiteboardInverseZoom);
            first.SaveDocument();

            var reopened = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            reopened.OpenDocument(path);
            reopened.InitializeWhiteboardCanvasForViewport(new Size(1_600, 900));

            TestAssert.True(!reopened.IsInitialWhiteboardViewportPending);
            TestAssert.Equal(2.25, reopened.WhiteboardZoom);
            TestAssert.Equal(1d / 2.25d, reopened.WhiteboardInverseZoom);
            TestAssert.Equal(620d, reopened.WhiteboardCenterX);
            TestAssert.Equal(410d, reopened.WhiteboardCenterY);
            TestAssert.Equal(1_024d, reopened.WhiteboardCanvasWidth);
            TestAssert.Equal(720d, reopened.WhiteboardCanvasHeight);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardClose_ShouldPersistViewportWithoutContentChanges()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-close-view-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "close-view.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_200, 800));
            viewModel.SetWhiteboardViewport(1.75, 700, 460, markDirty: false);
            var prompt = new StubUnsavedChangesPromptService(UnsavedChangesDecision.Cancel);

            var canClose = viewModel.TryCloseDocument(prompt);
            var persisted = whiteboardService.Load(path);

            TestAssert.True(canClose);
            TestAssert.True(!prompt.WasCalled);
            TestAssert.Equal(1.75, persisted.Viewport.Zoom);
            TestAssert.Equal(700d, persisted.Viewport.OffsetX);
            TestAssert.Equal(460d, persisted.Viewport.OffsetY);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static EditorViewModel CreateWhiteboardViewModel(
        IWhiteboardDocumentService whiteboardService,
        IWhiteboardRecoveryService recoveryService)
        => new(
            new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
            new ClipboardService(), new StubHandwritingPersistenceService(),
            whiteboardDocumentService: whiteboardService,
            whiteboardRecoveryService: recoveryService);

    private sealed class StubHandwritingPersistenceService : IHandwritingPersistenceService
    {
        public bool SaveCalled { get; private set; }
        public bool MergeCalled { get; private set; }
        public HandwritingDocumentState? CapturedState { get; private set; }

        public HandwritingDocumentState LoadEditableState(string pdfPath)
            => new(pdfPath, Array.Empty<HandwritingPageState>());

        public void SaveEditableState(string pdfPath, HandwritingDocumentState state)
        {
            SaveCalled = true;
            CapturedState = state;
        }

        public void MergeIntoPdf(string pdfPath, HandwritingDocumentState state)
        {
            MergeCalled = true;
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

    private sealed class StubUnsavedChangesPromptService : IUnsavedChangesPromptService
    {
        private readonly UnsavedChangesDecision _decision;

        public StubUnsavedChangesPromptService(bool shouldSave)
            : this(shouldSave ? UnsavedChangesDecision.Save : UnsavedChangesDecision.DontSave)
        {
        }

        public StubUnsavedChangesPromptService(UnsavedChangesDecision decision)
        {
            _decision = decision;
        }

        public bool WasCalled { get; private set; }

        public UnsavedChangesDecision ConfirmClose(string documentTitle)
        {
            WasCalled = true;
            return _decision;
        }
    }

    private static Stroke CreateStroke(double startX, double startY, double endX, double endY, double thickness)
    {
        var points = new StylusPointCollection
        {
            new StylusPoint(startX, startY),
            new StylusPoint(endX, endY),
        };

        var stroke = new Stroke(points);
        stroke.DrawingAttributes.Width = thickness;
        stroke.DrawingAttributes.Height = thickness;
        stroke.DrawingAttributes.Color = Colors.DarkBlue;
        stroke.DrawingAttributes.FitToCurve = true;
        return stroke;
    }
}
