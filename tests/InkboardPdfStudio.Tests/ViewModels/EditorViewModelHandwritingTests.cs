using System.Windows;
using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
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
        SaveDocument_ShouldPreservePressureStrokePointCount();
        SaveDocument_ShouldRelocateToAWritableCopyWhenTheOriginalPathIsDenied();
        SaveDocument_ShouldNotRelocateOnAnUnrelatedIoFailure();
        SaveDocumentAsync_ShouldRelocateToAWritableCopyWhenTheOriginalPathIsDenied();
        SaveDocument_ShouldClearTheReadOnlyAttributeAndStayInPlace();
        SerializedInkRestore_ShouldKeepNativeDrawingAttributes();
        CommentAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        ShapeAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        LassoSelection_ShouldSelectAnnotationsInsideTheLoop();
        LassoSelection_ShouldSelectCommentWhenLoopOnlyTouchesBubbleEdge();
        DirectSelection_ShouldSelectToggleAndMoveAnnotations();
        SelectAllAnnotations_ShouldSelectEveryAnnotationOnTheCurrentPage();
        LassoMove_ShouldMoveSelectedAnnotationsInBaseCoordinates();
        InkAndCommentChanges_ShouldMarkTheDocumentDirtyAndClearAfterSaving();
        TryCloseDocument_ShouldSaveWhenThePromptRequestsIt();
        TryCloseDocument_ShouldCancelWhenThePromptRequestsIt();
        WhiteboardCanvas_ShouldGrowFromContentAndClampBlankPanning();
        WhiteboardExpansionRestrictions_ShouldApplyPerDirectionAndUpdateLive();
        WhiteboardBackgroundOrigin_ShouldFollowEdgeExpansionAndPersist();
        WhiteboardGrowth_ShouldPreserveInkGeometryAndPenData();
        WhiteboardShapeCreation_ShouldUseWorldCoordinatesWithoutExpandingCanvas();
        WhiteboardComments_ShouldCreateTextAndLayerAnnotationsInWorldCoordinates();
        EmbeddedLayers_ShouldPersistIndependentInkAndComments();
        NestedLayerComments_ShouldBeForbiddenInsideAChildLayer();
        WhiteboardRecovery_ShouldRestoreUnsavedInkAndClearAfterSave();
        WhiteboardClose_ShouldPromptAndDiscardRecoveryAfterClosing();
        WhiteboardReopen_ShouldPreserveExactViewportAndSkipScreenInitialization();
        WhiteboardClose_ShouldPersistViewportWithoutContentChanges();
        WhiteboardCommentBubbles_ShouldBeDocumentSizedAndFollowTheZoom();
        UnifiedHistory_ShouldUndoAndRedoShapeAndCommentEdits();
        UnifiedHistory_ShouldKeepContinuousPageCollectionsBoundDuringRestore();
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

    private static void UnifiedHistory_ShouldUndoAndRedoShapeAndCommentEdits()
    {
        var viewModel = TestEditorViewModelFactory.Create();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        var shape = viewModel.AddShapeAnnotation(new Rect(80, 90, 120, 70));
        TestAssert.True(shape is not null);
        TestAssert.True(viewModel.CanUndo);
        TestAssert.True(viewModel.Undo());
        TestAssert.Equal(0, viewModel.CurrentPageShapeAnnotations.Count);
        TestAssert.True(viewModel.Redo());
        TestAssert.Equal(1, viewModel.CurrentPageShapeAnnotations.Count);

        var comment = viewModel.AddCommentAnnotation(new Point(260, 180));
        TestAssert.True(comment is not null);
        comment!.Text = "撤回测试";
        TestAssert.True(viewModel.Undo());
        TestAssert.Equal(string.Empty, viewModel.CurrentPageCommentAnnotations[0].Text);
        TestAssert.True(viewModel.Redo());
        TestAssert.Equal("撤回测试", viewModel.CurrentPageCommentAnnotations[0].Text);
    }

    private static void UnifiedHistory_ShouldKeepContinuousPageCollectionsBoundDuringRestore()
    {
        var viewModel = TestEditorViewModelFactory.Create();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
        viewModel.SetPageDisplayMode(PageDisplayMode.Continuous);

        var firstPage = viewModel.ContinuousPages[0];
        viewModel.AddShapeAnnotation(new Rect(120, 130, 80, 60));
        TestAssert.Equal(1, firstPage.ShapeAnnotations.Count);

        TestAssert.True(viewModel.Undo());
        TestAssert.Equal(0, firstPage.ShapeAnnotations.Count);

        TestAssert.True(viewModel.Redo());
        TestAssert.Equal(1, firstPage.ShapeAnnotations.Count);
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

    private static void SaveDocument_ShouldPreservePressureStrokePointCount()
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

        var sourcePoints = new StylusPointCollection
        {
            new StylusPoint(100, 120, 0.08f),
            new StylusPoint(101, 121, 0.22f),
            new StylusPoint(102, 121.5, 0.48f),
            new StylusPoint(103, 122.5, 0.91f),
            new StylusPoint(104.5, 124, 0.35f),
            new StylusPoint(106, 126, 0.77f),
        };
        var stroke = new Stroke(sourcePoints);
        stroke.DrawingAttributes.Color = Colors.DarkBlue;
        stroke.DrawingAttributes.Width = 4;
        stroke.DrawingAttributes.Height = 4;
        viewModel.CurrentPageInkStrokes.Add(stroke);

        viewModel.SaveDocument();

        var savedPage = persistenceService.CapturedState?.Pages.Single()
            ?? throw new InvalidOperationException("Expected the pressure stroke to be saved.");
        var savedStroke = savedPage.Strokes.Single();
        TestAssert.Equal(sourcePoints.Count, savedStroke.Points.Count);
        TestAssert.Equal(sourcePoints.Count, savedPage.SerializedInkPointCount);
        TestAssert.Equal(1, savedPage.SerializedInkStrokeCount);
        for (var index = 0; index < sourcePoints.Count; index++)
        {
            TestAssert.True(Math.Abs(sourcePoints[index].PressureFactor - savedStroke.Points[index].Pressure) < 0.001);
        }
    }

    private static void SaveDocument_ShouldRelocateToAWritableCopyWhenTheOriginalPathIsDenied()
    {
        var persistenceService = new StubHandwritingPersistenceService
        {
            NextSaveFailure = new UnauthorizedAccessException("Access to the path is denied."),
        };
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

        var originalPath = viewModel.DocumentPath;
        var relocatedPath = Path.Combine(Path.GetTempPath(), $"relocated-{Guid.NewGuid():N}.pdf");
        string? notifiedPreviousPath = null;
        string? notifiedCurrentPath = null;
        var relocateCalls = 0;
        viewModel.InaccessibleDocumentRelocator = path =>
        {
            relocateCalls++;
            TestAssert.Equal(originalPath, path);
            return relocatedPath;
        };
        viewModel.DocumentRelocatedCallback = (previousPath, currentPath) =>
        {
            notifiedPreviousPath = previousPath;
            notifiedCurrentPath = currentPath;
        };

        viewModel.SaveDocument();

        TestAssert.Equal(1, relocateCalls);
        TestAssert.Equal(2, persistenceService.SavedPaths.Count);
        TestAssert.Equal(originalPath, persistenceService.SavedPaths[0]);
        TestAssert.Equal(relocatedPath, persistenceService.SavedPaths[1]);
        TestAssert.Equal(relocatedPath, viewModel.DocumentPath);
        TestAssert.Equal(Path.GetFileNameWithoutExtension(relocatedPath), viewModel.DocumentTitle);
        TestAssert.Equal(originalPath, notifiedPreviousPath);
        TestAssert.Equal(relocatedPath, notifiedCurrentPath);
        TestAssert.True(!viewModel.HasUnsavedChanges);
    }

    private static void SaveDocument_ShouldNotRelocateOnAnUnrelatedIoFailure()
    {
        var persistenceService = new StubHandwritingPersistenceService
        {
            NextSaveFailure = new IOException("The disk is full.", unchecked((int)0x80070070)),
        };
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

        var relocateCalls = 0;
        viewModel.InaccessibleDocumentRelocator = _ =>
        {
            relocateCalls++;
            return Path.Combine(Path.GetTempPath(), $"relocated-{Guid.NewGuid():N}.pdf");
        };

        var thrown = false;
        try
        {
            viewModel.SaveDocument();
        }
        catch (IOException)
        {
            thrown = true;
        }

        TestAssert.True(thrown, "A disk-full failure must still surface to the caller.");
        TestAssert.Equal(0, relocateCalls);
        TestAssert.Equal(1, persistenceService.SavedPaths.Count);
    }

    private static void SaveDocumentAsync_ShouldRelocateToAWritableCopyWhenTheOriginalPathIsDenied()
    {
        var persistenceService = new StubHandwritingPersistenceService
        {
            NextSaveFailure = new UnauthorizedAccessException("Access to the path is denied."),
        };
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

        var originalPath = viewModel.DocumentPath;
        var relocatedPath = Path.Combine(Path.GetTempPath(), $"relocated-{Guid.NewGuid():N}.pdf");
        string? notifiedCurrentPath = null;
        viewModel.InaccessibleDocumentRelocator = _ => relocatedPath;
        viewModel.DocumentRelocatedCallback = (_, currentPath) => notifiedCurrentPath = currentPath;

        viewModel.SaveDocumentAsync().GetAwaiter().GetResult();

        TestAssert.Equal(2, persistenceService.SavedPaths.Count);
        TestAssert.Equal(originalPath, persistenceService.SavedPaths[0]);
        TestAssert.Equal(relocatedPath, persistenceService.SavedPaths[1]);
        TestAssert.Equal(relocatedPath, viewModel.DocumentPath);
        TestAssert.Equal(relocatedPath, notifiedCurrentPath);
    }

    private static void SaveDocument_ShouldClearTheReadOnlyAttributeAndStayInPlace()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inkboard-readonly-{Guid.NewGuid():N}.pdf");
        try
        {
            new PdfDocumentCreationService().Create(path, new PdfCreationOptions(320, 240, "#FFFFFF", 24));
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

            var persistenceService = new PdfHandwritingPersistenceService();
            var viewModel = new EditorViewModel(
                new PdfDocumentService(),
                new PdfFileDialogService(),
                new PdfThumbnailService(),
                new PdfPageImageService(),
                new PdfTextSelectionService(),
                new WindowsOfflineOcrService(),
                new ClipboardService(),
                persistenceService);

            viewModel.OpenDocument(path);
            viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            viewModel.CurrentPageInkStrokes.Add(CreateStroke(20, 30, 40, 60, 4.0));

            var relocateCalls = 0;
            viewModel.InaccessibleDocumentRelocator = _ =>
            {
                relocateCalls++;
                return Path.Combine(Path.GetTempPath(), $"relocated-{Guid.NewGuid():N}.pdf");
            };

            viewModel.SaveDocument();

            TestAssert.Equal(0, relocateCalls);
            TestAssert.Equal(path, viewModel.DocumentPath);
            TestAssert.True(
                (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0,
                "Saving must clear the read-only attribute so the document can stay in place.");
            var saved = persistenceService.LoadEditableState(path);
            TestAssert.Equal(1, saved.Pages.Single().Strokes.Count);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                File.Delete(path);
            }
        }
    }

    private static void SerializedInkRestore_ShouldKeepNativeDrawingAttributes()
    {
        var attributes = new DrawingAttributes
        {
            Color = Color.FromArgb(128, 250, 204, 21),
            Width = 18,
            Height = 6,
            FitToCurve = false,
            IsHighlighter = true,
            StylusTip = StylusTip.Rectangle,
            StylusTipTransform = new Matrix(0.8, 0.15, -0.1, 1.1, 0, 0),
            IgnorePressure = false,
        };
        var source = new StrokeCollection
        {
            new Stroke(new StylusPointCollection
            {
                new StylusPoint(20, 30, 0.12f),
                new StylusPoint(35, 46, 0.86f),
            })
            {
                DrawingAttributes = attributes,
            },
        };
        var page = new HandwritingPageState(
            1,
            HandwritingStrokeCollectionConverter.Convert(source, 1),
            680,
            470,
            HandwritingInkCodec.Encode(source),
            source.Count,
            source.Sum(stroke => stroke.StylusPoints.Count));

        var createMethod = typeof(EditorViewModel).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(method => method.Name == "CreateStrokeCollection" &&
                              method.GetParameters().Length == 1 &&
                              method.GetParameters()[0].ParameterType == typeof(HandwritingPageState))
            ?? throw new InvalidOperationException("CreateStrokeCollection was not found.");
        var restored = (StrokeCollection?)createMethod.Invoke(null, new object?[] { page })
            ?? throw new InvalidOperationException("Serialized ink was not restored.");
        var restoredAttributes = restored[0].DrawingAttributes;

        TestAssert.Equal(attributes.Width, restoredAttributes.Width);
        TestAssert.Equal(attributes.Height, restoredAttributes.Height);
        TestAssert.Equal(attributes.FitToCurve, restoredAttributes.FitToCurve);
        TestAssert.Equal(attributes.IsHighlighter, restoredAttributes.IsHighlighter);
        TestAssert.Equal(attributes.StylusTip, restoredAttributes.StylusTip);
        TestAssert.Equal(attributes.StylusTipTransform.M11, restoredAttributes.StylusTipTransform.M11);
        TestAssert.Equal(attributes.StylusTipTransform.M12, restoredAttributes.StylusTipTransform.M12);
        TestAssert.Equal(attributes.StylusTipTransform.M21, restoredAttributes.StylusTipTransform.M21);
        TestAssert.Equal(attributes.StylusTipTransform.M22, restoredAttributes.StylusTipTransform.M22);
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

    private static void LassoSelection_ShouldSelectCommentWhenLoopOnlyTouchesBubbleEdge()
    {
        var viewModel = TestEditorViewModelFactory.Create();
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.SelectTool(EditorToolKind.Comment);
        var comment = viewModel.AddCommentAnnotation(new Point(120, 84), "Edge selection")!;

        viewModel.SelectTool(EditorToolKind.Lasso);
        var selectedCount = viewModel.ApplyLassoSelection(
            new[]
            {
                new Point(comment.X + 20, comment.Y - 6),
                new Point(comment.X + 44, comment.Y - 6),
                new Point(comment.X + 44, comment.Y + 34),
                new Point(comment.X + 20, comment.Y + 34),
            });

        TestAssert.Equal(1, selectedCount);
        TestAssert.True(comment.IsSelected);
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

        // Comment bubbles are anchored by their center and keep a constant screen size,
        // so the rendered top-left corner is offset by half the marker.
        TestAssert.True(Math.Abs((comment.BaseX * viewModel.PageScale) - (comment.X + (comment.DisplayMarkerSize / 2))) < 0.001);
        TestAssert.True(Math.Abs((comment.BaseY * viewModel.PageScale) - (comment.Y + (comment.DisplayMarkerSize / 2))) < 0.001);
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
            // 在最大偏移处至少保留八分之一视口的纸面，缩到很小时则保留整张纸。
            TestAssert.Equal(viewModel.WhiteboardCanvasWidth + 375, constrained.X);
            TestAssert.Equal(viewModel.WhiteboardCanvasHeight + 262.5, constrained.Y);
            var farLeft = viewModel.ConstrainWhiteboardViewportCenter(new Point(-100_000, -100_000), new Size(1_000, 700));
            TestAssert.Equal(new Point(-375, -262.5), farLeft);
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

    private static void WhiteboardGrowth_ShouldPreserveInkGeometryAndPenData()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-translation-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "drawing.inkboard");
        try
        {
            var service = new WhiteboardDocumentService();
            var recovery = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), service);
            service.Create(path);
            var board = CreateWhiteboardViewModel(service, recovery);
            board.OpenDocument(path);
            var authored = new Guid("4cdc735c-61da-4e20-9e87-869e08975487");
            var ink = new Stroke(new StylusPointCollection(Enumerable.Range(0, 64)
                .Select(i => new StylusPoint(20 + i * 2, 60 + Math.Sin(i / 6d) * 23, .2f + .01f * i))))
            {
                DrawingAttributes = new DrawingAttributes { Color = Colors.DarkBlue, Width = 5, Height = 4, FitToCurve = true },
            };
            ink.AddPropertyData(authored, 1234);
            var marker = ink.Clone();
            marker.DrawingAttributes.IsHighlighter = true;
            marker.DrawingAttributes.Color = Colors.Gold;
            board.CurrentPageInkStrokes.Add(ink);
            board.CurrentPageInkStrokes.Add(marker);
            board.SaveDocument();

            var loaded = CreateWhiteboardViewModel(service, recovery);
            loaded.OpenDocument(path);
            var actual = loaded.CurrentPageInkStrokes[0];
            var expected = new Stroke(actual.StylusPoints.Clone(), actual.DrawingAttributes.Clone());
            var initial = actual.StylusPoints[0];
            var delta = WhiteboardDocument.ExtensionChunk;
            for (int i = 1; i <= 3; i++)
            {
                TestAssert.True(loaded.GrowWhiteboardToBoundsIfNeeded(new Rect(12, 12, 80, 40)));
                var translation = Matrix.Identity;
                translation.Translate(delta, delta);
                expected.Transform(translation, false);
                TestAssert.True(Math.Abs(expected.GetBounds().Left - actual.GetBounds().Left) < 0.01);
                TestAssert.True(actual.HitTest((Point)actual.StylusPoints[12], 6), "Translated ink must remain erasable.");
                TestAssert.True(Math.Abs(actual.StylusPoints[0].X - initial.X - i * delta) < 0.01);
                TestAssert.Equal(initial.PressureFactor, actual.StylusPoints[0].PressureFactor);
                TestAssert.True(RenderStroke(expected, i * delta).SequenceEqual(RenderStroke(actual, i * delta)),
                    "The shifted cached outline should match WPF's native pen rendering.");
            }
            TestAssert.Equal(1234, (int)actual.GetPropertyData(authored));
            TestAssert.True(loaded.CurrentPageInkStrokes[1].DrawingAttributes.IsHighlighter);
            actual.DrawingAttributes.Width = expected.DrawingAttributes.Width = 9;
            actual.DrawingAttributes.Color = expected.DrawingAttributes.Color = Colors.Red;
            actual.StylusPoints[8] = expected.StylusPoints[8] = new StylusPoint(3 * delta + 35, 3 * delta + 30, .75f);
            TestAssert.True(RenderStroke(expected, 3 * delta).SequenceEqual(RenderStroke(actual, 3 * delta)),
                "Editing points, thickness or color must invalidate the translated outline.");
            loaded.MarkCurrentPageInkEdited();
            loaded.SaveDocument();
            var reopened = CreateWhiteboardViewModel(service, recovery);
            reopened.OpenDocument(path);
            var restored = reopened.CurrentPageInkStrokes[0];
            TestAssert.Equal(2, reopened.CurrentPageInkStrokes.Count);
            TestAssert.Equal(1234, (int)restored.GetPropertyData(authored));
            TestAssert.Equal(Colors.Red, restored.DrawingAttributes.Color);
            TestAssert.True(Math.Abs(restored.StylusPoints[8].X - actual.StylusPoints[8].X) < .05);
            TestAssert.True(Math.Abs(restored.StylusPoints[8].PressureFactor - .75f) < .01);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static byte[] RenderStroke(Stroke stroke, double offset)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new TranslateTransform(-offset, -offset));
            stroke.Draw(context);
            context.Pop();
        }
        var image = new RenderTargetBitmap(180, 128, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var pixels = new byte[180 * 128 * 4];
        image.CopyPixels(pixels, 180 * 4, 0);
        TestAssert.True(pixels.Any(value => value != 0), "Expected a visible ink outline.");
        return pixels;
    }

    private static void WhiteboardBackgroundOrigin_ShouldFollowEdgeExpansionAndPersist()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-background-origin-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "background-origin.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_000, 700));

            TestAssert.Equal(0d, viewModel.WhiteboardBackgroundOriginX);
            TestAssert.Equal(0d, viewModel.WhiteboardBackgroundOriginY);

            viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(20, 260, 80, 60));
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, viewModel.WhiteboardBackgroundOriginX);
            TestAssert.Equal(0d, viewModel.WhiteboardBackgroundOriginY);

            viewModel.GrowWhiteboardToBoundsIfNeeded(new Rect(260, 20, 60, 80));
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, viewModel.WhiteboardBackgroundOriginX);
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, viewModel.WhiteboardBackgroundOriginY);

            viewModel.SaveDocument();
            var persisted = whiteboardService.Load(path);
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, persisted.BackgroundOriginX);
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, persisted.BackgroundOriginY);

            var reopened = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            reopened.OpenDocument(path);
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, reopened.WhiteboardBackgroundOriginX);
            TestAssert.Equal(WhiteboardDocument.ExtensionChunk, reopened.WhiteboardBackgroundOriginY);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private static void WhiteboardComments_ShouldCreateTextAndLayerAnnotationsInWorldCoordinates()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-comment-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "comment.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var viewModel = CreateWhiteboardViewModel(
                whiteboardService,
                new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService));
            viewModel.OpenDocument(path);
            viewModel.InitializeWhiteboardCanvasForViewport(new Size(1_000, 700));
            viewModel.SelectTool(EditorToolKind.Comment);

            var textComment = viewModel.AddCommentAnnotation(new Point(320, 220));
            TestAssert.True(textComment is not null);
            viewModel.CreateTextCommentCommand.Execute(null);
            TestAssert.True(viewModel.IsCommentEditorOpen);
            viewModel.CloseCommentEditor();

            var layerComment = viewModel.AddCommentAnnotation(new Point(720, 460));
            TestAssert.True(layerComment is not null);
            viewModel.LayerNameDraft = "白板子图层";
            viewModel.CreateLayerCommand.Execute(null);

            TestAssert.Equal(1, viewModel.DocumentLayers.Count);
            TestAssert.True(viewModel.IsEmbeddedWhiteboardDocument);
            TestAssert.Equal(viewModel.DocumentLayers[0].Id, layerComment!.LayerId);

            viewModel.SaveDocument();
            var savedDocument = whiteboardService.Load(path);
            if (savedDocument is null) throw new InvalidOperationException("Saved whiteboard document could not be reloaded.");
            if (savedDocument.Content.Layers is null) throw new InvalidOperationException("Saved whiteboard layers could not be reloaded.");
            TestAssert.Equal(1, savedDocument.Content.Layers.Count);
            viewModel.CloseLayerEditor();
            TestAssert.True(viewModel.IsWhiteboardDocument);
            TestAssert.True(!viewModel.IsEmbeddedWhiteboardDocument);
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

    private static void NestedLayerComments_ShouldBeForbiddenInsideAChildLayer()
    {
        var persistence = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
            new ClipboardService(), persistence);
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.AddCommentAnnotation(new Point(80, 80));
        viewModel.LayerNameDraft = "外层图层";
        viewModel.CreateLayerCommand.Execute(null);

        TestAssert.Equal(1, viewModel.DocumentLayers.Count);
        TestAssert.True(viewModel.IsEmbeddedWhiteboardDocument, "Creating a layer comment should open the child layer.");
        TestAssert.True(
            !viewModel.CanCreateCommentLayer,
            "A child layer must not offer the whiteboard comment type, otherwise layers would nest.");

        // Inside the child layer a new bubble may only become a plain text comment.
        var pending = viewModel.AddCommentAnnotation(new Point(220, 220));
        TestAssert.True(pending is not null);
        viewModel.LayerNameDraft = "嵌套图层";
        viewModel.CreateLayerCommand.Execute(null);
        TestAssert.Equal(1, viewModel.DocumentLayers.Count);
        TestAssert.True(!viewModel.IsLayerNameOpen, "The layer name step must not open inside a child layer.");

        viewModel.BeginCreateLayer();
        TestAssert.True(!viewModel.IsLayerNameOpen, "BeginCreateLayer must be ignored inside a child layer.");

        // Leaving the child layer restores the whiteboard comment option.
        viewModel.CloseLayerEditor();
        TestAssert.True(!viewModel.IsEmbeddedWhiteboardDocument);
        TestAssert.True(viewModel.CanCreateCommentLayer, "Leaving the child layer restores whiteboard comments.");

        viewModel.AddCommentAnnotation(new Point(360, 360));
        viewModel.LayerNameDraft = "第二个图层";
        viewModel.CreateLayerCommand.Execute(null);
        TestAssert.Equal(2, viewModel.DocumentLayers.Count);
    }

    private static void EmbeddedLayers_ShouldPersistIndependentInkAndComments()
    {
        var persistence = new StubHandwritingPersistenceService();
        var viewModel = new EditorViewModel(
            new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
            new ClipboardService(), persistence);
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        viewModel.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();

        viewModel.AddCommentAnnotation(new Point(80, 80));
        viewModel.LayerNameDraft = "保存图层一";
        viewModel.CreateLayerCommand.Execute(null);
        var firstLayer = viewModel.DocumentLayers[0];
        viewModel.CloseLayerEditor();

        viewModel.AddCommentAnnotation(new Point(360, 360));
        viewModel.LayerNameDraft = "保存图层二";
        viewModel.CreateLayerCommand.Execute(null);
        var secondLayer = viewModel.DocumentLayers[1];
        viewModel.CloseLayerEditor();

        viewModel.OpenLayer(firstLayer);
        viewModel.CurrentPageInkStrokes.Add(CreateStroke(12, 18, 44, 52, 3));
        viewModel.AddCommentAnnotation(new Point(120, 120));
        viewModel.CreateTextComment();
        viewModel.ActiveComment!.Text = "第一层内容";
        viewModel.CloseLayerEditor();
        TestAssert.Equal(1, firstLayer.Content.Pages.Count);
        TestAssert.Equal(1, firstLayer.Content.Pages[0].Strokes.Count);

        viewModel.OpenLayer(secondLayer);
        viewModel.CurrentPageInkStrokes.Add(CreateStroke(72, 78, 104, 112, 5));
        viewModel.AddCommentAnnotation(new Point(420, 420));
        viewModel.CreateTextComment();
        viewModel.ActiveComment!.Text = "第二层内容";
        viewModel.CloseLayerEditor();

        viewModel.SaveDocument();

        var savedLayers = persistence.CapturedState?.Layers;
        TestAssert.True(savedLayers is not null);
        TestAssert.Equal(2, savedLayers!.Count);
        TestAssert.Equal(1, savedLayers[0].Content.Pages[0].Strokes.Count);
        TestAssert.Equal(1, savedLayers[1].Content.Pages[0].Strokes.Count);
        TestAssert.True(Math.Abs(12d - savedLayers[0].Content.Pages[0].Strokes[0].Points[0].X) < 0.001);
        TestAssert.True(Math.Abs(72d - savedLayers[1].Content.Pages[0].Strokes[0].Points[0].X) < 0.001);
        TestAssert.Equal("第一层内容", savedLayers[0].Content.Comments![0].Text);
        TestAssert.Equal("第二层内容", savedLayers[1].Content.Comments![0].Text);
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

    private static void WhiteboardCommentBubbles_ShouldBeDocumentSizedAndFollowTheZoom()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-comment-size-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "comments.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            var recoveryService = new WhiteboardRecoveryService(Path.Combine(directory, "recovery"), whiteboardService);
            whiteboardService.Create(path);

            var viewModel = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            viewModel.OpenDocument(path);

            var comment = viewModel.AddCommentAnnotation(new Point(470, 157));
            TestAssert.True(comment is not null, "The whiteboard should accept a comment bubble.");
            var markerSize = comment!.MarkerSize;

            // The bubble is document sized, so it keeps its world size and grows on screen
            // together with the rest of the whiteboard content.
            viewModel.SetWhiteboardViewport(3.38, 512, 128, markDirty: false);
            AssertCommentMarkerDocumentSize(comment, markerSize, 1.0);

            viewModel.SetWhiteboardViewport(0.5, 512, 128, markDirty: false);
            AssertCommentMarkerDocumentSize(comment, markerSize, 1.0);

            viewModel.SetWhiteboardViewport(3.38, 512, 128, markDirty: false);
            viewModel.SaveDocument();

            // Reopening a document that stored the zoomed viewport must keep the same
            // document sized bubble, which then renders zoom times larger on screen.
            var reopened = CreateWhiteboardViewModel(whiteboardService, recoveryService);
            reopened.OpenDocument(path);
            TestAssert.True(
                Math.Abs(reopened.WhiteboardZoom - 3.38) < 0.01,
                $"The saved whiteboard zoom should be restored, got {reopened.WhiteboardZoom:0.###}.");

            var restored = reopened.CurrentPageCommentAnnotations.FirstOrDefault();
            TestAssert.True(restored is not null, "The saved comment bubble should be restored.");
            AssertCommentMarkerDocumentSize(restored!, restored!.MarkerSize, 1.0);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static void AssertCommentMarkerDocumentSize(
        CommentAnnotationViewModel comment,
        double markerSize,
        double expectedDisplayScale)
    {
        TestAssert.True(
            Math.Abs(comment.DisplayMarkerSize - (markerSize * expectedDisplayScale)) < 0.01,
            $"A whiteboard bubble should keep its document size {markerSize:0.##}, " +
            $"but its display size is {comment.DisplayMarkerSize:0.###}.");
    }

    private sealed class StubHandwritingPersistenceService : IHandwritingPersistenceService
    {
        public bool SaveCalled { get; private set; }
        public bool MergeCalled { get; private set; }
        public HandwritingDocumentState? CapturedState { get; private set; }
        public Exception? NextSaveFailure { get; set; }
        public List<string> SavedPaths { get; } = new();

        public HandwritingDocumentState LoadEditableState(string pdfPath)
            => new(pdfPath, Array.Empty<HandwritingPageState>());

        public void SaveEditableState(string pdfPath, HandwritingDocumentState state)
        {
            SavedPaths.Add(pdfPath);
            if (NextSaveFailure is { } failure)
            {
                NextSaveFailure = null;
                throw failure;
            }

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
