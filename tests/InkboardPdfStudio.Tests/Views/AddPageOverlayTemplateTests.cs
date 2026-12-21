using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class AddPageOverlayTemplateTests
{
    public static void Run()
    {
        AddPageOverlay_ShouldExposeBusyFeedbackAndDisableDismissalDuringMutation();
        AddPageOverlay_ShouldUseTransactionalPageInsertion();
    }

    private static string ProjectRoot => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..",
        "..",
        "..",
        "..",
        ".."));

    private static void AddPageOverlay_ShouldExposeBusyFeedbackAndDisableDismissalDuringMutation()
    {
        var path = Path.Combine(
            ProjectRoot,
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "AddPageOverlay.xaml");
        var document = XDocument.Load(path);
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button => (string?)button.Attribute(xNs + "Name") == "CloseButton"),
            "The add-page overlay close button should be addressable so it can be disabled during insertion.");

        TestAssert.True(
            document.Descendants(ns + "StackPanel").Any(panel => (string?)panel.Attribute(xNs + "Name") == "OperationProgress") &&
            document.Descendants(ns + "ProgressBar").Any(progress => (string?)progress.Attribute("IsIndeterminate") == "True"),
            "The add-page overlay should show explicit busy feedback while PDF and annotation state are being updated.");
    }

    private static void AddPageOverlay_ShouldUseTransactionalPageInsertion()
    {
        var path = Path.Combine(
            ProjectRoot,
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "AddPageOverlay.xaml.cs");
        var source = File.ReadAllText(path);
        TestAssert.True(!source.Contains("editor.RemapPageData") && !source.Contains("editor.PageOperationService.")
            && !source.Contains("File.Copy("), "The overlay must never rewrite the original or shift live annotations.");

        foreach (var requirement in new[]
        {
            "private bool _isBusy",
            "public bool IsOperationInProgress => _isBusy",
            "SetBusyState(true)",
            "InsertImagePageTransactionalAsync(",
            "InsertLinedPageTransactionalAsync(",
            "CopyPageTransactionalAsync(",
            "InsertBlankPageTransactionalAsync(",
            "await insert()",
            "editor.CloseAllPopups()",
            "SetBusyState(false)",
        })
        {
            TestAssert.True(source.Contains(requirement, StringComparison.Ordinal),
                $"Add-page insertion should keep transactional behavior for {requirement}.");
        }
    }
}
