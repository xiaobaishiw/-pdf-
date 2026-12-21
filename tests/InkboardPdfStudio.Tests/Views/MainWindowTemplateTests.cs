using System.IO;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class MainWindowTemplateTests
{
    public static void Run()
    {
        MainWindow_ShouldHostTheDocumentTabStrip();
        MainWindow_ShouldKeepTheCurrentViewHost();
        MainWindow_ShouldAnimateViewTransitions();
        MainWindow_ShouldKeepTheThemeToggleOutOfTheTabStrip();
        MainWindow_ShouldExposeTheCoreKeyboardShortcuts();
        SaveShortcut_ShouldResolveTheShellCommand();
        MainWindow_ShouldRouteFallbackShortcutsThroughTheActiveEditor();
        MainWindow_ShouldKeepToolShortcutsInTheEditorLayer();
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

        var tabStripPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "Controls",
            "DocumentTabStrip.xaml"));
        var tabStrip = XDocument.Load(tabStripPath);
        var ns = tabStrip.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(
            tabStrip.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("Command") == "{Binding NewDocumentCommand}"),
            "The tab-strip add button should create a document instead of only opening a PDF.");
    }

    private static void MainWindow_ShouldKeepTheCurrentViewHost()
    {
        var document = LoadMainWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "ContentControl").Any(element =>
                ((string?)element.Attribute("Content") ?? string.Empty).Contains("CurrentViewModel", StringComparison.Ordinal)),
            "The main window should still route the active home or editor view through CurrentViewModel.");
        TestAssert.True(!document.Descendants().Any(e => e.Name.LocalName == "SaveStatusToast"),
            "Save feedback belongs inside the editor workspace, away from the ribbon.");
    }

    private static void MainWindow_ShouldKeepTheThemeToggleOutOfTheTabStrip()
    {
        var document = LoadMainWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var tabStrip = document.Descendants()
            .Single(element => element.Name.LocalName == "DocumentTabStrip");
        TestAssert.Equal(
            "0",
            (string?)tabStrip.Attribute("Grid.Column") ?? string.Empty,
            "The tab strip should own its own column so the theme toggle can no longer cover it.");

        var themeButton = document.Descendants(ns + "Button")
            .Single(button => (string?)button.Attribute("AutomationProperties.Name") == "切换界面主题");

        TestAssert.True(
            (string?)themeButton.Attribute("Grid.Row") is null,
            "The theme toggle should be nested inside the tab-bar grid instead of floating above row 0.");

        var themeHost = themeButton.Parent;
        TestAssert.Equal(
            "1",
            (string?)themeHost?.Attribute("Grid.Column") ?? string.Empty,
            "The theme toggle should sit in its own column beside the tab strip.");

        TestAssert.True(
            themeHost?.Elements(ns + "Border").Any(border =>
                ((string?)border.Attribute("Background") ?? string.Empty).Contains("AppChromeBrush", StringComparison.Ordinal)) == true,
            "The theme toggle column should continue the chrome bar so the tab strip keeps a seamless underline.");

        TestAssert.True(
            !themeButton.Descendants(ns + "TextBlock").Any(text =>
                ((string?)text.Attribute("Text") ?? string.Empty).Contains("ThemeModeLabel", StringComparison.Ordinal)),
            "The theme toggle should stay icon-only so it stops blocking the tab strip; the mode name lives in the tooltip.");

        var width = (string?)themeButton.Attribute("Width") ?? string.Empty;
        TestAssert.True(
            double.TryParse(width, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWidth) && parsedWidth <= 48,
            "The theme toggle should be a compact icon button.");
    }

    private static void MainWindow_ShouldAnimateViewTransitions()
    {
        var document = LoadMainWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var viewHost = document.Descendants(ns + "ContentControl")
            .Single(element => ((string?)element.Attribute("Content") ?? string.Empty).Contains("CurrentViewModel", StringComparison.Ordinal));

        TestAssert.True(
            ((string?)viewHost.Attribute("Content") ?? string.Empty).Contains("NotifyOnTargetUpdated=True", StringComparison.Ordinal),
            "The view host should notify the motion system when its content changes.");
        TestAssert.Equal(
            "True",
            viewHost.Attributes().Single(attribute => attribute.Name.LocalName.EndsWith("AnimateContentChanges", StringComparison.Ordinal)).Value,
            "The view host should animate page transitions.");

        var appSourcePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "App.xaml.cs"));
        var motionSourcePath = Path.Combine(Path.GetDirectoryName(appSourcePath)!, "Infrastructure", "UiMotion.cs");
        var appSource = File.ReadAllText(appSourcePath);
        var motionSource = File.ReadAllText(motionSourcePath);

        TestAssert.True(appSource.Contains("UiMotion.Initialize()", StringComparison.Ordinal), "The application should initialize shared UI motion at startup.");
        TestAssert.True(
            motionSource.Contains("typeof(ButtonBase)", StringComparison.Ordinal) &&
            motionSource.Contains("SystemParameters.ClientAreaAnimation", StringComparison.Ordinal),
            "Shared control motion should cover button interactions while respecting system animation preferences.");
    }

    private static void SaveShortcut_ShouldResolveTheShellCommand()
    {
        // KeyBinding is a Freezable. A binding against Self.DataContext looks valid in the
        // markup but cannot resolve the command inherited from its host.
        var node = LoadMainWindowDocument().Descendants().Single(e =>
            e.Name.LocalName == "KeyBinding" && (string?)e.Attribute("Key") == "S" && (string?)e.Attribute("Modifiers") == "Ctrl");
        var shortcut = (KeyBinding)XamlReader.Parse(node.ToString());
        var host = new Grid { DataContext = new { SaveActiveDocumentCommand = ApplicationCommands.Save } };
        host.InputBindings.Add(shortcut);
        BindingOperations.GetBindingExpression(shortcut, InputBinding.CommandProperty)?.UpdateTarget();
        TestAssert.Same(ApplicationCommands.Save, shortcut.Command);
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

        TestAssert.True(HasBinding("O", "Ctrl", "OpenDocumentCommand"), "Ctrl+O should open any supported document.");
        TestAssert.True(HasBinding("N", "Ctrl", "NewDocumentCommand"), "Ctrl+N should create a new document.");
        TestAssert.True(HasBinding("W", "Ctrl", "BackToHomeCommand"), "Ctrl+W should close the active tab.");
        TestAssert.True(HasBinding("Tab", "Ctrl", "NextTabCommand"), "Ctrl+Tab should move to the next tab.");
        TestAssert.True(HasBinding("Tab", "Control+Shift", "PreviousTabCommand"), "Ctrl+Shift+Tab should move to the previous tab.");
        TestAssert.True(HasBinding("S", "Ctrl", "SaveActiveDocumentCommand"), "Ctrl+S should save the active document.");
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
        TestAssert.True(HasBinding("C", "Alt", "OpenCommentSettingsCommand"), "Alt+C should open the comment settings popover.");
        TestAssert.True(HasBinding("T", "Control+Alt", "ToggleToolbarOrientationCommand"), "Ctrl+Alt+T should switch the floating toolbar orientation.");
        TestAssert.True(HasBinding("R", "Control+Alt", "ToggleRecognitionModeCommand"), "Ctrl+Alt+R should toggle recognition mode.");
        TestAssert.True(HasBinding("L", "Control+Shift", "CycleThemeModeCommand"), "Ctrl+Shift+L should cycle the application theme mode.");
    }

    public static void MainWindow_ShouldRouteFallbackShortcutsThroughTheActiveEditor()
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
            "MainWindow.xaml.cs"));
        var source = File.ReadAllText(path);

        foreach (var member in new[]
        {
            "PreviewKeyDown += MainWindow_PreviewKeyDown",
            "TrySelectToolShortcutFromHost",
            "TryHandleSpaceShortcut",
            "DeleteActiveSelection",
            "NudgeActiveSelection",
            "ScaleActiveSelection",
            "UndoActive",
            "RedoActive",
            "viewModel.CanPasteImage()",
        })
        {
            TestAssert.True(source.Contains(member, StringComparison.Ordinal),
                $"MainWindow should keep a reliable fallback route for {member}.");
        }
    }

    private static void MainWindow_ShouldKeepToolShortcutsInTheEditorLayer()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs"));
        var source = File.ReadAllText(path);

        foreach (var shortcut in new[] { "Key.P", "Key.H", "Key.E", "Key.V", "Key.L", "Key.S", "Key.C", "Key.Space" })
        {
            TestAssert.True(source.Contains(shortcut, StringComparison.Ordinal),
                $"The editor should expose the {shortcut} tool shortcut.");
        }

        TestAssert.True(source.Contains("Keyboard.Modifiers == ModifierKeys.None", StringComparison.Ordinal),
            "Tool shortcuts should not steal modified text and document shortcuts.");
    }
}
