using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class HomeViewTemplateTests
{
    public static void Run()
    {
        HomeTitle_ShouldBe首页AndSubtitleRemoved();
        RecentFiles_ShouldUseFloatingWindowEntry();
        RecentFiles_ShouldExposeListAndCardModes();
        Library_ShouldExposeCardAndDetailModes();
        Library_ShouldExposeNestedFolderNavigation();
        FolderCards_ShouldExposeManagementActions();
    }

    private static void HomeTitle_ShouldBe首页AndSubtitleRemoved()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "首页"), "The home header should be 首页.");
        var title = document.Descendants(ns + "TextBlock").Single(text => (string?)text.Attribute("Text") == "首页");
        var titleStack = title.Parent;
        TestAssert.True(titleStack is not null && !titleStack.Elements(ns + "TextBlock").Any(text => !ReferenceEquals(text, title)), "The small subtitle beside 首页 should be removed.");
    }

    private static void RecentFiles_ShouldUseFloatingWindowEntry()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "OpenRecentFilesButton_Click"),
            "Recent files should open in a dedicated floating window.");
        TestAssert.True(
            !document.Descendants(ns + "Grid").Any(grid => (string?)grid.Attribute("Panel.ZIndex") == "100"),
            "The home view should not keep a duplicate in-window recent-files overlay.");
        TestAssert.True(
            !document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding OpenRecentFilesCommand}"),
            "Recent files should not retain a competing view-model dialog entry point.");
    }

    private static void RecentFiles_ShouldUseOneButtonAndOverlay()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding OpenRecentFilesCommand}"), "Recent files should have one entry button.");
        TestAssert.True(document.Descendants(ns + "Grid").Any(grid => (string?)grid.Attribute("Panel.ZIndex") == "100"), "Recent files should render as an in-window overlay.");
        TestAssert.True(document.Descendants(ns + "Grid").Any(grid => (string?)grid.Attribute("Grid.RowSpan") == "2" && (string?)grid.Attribute("Panel.ZIndex") == "100"), "Recent files overlay should cover the whole HomeView instead of consuming a single row.");
        TestAssert.True(document.Descendants(ns + "Grid").Any(grid => (string?)grid.Attribute("Visibility") == "{Binding IsRecentFilesDialogOpen, Converter={StaticResource BooleanToVisibilityConverter}}"), "Recent files overlay should follow the HomeViewModel visibility state.");
        TestAssert.True(!document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "OpenRecentFilesButton_Click"), "Recent files should not open a separate window.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding ShowRecentListViewCommand}"), "The in-window recent overlay should expose list mode.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding ShowRecentCardViewCommand}"), "The in-window recent overlay should expose card mode.");
        var recentModeButtons = document.Descendants(ns + "Button")
            .Where(button => (string?)button.Attribute("Command") is "{Binding ShowRecentCardViewCommand}" or "{Binding ShowRecentListViewCommand}")
            .ToArray();
        TestAssert.Equal("{Binding ShowRecentCardViewCommand}", (string?)recentModeButtons.FirstOrDefault()?.Attribute("Command"), "Recent mode buttons should present card mode first.");
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "名称"), "Recent detail mode should use the same name header as the library detail mode.");
        TestAssert.True(document.Descendants(ns + "ColumnDefinition").Any(column => (string?)column.Attribute("SharedSizeGroup") == "RecentDetailName"), "Recent detail rows should use shared named columns.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Style") == "{StaticResource HomeDetailRowButton}"), "Recent detail rows should use the same row style as the library detail mode.");
    }

    private static void RecentFiles_ShouldExposeListAndCardModes()
    {
        var document = LoadRecentFilesWindowDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "ListModeButton_Click"), "Recent files should expose a list mode switch.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "CardModeButton_Click"), "Recent files should expose a card mode switch.");
        var legacyModeButtons = document.Descendants(ns + "Button")
            .Where(button => (string?)button.Attribute("Click") is "CardModeButton_Click" or "ListModeButton_Click")
            .ToArray();
        TestAssert.Equal("CardModeButton_Click", (string?)legacyModeButtons.FirstOrDefault()?.Attribute("Click"), "The legacy recent window template should also present card mode first.");
        TestAssert.True(document.Descendants(ns + "WrapPanel").Any(), "Recent files should provide a wrapped card layout.");
        TestAssert.True(document.Descendants(ns + "WrapPanel").Any(panel => (string?)panel.Attribute("ItemWidth") == "280" && (string?)panel.Attribute("ItemHeight") == "208"), "Recent cards should use a fixed grid cell with deliberate spacing.");
        var recentCardStyle = document.Descendants(ns + "Style").Single(style => (string?)style.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key") == "RecentFileCardButton");
        TestAssert.True(recentCardStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Width" && (string?)setter.Attribute("Value") == "264"), "Recent cards should have a stable width for clean columns.");
        TestAssert.True(recentCardStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Height" && (string?)setter.Attribute("Value") == "192"), "Recent cards should have a stable height so metadata does not stack.");
        TestAssert.True(document.Descendants(ns + "ColumnDefinition").Count(column => (string?)column.Attribute("Width") == "150") >= 2, "Recent list rows should align the recent-opened time column.");
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "软件内部路径"), "Recent list should expose the internal software path.");

        var sharedGroups = document.Descendants(ns + "ColumnDefinition")
            .Select(column => (string?)column.Attribute("SharedSizeGroup"))
            .Where(group => group is not null)
            .ToHashSet(StringComparer.Ordinal);
        TestAssert.True(sharedGroups.Contains("RecentFileName") && sharedGroups.Contains("RecentFileType") && sharedGroups.Contains("RecentFileOpened"), "The list header and rows should share named column groups so their details stay aligned.");
    }

    private static void Library_ShouldExposeCardAndDetailModes()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding ShowLibraryCardViewCommand}"), "The library should expose a card mode command.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding ShowLibraryDetailViewCommand}"), "The library should expose a detail mode command.");
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "路径"), "The detail mode should show file paths.");
        TestAssert.True(document.Descendants(ns + "Style").Any(style => (string?)style.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key") == "HomeLibraryCardModeButton"), "The library mode switch should use a dedicated capsule style.");
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("ToolTip") == "{Binding FilePath}"), "Library paths should expose the full path on hover.");
        foreach (var binding in new[] { "{Binding Title}", "{Binding Badge}", "{Binding OpenedLabel}" })
        {
            TestAssert.True(document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == binding && (string?)text.Attribute("ToolTip") == binding), $"Library text {binding} should show its full value on hover.");
        }
    }

    private static void Library_ShouldExposeNestedFolderNavigation()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.True(document.Descendants(ns + "ItemsControl").Any(items => (string?)items.Attribute("ItemsSource") == "{Binding Folders}"), "The home page should render folder cards.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding DataContext.EnterFolderCommand, RelativeSource={RelativeSource AncestorType=UserControl}}"), "Folder cards should navigate into nested folders.");
    }

    private static void FolderCards_ShouldExposeManagementActions()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var menuClicks = document.Descendants(ns + "MenuItem")
            .Select(item => (string?)item.Attribute("Click"))
            .Where(click => click is not null)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var click in new[] { "CreateChildFolderMenuItem_Click", "RenameFolderMenuItem_Click", "FolderCardColorMenuItem_Click", "MoveFolderMenuItem_Click", "RevealFolderMenuItem_Click", "DeleteFolderMenuItem_Click" })
        {
            TestAssert.True(menuClicks.Contains(click), $"Folder cards should expose the {click} action.");
        }

        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "NewFolderButton_Click"), "New folders should use the named-folder dialog.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding GoBackCommand}"), "The library should provide a compact back navigation action.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Command") == "{Binding GoForwardCommand}"), "The library should provide a compact forward navigation action.");

        foreach (var click in new[] { "OpenDocumentMenuItem_Click", "DocumentCardColorMenuItem_Click", "RenameDocumentMenuItem_Click", "MoveDocumentMenuItem_Click", "RevealDocumentMenuItem_Click", "DeleteDocumentMenuItem_Click" })
        {
            TestAssert.True(menuClicks.Contains(click), $"Document cards should expose the {click} action.");
        }
    }

    private static XDocument LoadHomeViewDocument()
    {
        var homeViewPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "HomeView.xaml"));

        return XDocument.Load(homeViewPath);
    }

    private static XDocument LoadRecentFilesWindowDocument()
    {
        var windowPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "RecentFilesWindow.xaml"));

        return XDocument.Load(windowPath);
    }

    private static void CompactRecentFilesCard_ShouldBeWrappedByAnOuterBorder()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var compactCardStyle = document
            .Descendants(ns + "Style")
            .Single(element => (string?)element.Attribute(xNs + "Key") == "RecentFileCompactCardButtonStyle");

        var compactButton = document
            .Descendants(ns + "Button")
            .Single(element => (string?)element.Attribute("Style") == "{StaticResource RecentFileCompactCardButtonStyle}");

        var outerCard = compactButton
            .Ancestors(ns + "Border")
            .FirstOrDefault(border => (string?)border.Attribute("Style") == "{DynamicResource GlassCard}");
        TestAssert.True(outerCard is not null, "The compact recent-file card should be wrapped by the shared GlassCard shell.");
        TestAssert.True(
            !compactCardStyle.Descendants().Any(element => (string?)element.Attribute(xNs + "Name") == "HoverChrome"),
            "The compact card hover state should darken the existing surface instead of adding a covering overlay.");
    }

    private static void CompactRecentFilesCard_ShouldReserveSpaceForItsMargin()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var compactItemsPanel = document
            .Descendants(ns + "WrapPanel")
            .Single(element => (string?)element.Attribute("ItemWidth") is "294");

        TestAssert.Equal("134", (string?)compactItemsPanel.Attribute("ItemHeight"), "The compact card panel must reserve the card's bottom margin so the border is not clipped.");
    }

    private static void RecentFilesToggleButtons_ShouldUseFilledInactiveStates()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var compactToggleStyle = document
            .Descendants(ns + "Style")
            .Single(element => (string?)element.Attribute(xNs + "Key") == "RecentFilesCompactToggleButtonStyle");
        var detailedToggleStyle = document
            .Descendants(ns + "Style")
            .Single(element => (string?)element.Attribute(xNs + "Key") == "RecentFilesDetailedToggleButtonStyle");

        TestAssert.True(
            compactToggleStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Background" && (string?)setter.Attribute("Value") == "{DynamicResource AppSoftSurfaceBrush}"),
            "The compact toggle's inactive state should keep a visible filled background instead of collapsing into a white card.");

        TestAssert.True(
            detailedToggleStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Background" && (string?)setter.Attribute("Value") == "{DynamicResource AppSoftSurfaceBrush}"),
            "The detailed toggle's inactive state should keep a visible filled background instead of collapsing into a white card.");

        TestAssert.True(
            compactToggleStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Background" && (string?)setter.Attribute("Value") == "{DynamicResource AppInkBrush}"),
            "The compact toggle should still show a dark selected state.");

        TestAssert.True(
            detailedToggleStyle.Descendants(ns + "Setter").Any(setter => (string?)setter.Attribute("Property") == "Background" && (string?)setter.Attribute("Value") == "{DynamicResource AppInkBrush}"),
            "The detailed toggle should still show a dark selected state.");
    }

    private static void RecentFilesToggleButtons_ShouldUseIndependentTemplate()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var toggleBaseStyle = document
            .Descendants(ns + "Style")
            .Single(element => (string?)element.Attribute(xNs + "Key") == "RecentFilesToggleButtonBaseStyle");

        TestAssert.True(
            toggleBaseStyle.Attribute("BasedOn") is null,
            "The recent-file toggle buttons need their own template so they do not inherit the pill-button hover overlay.");

        TestAssert.True(
            !toggleBaseStyle.Descendants(ns + "Trigger").Any(),
            "The recent-file toggle base template should not introduce mouse-over or pressed overlays.");
    }

    private static void CompactRecentFilesCard_ShouldPlaceBadgeInTheTopRightCorner()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var compactCardTemplate = document
            .Descendants(ns + "DataTemplate")
            .Single(template => template.Descendants(ns + "Button")
                .Any(button => (string?)button.Attribute("Style") == "{StaticResource RecentFileCompactCardButtonStyle}"));

        var titleText = compactCardTemplate
            .Descendants(ns + "TextBlock")
            .Single(text => (string?)text.Attribute("TextTrimming") == "CharacterEllipsis");

        TestAssert.Equal("{Binding Title}", (string?)titleText.Attribute("Text"), "The compact card title must remain data-bound.");

        var badgeBorder = compactCardTemplate
            .Descendants(ns + "Border")
            .Single(border => (string?)border.Attribute("Grid.Column") == "1");

        TestAssert.Equal("Right", (string?)badgeBorder.Attribute("HorizontalAlignment"), "The PDF badge should stay pinned to the top-right corner.");
        TestAssert.Equal("Top", (string?)badgeBorder.Attribute("VerticalAlignment"), "The PDF badge should stay pinned to the top-right corner.");
        TestAssert.Equal("{DynamicResource AppSoftBlueBrush}", (string?)badgeBorder.Attribute("Background"), "The PDF badge needs its own colored pill background.");
    }

    private static void RecentFilesCards_ShouldPassTheirFilePathToTheOpenCommand()
    {
        var document = LoadHomeViewDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                (string?)button.Attribute("Command") == "{Binding DataContext.OpenEditorCommand, RelativeSource={RelativeSource AncestorType=Window}}" &&
                (string?)button.Attribute("CommandParameter") == "{Binding FilePath}"),
            "The recent-file buttons should hand the clicked file path to the open command so the shell can reuse the correct tab.");
    }
}
