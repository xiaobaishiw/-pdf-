namespace InkboardPdfStudio.Tests;

internal static class Program
{
    public static int Main()
    {
        var tests = new Action[]
        {
            Editor.Core.ToolbarDockMathTests.Run,
            Infrastructure.WindowPlacementCalculatorTests.Run,
            Editor.Core.ViewportStateTests.Run,
            Editor.Ink.StrokeSamplerTests.Run,
            Editor.Ink.StrokePredictionTests.Run,
            Editor.Ink.HandwritingDocumentStateTests.Run,
            Editor.Ink.InkLassoSelectionTests.Run,
            Services.Documents.PdfDocumentServiceTests.Run,
            Services.Documents.PdfDocumentCreationServiceTests.Run,
            Services.Documents.CommercialPdfEngineSmokeTests.Run,
            Services.Documents.PdfThumbnailServiceTests.Run,
            Services.Documents.PdfPageImageServiceTests.Run,
            Services.Documents.PdfTextSelectionServiceTests.Run,
            Services.Documents.WindowsOfflineOcrServiceTests.Run,
            Services.Documents.PdfHandwritingPersistenceServiceTests.Run,
            Services.Documents.WhiteMarginTests.Run,
            Services.Documents.RecentDocumentsServiceTests.Run,
            Services.OpenAI.OpenAiSettingsTests.Run,
            Services.OpenAI.OpenAiResponsesClientTests.Run,
            Converters.StringToVisibilityConverterTests.Run,
            ViewModels.EditorViewModelTests.Run,
            ViewModels.EditorViewModelHandwritingTests.Run,
            ViewModels.HomeViewModelTests.Run,
            Views.HomeViewTemplateTests.Run,
            Views.FolderDialogTemplateTests.Run,
            Views.CardColorDialogTemplateTests.Run,
            Views.EditorLayoutTemplateTests.Run,
            Views.AddPageOverlayTemplateTests.Run,
            Views.PageManagerOverlayTemplateTests.Run,
            Views.PdfWorkspaceTemplateTests.Run,
            Views.HandwritingLayerTemplateTests.Run,
            Views.WhiteboardWorkspaceTemplateTests.Run,
            Views.EditorRibbonIconAssetTests.Run,
            Views.FloatingToolbarTemplateTests.Run,
            Views.FullscreenToolbarTriggerTemplateTests.Run,
            Views.RibbonToolbarTemplateTests.Run,
            ViewModels.MainWindowViewModelTests.Run,
            ViewModels.MainWindowViewModelTabTests.Run,
            Views.MainWindowTemplateTests.Run,
            Services.Documents.DocumentSessionStoreTests.Run,
            Services.Documents.WhiteboardDocumentServiceTests.Run,
            Services.Documents.WhiteboardResourceSafetyTests.Run,
            Services.Documents.DocumentLibraryServiceTests.Run,
            Infrastructure.AtomicFileWriterTests.Run,
            Infrastructure.AsyncRelayCommandTests.Run,
        };

        var failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.DeclaringType?.Name}.{test.Method.Name}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"FAIL {test.Method.DeclaringType?.Name}.{test.Method.Name}");
                Console.WriteLine(ex);
            }
        }

        Console.WriteLine(failures == 0 ? "ALL TESTS PASSED" : $"FAILED: {failures}");
        return failures == 0 ? 0 : 1;
    }
}
