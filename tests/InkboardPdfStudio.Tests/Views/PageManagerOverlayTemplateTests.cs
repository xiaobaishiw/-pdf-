using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class PageManagerOverlayTemplateTests
{
    public static void Run()
    {
        PageManagerOverlay_ShouldGateOperationsAndShowBusyFeedback();
        PageManagerOverlay_ShouldUseTransactionalEditorOperations();
    }

    private static string ProjectRoot => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..",
        "..",
        "..",
        "..",
        ".."));

    private static void PageManagerOverlay_ShouldGateOperationsAndShowBusyFeedback()
    {
        var path = Path.Combine(
            ProjectRoot,
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "PageManagerOverlay.xaml");
        var document = XDocument.Load(path);
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "DataTrigger").Any(trigger =>
                (string?)trigger.Attribute("Binding") == "{Binding IsPageOperationInProgress}" &&
                (string?)trigger.Attribute("Value") == "True"),
            "The page manager should disable its interactive surface during page operations.");

        TestAssert.True(
            document.Descendants(ns + "ProgressBar").Any(progress =>
                (string?)progress.Attribute("IsIndeterminate") == "True"),
            "The page manager should show busy feedback while PDF and annotation state are updating.");
    }

    private static void PageManagerOverlay_ShouldUseTransactionalEditorOperations()
    {
        var projectRoot = ProjectRoot;
        var overlaySource = File.ReadAllText(Path.Combine(
            projectRoot,
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "PageManagerOverlay.xaml.cs"));
        var editorSource = File.ReadAllText(Path.Combine(
            projectRoot,
            "src",
            "InkboardPdfStudio",
            "ViewModels",
            "EditorViewModel.cs"));

        foreach (var requirement in new[]
        {
            "IsPageOperationInProgress",
            "MovePageTransactionalAsync",
            "CopyPageTransactionalAsync",
            "InsertImagePageTransactionalAsync",
            "DeletePageTransactionalAsync",
            "TryDeleteTempFile(tempPath)",
        })
        {
            TestAssert.True(overlaySource.Contains(requirement, StringComparison.Ordinal),
                $"Page manager operations should stay transactional and cleanup-safe for {requirement}.");
        }

        foreach (var requirement in new[]
        {
            "private async Task ExecutePageTransactionAsync",
            "PdfHandwritingPersistenceService.ChangePages(",
            "change.MoveAnnotations(originalState)",
            "change.MoveRecognition(",
            "await _saveGate.WaitAsync()",
            "IsPageOperationInProgress = true",
        })
        {
            TestAssert.True(editorSource.Contains(requirement, StringComparison.Ordinal),
                $"Page manager workflows should share the editor transaction boundary for {requirement}.");
        }

        TestAssert.True(!overlaySource.Contains("Editor.RemapPageData", StringComparison.Ordinal),
            "Page manager code-behind should not remap annotations outside the editor transaction boundary.");
        TestAssert.True(!overlaySource.Contains("Editor.PageOperationService.DeletePage", StringComparison.Ordinal),
            "Page manager code-behind should not mutate PDF files directly.");
    }
}
