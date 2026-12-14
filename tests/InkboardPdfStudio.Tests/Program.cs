using System.IO;

namespace InkboardPdfStudio.Tests;

internal static class Program
{
    // WPF Window 构造要求 STA 线程；窗口冒烟测试（如 MoveFolderDialog）依赖此标记。
    [STAThread]
    public static int Main()
    {
        // Keep the suite away from the real user profile: editor view models persist tool
        // settings as soon as anything changes.
        Environment.SetEnvironmentVariable(
            "INKBOARD_TOOL_SETTINGS_PATH",
            Path.Combine(Path.GetTempPath(), "inkboard-pdf-studio-tests", "tool-settings.json"));

        var tests = new Action[]
        {
            Editor.Core.ToolbarDockMathTests.Run,
            Infrastructure.WindowPlacementCalculatorTests.Run,
            Infrastructure.CommentPanelPlacementTests.Run,
            Editor.Core.ViewportStateTests.Run,
            Editor.Ink.StrokeSamplerTests.Run,
            Editor.Ink.HoldToShapeGestureControllerTests.Run,
            Editor.Ink.HoldToShapeRecognizerTests.Run,
            Editor.Ink.HoldToShapeIntegrationTests.Run,
            Editor.Ink.HandwritingDocumentStateTests.Run,
            Editor.Ink.InkLassoSelectionTests.Run,
            Editor.Ink.InkStrokeHitTestingTests.Run,
            Editor.Ink.InkPressureSmoothingTests.Run,
            Services.Documents.PdfDocumentServiceTests.Run,
            Services.Documents.PdfDocumentCreationServiceTests.Run,
            Services.Documents.CommercialPdfEngineSmokeTests.Run,
            Services.Documents.PdfThumbnailServiceTests.Run,
            Services.Documents.PdfPageImageServiceTests.Run,
            Services.Documents.PdfTextSelectionServiceTests.Run,
            Services.Documents.WindowsOfflineOcrServiceTests.Run,
            Services.Documents.PdfHandwritingPersistenceServiceTests.Run,
            Services.Documents.ImageDecodeServiceTests.Run,
            Services.Documents.ContentClipboardTests.Run,
            Services.Documents.WhiteMarginTests.Run,
            Services.Documents.RecentDocumentsServiceTests.Run,
            Services.Input.PenInputDiagnosticsTests.Run,
            Services.Input.PenGestureRecognizerTests.Run,
            Services.Input.PenGestureShortcutTests.Run,
            Services.Input.PenButtonInputServiceTests.Run,
            Services.Input.PenButtonActionDispatcherTests.Run,
            Services.Input.PenButtonActionSessionTests.Run,
            Services.Input.PenButtonEventGateTests.Run,
            Services.Input.PenButtonActionRegistryTests.Run,
            Services.Input.PenButtonMappingTests.Run,
            Services.Input.PenButtonBindingIdentityTests.Run,
            Services.OpenAI.OpenAiSettingsTests.Run,
            Services.OpenAI.OpenAiResponsesClientTests.Run,
            Converters.StringToVisibilityConverterTests.Run,
            ViewModels.EditorViewModelTests.Run,
            ViewModels.EditorViewModelHandwritingTests.Run,
            ViewModels.InkColorPolicyTests.Run,
            ViewModels.CommentAnnotationViewModelTests.Run,
            ViewModels.AnnotationBaseBoundsNotificationTests.Run,
            ViewModels.ImageInsertionPlacementTests.Run,
            ViewModels.HomeViewModelTests.Run,
            Views.HomeViewTemplateTests.Run,
            Views.FolderDialogTemplateTests.Run,
            Views.CardColorDialogTemplateTests.Run,
            Views.EditorLayoutTemplateTests.Run,
            Views.EditorChromeTests.Run,
            Views.PenSettingsOverlayTests.Run,
            Views.AddPageOverlayTemplateTests.Run,
            Views.PageManagerOverlayTemplateTests.Run,
            Views.PdfWorkspaceTemplateTests.Run,
            Views.ContinuousZoomLayoutTests.Run,
            Views.HandwritingLayerTemplateTests.Run,
            Views.PenTipTrackingTests.Run,
            Views.SelectionResizeHitTestingTests.Run,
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
            Infrastructure.ThemePreferencesStoreTests.Run,
            Infrastructure.BoundedStackTests.Run,
            Infrastructure.ExternalFileActivationTests.Run,
            Infrastructure.ThemeDisplayColorTests.Run,
            Views.MoveFolderDialogSmokeTests.Run,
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
