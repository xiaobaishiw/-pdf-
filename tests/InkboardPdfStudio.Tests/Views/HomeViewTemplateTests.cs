using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class HomeViewTemplateTests
{
    public static void Run()
    {
        CompactRecentFilesCard_ShouldBeWrappedByAnOuterBorder();
        CompactRecentFilesCard_ShouldReserveSpaceForItsMargin();
        RecentFilesToggleButtons_ShouldUseFilledInactiveStates();
        RecentFilesToggleButtons_ShouldUseIndependentTemplate();
        CompactRecentFilesCard_ShouldPlaceBadgeInTheTopRightCorner();
        RecentFilesCards_ShouldPassTheirFilePathToTheOpenCommand();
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

        TestAssert.Equal("Border", compactButton.Parent?.Name.LocalName, "The compact recent-file card should be wrapped by an outer border.");
        TestAssert.Equal("{DynamicResource GlassCard}", (string?)compactButton.Parent?.Attribute("Style"), "The outer card shell should reuse the shared GlassCard style.");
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
