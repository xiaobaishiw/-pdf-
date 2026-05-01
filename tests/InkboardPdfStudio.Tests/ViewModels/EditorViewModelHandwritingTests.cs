using System.Windows;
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
        CommentAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        ShapeAnnotations_ShouldStayOnTheirPageAndBeSavedWithTheDocumentState();
        LassoSelection_ShouldSelectAnnotationsInsideTheLoop();
        LassoMove_ShouldMoveSelectedAnnotationsInBaseCoordinates();
        InkAndCommentChanges_ShouldMarkTheDocumentDirtyAndClearAfterSaving();
        TryCloseDocument_ShouldSaveWhenThePromptRequestsIt();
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

        var savedStroke = savedState.Pages[0].Strokes[0];
        TestAssert.True(Math.Abs(20d - savedStroke.Points[0].X) < 0.001);
        TestAssert.True(Math.Abs(30d - savedStroke.Points[0].Y) < 0.001);
        TestAssert.True(Math.Abs(40d - savedStroke.Points[1].X) < 0.001);
        TestAssert.True(Math.Abs(60d - savedStroke.Points[1].Y) < 0.001);
        TestAssert.True(Math.Abs(4d - savedStroke.Thickness) < 0.001);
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
        private readonly bool _shouldSave;

        public StubUnsavedChangesPromptService(bool shouldSave)
        {
            _shouldSave = shouldSave;
        }

        public bool WasCalled { get; private set; }

        public bool ShouldSaveChanges(string documentTitle)
        {
            WasCalled = true;
            return _shouldSave;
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
