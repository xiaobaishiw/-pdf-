using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class MainWindowTemplateTests
{
    public static void Run()
    {
        MainWindow_ShouldHostTheDocumentTabStrip();
        MainWindow_ShouldKeepTheCurrentViewHost();
        MainWindow_ShouldExposeTheCoreKeyboardShortcuts();
    }

    private static XDocument LoadMainWindowDocument()
    {
        var mainWindowPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "MainWindow.xaml"));

        return XDocument.Load(mainWindowPath);
    }

    private static void MainWindow_ShouldHostTheDocumentTabStrip()
    {
        var document = LoadMainWindowDocument();

        TestAssert.True(
            document.Descendants().Any(element => element.Name.LocalName == "DocumentTabStrip"),
            "The main window should show a dedicated tab strip above the active view.");
    }

    private static void MainWindow_ShouldKeepTheCurrentViewHost()
    {
        var document = LoadMainWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "ContentControl").Any(element => (string?)element.Attribute("Content") == "{Binding CurrentViewModel}"),
            "The main window should still route the active home or editor view through CurrentViewModel.");
    }

    private static void MainWindow_ShouldExposeTheCoreKeyboardShortcuts()
    {
        var document = LoadMainWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        bool HasBinding(string key, string modifiers, string commandToken, string? parameter = null)
            => document.Descendants(ns + "KeyBinding").Any(binding =>
                (string?)binding.Attribute("Key") == key &&
                (((string?)binding.Attribute("Modifiers") ?? string.Empty).Replace(" ", string.Empty)) == modifiers.Replace(" ", string.Empty) &&
                ((string?)binding.Attribute("Command") ?? string.Empty).Contains(commandToken, StringComparison.Ordinal) &&
                (parameter is null || (string?)binding.Attribute("CommandParameter") == parameter));

        TestAssert.True(HasBinding("O", "Ctrl", "OpenPdfCommand"), "Ctrl+O should open a PDF.");
        TestAssert.True(HasBinding("W", "Ctrl", "BackToHomeCommand"), "Ctrl+W should close the active tab.");
        TestAssert.True(HasBinding("Tab", "Ctrl", "NextTabCommand"), "Ctrl+Tab should move to the next tab.");
        TestAssert.True(HasBinding("Tab", "Control+Shift", "PreviousTabCommand"), "Ctrl+Shift+Tab should move to the previous tab.");
        TestAssert.True(HasBinding("S", "Ctrl", "SaveDocumentCommand"), "Ctrl+S should save the current document.");
        TestAssert.True(HasBinding("M", "Control+Shift", "MergeDocumentCommand"), "Ctrl+Shift+M should merge the current document.");
        TestAssert.True(HasBinding("Z", "Ctrl", "Undo"), "Ctrl+Z should undo the last edit.");
        TestAssert.True(HasBinding("Y", "Ctrl", "Redo"), "Ctrl+Y should redo the last edit.");
        TestAssert.True(HasBinding("Z", "Control+Shift", "Redo"), "Ctrl+Shift+Z should also redo the last edit.");
        TestAssert.True(HasBinding("PageUp", "Ctrl", "PreviousPageCommand"), "Ctrl+PageUp should go to the previous page.");
        TestAssert.True(HasBinding("PageDown", "Ctrl", "NextPageCommand"), "Ctrl+PageDown should go to the next page.");
        TestAssert.True(HasBinding("Add", "Ctrl", "ZoomInCommand") || HasBinding("OemPlus", "Ctrl", "ZoomInCommand"), "Ctrl+plus should zoom in.");
        TestAssert.True(HasBinding("Subtract", "Ctrl", "ZoomOutCommand") || HasBinding("OemMinus", "Ctrl", "ZoomOutCommand"), "Ctrl+minus should zoom out.");
        TestAssert.True(HasBinding("D0", "Ctrl", "ResetZoomCommand"), "Ctrl+0 should reset zoom.");
        TestAssert.True(HasBinding("F11", string.Empty, "ToggleFullscreenCommand"), "F11 should toggle fullscreen focus mode.");
        TestAssert.True(HasBinding("Escape", string.Empty, "EscapeCommand"), "Esc should close overlays or exit fullscreen.");
        TestAssert.True(HasBinding("F9", string.Empty, "ToggleThumbnailSidebarCommand"), "F9 should toggle the thumbnail sidebar.");
        TestAssert.True(HasBinding("OemComma", "Ctrl", "OpenSettingsCommand"), "Ctrl+, should open the settings popover.");
        TestAssert.True(HasBinding("T", "Control+Alt", "ToggleToolbarOrientationCommand"), "Ctrl+Alt+T should switch the floating toolbar orientation.");
        TestAssert.True(HasBinding("R", "Control+Alt", "ToggleRecognitionModeCommand"), "Ctrl+Alt+R should toggle recognition mode.");
    }
}
