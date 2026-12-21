using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class FloatingToolbarTemplateTests
{
    public static void Run()
    {
        FloatingToolbar_ShouldUseASmallerChrome();
        FloatingToolbar_ShouldUseSmallerToolButtons();
        FloatingToolbar_ShouldKeepSettingsPopupTighter();
        FloatingToolbar_ShouldPassEntryToolColorIntoGlyph();
        FloatingToolbar_ShouldNotStretchAcrossItsHost();
        FloatingToolbar_ShouldAnchorSettingsPopupToPenHoverPoint();
    }

    private static void FloatingToolbar_ShouldAnchorSettingsPopupToPenHoverPoint()
    {
        var toolbarSource = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "FloatingToolbar.xaml.cs")));
        var layoutSource = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "EditorLayout.xaml")));
        var xaml = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "FloatingToolbar.xaml")));

        TestAssert.True(
            toolbarSource.Contains("PlacementMode.Custom", StringComparison.Ordinal) &&
            toolbarSource.Contains("SettingsPopup.CustomPopupPlacementCallback", StringComparison.Ordinal) &&
            toolbarSource.Contains("PlaceAtTip(local, size, target)", StringComparison.Ordinal) &&
            toolbarSource.Contains("PointFromScreen(anchor)", StringComparison.Ordinal),
            "The settings popup should use the screen tip and custom edge-aware placement.");
        TestAssert.Equal(new System.Windows.Point(38,28),
            InkboardPdfStudio.Views.Controls.FloatingToolbar.PlaceAtTip(new(162,120),new(112,80),new(200,140)));

        TestAssert.True(
            !xaml.Contains("PlacementTarget=\"{Binding ElementName=Chrome}\"", StringComparison.Ordinal),
            "Popup placement target must be managed in code so the hover anchor can override the dock position.");

        TestAssert.True(
            layoutSource.Contains("InputAnchorPoint=", StringComparison.Ordinal) &&
            layoutSource.Contains("HasInputAnchor=", StringComparison.Ordinal),
            "The editor layout should bind the settings popup anchor from the editor view model.");
    }

    private static void FloatingToolbar_ShouldPassEntryToolColorIntoGlyph()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "FloatingToolbar.xaml"));
        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("ToolIconBrush=\"{Binding ToolIconBrush}\"", StringComparison.Ordinal),
            "The floating toolbar should pass each pen or highlighter entry color into the glyph fill.");
    }

    private static XDocument LoadFloatingToolbarDocument()
    {
        var toolbarPath = Path.GetFullPath(Path.Combine(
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
            "FloatingToolbar.xaml"));

        return XDocument.Load(toolbarPath);
    }

    private static XDocument LoadControlStylesDocument()
    {
        var stylesPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Themes",
            "ControlStyles.xaml"));

        return XDocument.Load(stylesPath);
    }

    private static void FloatingToolbar_ShouldUseASmallerChrome()
    {
        var document = LoadFloatingToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var chromeStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ToolbarChromeStyle");

        var paddingSetter = chromeStyle.Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Padding");

        var compactPaddingSetter = chromeStyle
            .Descendants(ns + "DataTrigger")
            .Single(trigger => (string?)trigger.Attribute("Value") == "True")
            .Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Padding");

        TestAssert.Equal("6", (string?)paddingSetter.Attribute("Value"), "The floating toolbar chrome should use less padding.");
        TestAssert.Equal("4", (string?)compactPaddingSetter.Attribute("Value"), "The compact floating toolbar chrome should shrink further.");

        var dragThumbStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ToolbarDragThumbStyle");

        TestAssert.Equal(
            "10",
            (string?)dragThumbStyle.Elements(ns + "Setter").Single(setter => (string?)setter.Attribute("Property") == "Height").Attribute("Value"),
            "The drag handle should also shrink.");

        var compactThumbTrigger = dragThumbStyle
            .Descendants(ns + "DataTrigger")
            .Single(trigger => (string?)trigger.Attribute("Value") == "True");

        TestAssert.Equal(
            "8",
            (string?)compactThumbTrigger.Elements(ns + "Setter").Single(setter => (string?)setter.Attribute("Property") == "Height").Attribute("Value"),
            "The compact drag handle should shrink further.");
    }

    private static void FloatingToolbar_ShouldUseSmallerToolButtons()
    {
        var stylesDocument = LoadControlStylesDocument();
        var stylesNs = stylesDocument.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var toolbarButtonStyle = stylesDocument
            .Descendants(stylesNs + "Style")
            .Single(style => (string?)style.Attribute(xNs + "Key") == "FloatingToolbarButton");

        var widthSetter = toolbarButtonStyle.Elements(stylesNs + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Width");
        var heightSetter = toolbarButtonStyle.Elements(stylesNs + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Height");

        TestAssert.Equal("44", (string?)widthSetter.Attribute("Value"), "The floating toolbar buttons should shrink.");
        TestAssert.Equal("44", (string?)heightSetter.Attribute("Value"), "The floating toolbar buttons should shrink.");

        var toolbarDocument = LoadFloatingToolbarDocument();
        var toolbarNs = toolbarDocument.Root?.Name.Namespace ?? XNamespace.None;
        var buttonStyle = toolbarDocument
            .Descendants(toolbarNs + "Style")
            .Single(style => (string?)style.Attribute("TargetType") == "Button" &&
                             ((string?)style.Attribute("BasedOn") ?? string.Empty).Contains("ConnectedToolbarButtonStyle") &&
                             style.Descendants(toolbarNs + "DataTrigger").Any(trigger =>
                                 ((string?)trigger.Attribute("Binding") ?? string.Empty).Contains("IsCompactDensity")));

        var compactSizeTrigger = buttonStyle
            .Descendants(toolbarNs + "DataTrigger")
            .Single(trigger =>
                ((string?)trigger.Attribute("Binding") ?? string.Empty).Contains("IsCompactDensity") &&
                (string?)trigger.Attribute("Value") == "True");

        TestAssert.Equal(
            "42",
            (string?)compactSizeTrigger.Elements(toolbarNs + "Setter")
                .Single(setter => (string?)setter.Attribute("Property") == "Width")
                .Attribute("Value"),
            "The compact floating toolbar buttons should shrink further.");

        TestAssert.Equal(
            "42",
            (string?)compactSizeTrigger.Elements(toolbarNs + "Setter")
                .Single(setter => (string?)setter.Attribute("Property") == "Height")
                .Attribute("Value"),
            "The compact floating toolbar buttons should shrink further.");
    }

    private static void FloatingToolbar_ShouldKeepSettingsPopupTighter()
    {
        var document = LoadFloatingToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border => (string?)border.Attribute("Margin") == "8"),
            "The settings popup should sit closer to the floating toolbar.");
    }

    private static void FloatingToolbar_ShouldNotStretchAcrossItsHost()
    {
        var document = LoadFloatingToolbarDocument();
        var root = document.Root;

        TestAssert.Equal("Left", (string?)root?.Attribute("HorizontalAlignment"),
            "The floating toolbar should size to its chrome instead of intercepting the whole workspace.");
        TestAssert.Equal("Top", (string?)root?.Attribute("VerticalAlignment"),
            "The floating toolbar should size to its chrome instead of intercepting the whole workspace.");
    }
}
