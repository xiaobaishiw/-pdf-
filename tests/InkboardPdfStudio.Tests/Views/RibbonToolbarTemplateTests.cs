using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class RibbonToolbarTemplateTests
{
    public static void Run()
    {
        RibbonToolbar_ShouldNotShowTheProductHeaderRow();
        RibbonToolbar_ShouldNotShowTheDocumentTitleStrip();
        RibbonToolbarTabs_ShouldBeRoundedRadioButtonsWithoutOuterFrame();
        RibbonToolbar_ShouldDefaultToTheStartTab();
        RibbonToolbar_ShouldMoveAnnotationToolsToTheCommentTab();
        RibbonToolbar_ShouldWireAnnotationToolsToSelectToolCommand();
        RibbonToolbar_ShouldBindTheExistingOcrButtonToRecognitionModeToggle();
        RibbonToolbar_ShouldLabelTheEraserAsStrokeErasing();
        RibbonToolbar_ShouldCollapseThePanelRowToContentHeight();
        RibbonToolbar_ShouldAlignTabsAndCommands();
        RibbonToolbar_ShouldHaveConsistentPanels();
        RibbonToolbar_ShouldShareCommandLayoutAndFeedback();
        RibbonToolbar_ShouldUseImageAssetsForTheTopStartPanel();
        RibbonToolbar_ShouldBindTheSaveAndMergeCommands();
        RibbonToolbar_ShouldBindWorkingStartActions();
        RibbonToolbar_ShouldDisableUnsupportedStartActionsExplicitly();
        RibbonToolbar_ShouldExposeUndoAndRedoButtonsInTheEditTab();
        RibbonToolbar_ShouldFillPenAndHighlighterGlyphsFromToolColors();
        RibbonToolbar_ShouldExposeWhiteboardExpansionRestrictionCheckboxes();
        RibbonToolbar_ShouldIsolateDocumentSpecificControls();
    }

    private static XDocument LoadRibbonToolbarDocument()
    {
        var ribbonPath = Path.GetFullPath(Path.Combine(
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
            "RibbonToolbar.xaml"));

        return XDocument.Load(ribbonPath);
    }

    private static void RibbonToolbar_ShouldFillPenAndHighlighterGlyphsFromToolColors()
    {
        var document = LoadRibbonToolbarDocument();
        var controlsNs = "clr-namespace:InkboardPdfStudio.Views.Controls";
        var glyphs = document.Descendants()
            .Where(element => element.Name.LocalName == "AnnotationToolGlyph" && element.Name.NamespaceName == controlsNs)
            .ToArray();

        TestAssert.True(
            glyphs.Any(glyph => ((string?)glyph.Attribute("ToolIconBrush"))?.Contains("PenToolIconBrush", StringComparison.Ordinal) == true) &&
            glyphs.Any(glyph => ((string?)glyph.Attribute("ToolIconBrush"))?.Contains("HighlighterToolIconBrush", StringComparison.Ordinal) == true),
            "The ribbon pen and highlighter glyphs should use their respective tool colors instead of tinting the button chrome.");
    }

    private static void RibbonToolbar_ShouldExposeWhiteboardExpansionRestrictionCheckboxes()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var choices = document.Descendants(ns + "CheckBox").ToArray();
        TestAssert.Equal(4, choices.Length, "All four whiteboard edges should be independently configurable.");
        foreach (var (caption, side) in new[] { ("向上", "Top"), ("向下", "Bottom"), ("向左", "Left"), ("向右", "Right") })
        {
            var choice = choices.Single(c => (string?)c.Attribute("AutomationProperties.Name") == caption);
            var binding = (string?)choice.Attribute("IsChecked") ?? string.Empty;
            TestAssert.True(binding.Contains($"IsWhiteboard{side}ExpansionBlocked", StringComparison.Ordinal) &&
                binding.Contains("Mode=TwoWay", StringComparison.Ordinal) &&
                (string?)choice.Attribute("Style") == "{StaticResource RibbonRestriction}",
                $"Missing binding or selected state for {caption}.");
        }

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border =>
                border.Descendants(ns + "TextBlock")
                    .Any(text => (string?)text.Attribute("Text") == "限制白板自动扩展") &&
                ((string?)border.Attribute("Visibility") ?? string.Empty)
                    .Contains("IsWhiteboardDocument", StringComparison.Ordinal)),
            "The expansion restriction group should only be visible for whiteboard documents.");
    }

    private static void RibbonToolbar_ShouldIsolateDocumentSpecificControls()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var pdfOnlyAssets = new[]
        {
            "icon-ocr.png",
            "icon-crop.png",
            "icon-split.png",
            "icon-merge.png",
            "icon-delete-page.png",
        };

       foreach (var asset in pdfOnlyAssets)
       {
            var isStandalonePdfOnlyButton = asset is "icon-crop.png" or "icon-split.png";
            var button = document.Descendants(ns + "Button").Single(button =>
                (isStandalonePdfOnlyButton ? button.Attribute("Command") is null : button.Attribute("Command") is not null) &&
                button.Descendants(ns + "Image").Any(image =>
                    image.Attributes().Any(attribute =>
                        (attribute.Value ?? string.Empty).Contains(asset, StringComparison.Ordinal))));
            TestAssert.True(
                button.Ancestors(ns + "Border").Any(b => b.Attribute("Visibility")?.Value.Contains("IsPdfDocument", StringComparison.Ordinal) == true),
                $"The {asset} action should only be visible for PDF documents.");
        }

        foreach (var command in new[] { "ToggleThumbnailSidebarCommand", "ToggleLayerPanelCommand" })
        {
            TestAssert.True(document.Descendants(ns + "Button").Any(button =>
                ((string?)button.Attribute("Command") ?? string.Empty).Contains(command, StringComparison.Ordinal)),
                $"The ribbon should allow reopening a closed sidebar via {command}.");
        }

        var pageManagerButton = document.Descendants(ns + "Button").Single(button =>
            ((string?)button.Attribute("Command") ?? string.Empty).Contains("OpenPageManagerCommand", StringComparison.Ordinal));
        TestAssert.True(
            ((string?)pageManagerButton.Ancestors(ns + "Border").First().Attribute("Visibility") ?? string.Empty)
                .Contains("IsPdfDocument", StringComparison.Ordinal),
            "The page manager group should only be visible for PDF documents.");

        var whiteMarginButton = document.Descendants(ns + "Button").Single(button =>
            ((string?)button.Attribute("Command") ?? string.Empty).Contains("OpenWhiteMarginCommand", StringComparison.Ordinal));
        TestAssert.True(
            ((string?)whiteMarginButton.Ancestors(ns + "Border").First().Attribute("Visibility") ?? string.Empty)
                .Contains("IsPdfDocument", StringComparison.Ordinal),
            "The white margin group should only be visible for PDF documents.");

        var pageDisplayText = document.Descendants(ns + "TextBlock").Single(text =>
            (string?)text.Attribute("Text") == "页面显示");
        TestAssert.True(
            ((string?)pageDisplayText.Ancestors(ns + "Border").First().Attribute("Visibility") ?? string.Empty)
                .Contains("IsPdfDocument", StringComparison.Ordinal),
            "The page display group should only be visible for PDF documents.");
    }

    private static void RibbonToolbar_ShouldNotShowTheProductHeaderRow()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u5168\u80FDPDF\u7F16\u8F91\u5668"),
            "The ribbon's top product header row should be removed.");

        TestAssert.True(
            !document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Content") == "\u4E3B\u9875"),
            "The ribbon should not keep the home button in the removed header row.");
    }

    private static void RibbonToolbar_ShouldNotShowTheDocumentTitleStrip()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding DocumentTitle}"),
            "The ribbon's document title strip should be removed.");

        var topLevelGrid = document
            .Root?
            .Elements(ns + "Border")
            .Single()
            .Elements(ns + "Grid")
            .Single();

        var rowDefinitionCount = topLevelGrid?
            .Elements(ns + "Grid.RowDefinitions")
            .Single()
            .Elements(ns + "RowDefinition")
            .Count() ?? 0;

        TestAssert.Equal("2", rowDefinitionCount.ToString(), "The ribbon should now be built from two visible rows.");
    }

    private static void RibbonToolbarTabs_ShouldBeRoundedRadioButtonsWithoutOuterFrame()
    {
        var ribbonDocument = LoadRibbonToolbarDocument();
        var ribbonNs = ribbonDocument.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !ribbonDocument.Descendants(ribbonNs + "Border").Any(border => (string?)border.Attribute("Grid.Row") == "0"),
            "The top tab strip should not have an outer frame.");

        TestAssert.True(
            ribbonDocument.Descendants(ribbonNs + "DockPanel").Any(panel =>
                (string?)panel.Attribute("Grid.Row") == "0" &&
                panel.Descendants(ribbonNs + "WrapPanel").Any(tabs => tabs.Descendants(ribbonNs + "RadioButton").Any())),
            "The top tab strip should render as real radio-button tabs.");

        var stylesDocument = LoadStylesDocument();
        var stylesNs = stylesDocument.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var ribbonTabStyle = stylesDocument
            .Descendants(stylesNs + "Style")
            .Single(style => (string?)style.Attribute(xNs + "Key") == "RibbonTabButton");

        TestAssert.Equal(
            "RadioButton",
            (string?)ribbonTabStyle.Attribute("TargetType"),
            "The top tabs should be built from radio buttons so they behave like true buttons with one selected state.");

        TestAssert.Equal(
            "34",
            (string?)ribbonTabStyle.Descendants(stylesNs + "Setter")
                .Single(setter => (string?)setter.Attribute("Property") == "MinHeight")
                .Attribute("Value"),
            "The tab buttons should be tall enough to feel relaxed and clickable.");

        TestAssert.True(
            ribbonTabStyle.Descendants(stylesNs + "Trigger")
                .Any(trigger => (string?)trigger.Attribute("Property") == "IsChecked"
                    && trigger.Descendants(stylesNs + "Setter").Any(setter =>
                        (string?)setter.Attribute("Property") == "Background" &&
                        (string?)setter.Attribute("Value") == "{DynamicResource AppSoftBlueBrush}")),
            "The selected tab should use the light blue theme color.");

        TestAssert.True(
            ribbonTabStyle.Descendants(stylesNs + "Trigger")
                .Any(trigger => (string?)trigger.Attribute("Property") == "IsChecked"
                    && trigger.Descendants(stylesNs + "Setter").Any(setter =>
                        (string?)setter.Attribute("TargetName") == "Indicator" &&
                        (string?)setter.Attribute("Property") == "Opacity" &&
                        (string?)setter.Attribute("Value") == "1")),
            "The selected tab should show its indicator without changing layout.");

        TestAssert.True(
            !ribbonTabStyle.Descendants(stylesNs + "Trigger").Any(trigger =>
                trigger.Descendants(stylesNs + "Setter").Any(setter =>
                    (string?)setter.Attribute("Value") == "{DynamicResource AppAccentRedBrush}")),
            "The tab selection state should no longer use the deep red accent.");
    }

    private static void RibbonToolbar_ShouldDefaultToTheStartTab()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var startTab = document
            .Descendants(ns + "RadioButton")
            .Single(tab => (string?)tab.Attribute("Content") == "\u5F00\u59CB");

        var isCheckedBinding = (string?)startTab.Attribute("IsChecked") ?? string.Empty;

        TestAssert.True(
            isCheckedBinding.Contains("SelectedRibbonTab") && isCheckedBinding.Contains("RibbonTabSelectionConverter"),
            "The Start tab should bind to the selected ribbon-tab state instead of hardcoding IsChecked.");

        TestAssert.True(
            isCheckedBinding.Contains("Start"),
            "The Start tab should map to the Start ribbon-tab value.");
    }

    private static void RibbonToolbar_ShouldMoveAnnotationToolsToTheCommentTab()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var panelGrid = document
            .Root?
            .Elements(ns + "Border")
            .Single()
            .Elements(ns + "Grid")
            .Single()
            .Elements(ns + "Grid")
            .Single(grid => (string?)grid.Attribute("Grid.Row") == "1")
            ?? throw new InvalidOperationException("The ribbon should expose a visible panel row.");

        var panelBorders = panelGrid.Elements(ns + "Border").ToList();
        TestAssert.True(panelBorders.Count >= 4, "The ribbon should expose a visible panel border for the Start and Comment tabs.");

        var startPanel = panelBorders[0];
        var commentPanel = panelBorders[3];

        string[] annotationTools =
        {
            "Select",
            "Pen",
            "Highlighter",
            "Eraser",
            "Shape",
            "Lasso",
            "Comment",
        };

        foreach (var toolName in annotationTools)
        {
            TestAssert.True(
                commentPanel.Descendants().Any(element =>
                    element.Name.LocalName == "AnnotationToolGlyph" &&
                    ((string?)element.Attribute("Tool") ?? string.Empty).Contains(toolName, StringComparison.Ordinal)),
                $"The Comment tab should contain the {toolName} annotation glyph.");

            TestAssert.True(
                !startPanel.Descendants().Any(element =>
                    element.Name.LocalName == "AnnotationToolGlyph" &&
                    ((string?)element.Attribute("Tool") ?? string.Empty).Contains(toolName, StringComparison.Ordinal)),
                $"The Start tab should no longer contain the {toolName} annotation glyph.");
        }
    }

    private static void RibbonToolbar_ShouldWireAnnotationToolsToSelectToolCommand()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var panelGrid = document
            .Root?
            .Elements(ns + "Border")
            .Single()
            .Elements(ns + "Grid")
            .Single()
            .Elements(ns + "Grid")
            .Single(grid => (string?)grid.Attribute("Grid.Row") == "1")
            ?? throw new InvalidOperationException("The ribbon should expose a visible panel row.");

        var commentPanel = panelGrid.Elements(ns + "Border").ElementAt(3);

        var tools = new[]
        {
            "Select",
            "Pen",
            "Highlighter",
            "Eraser",
            "Shape",
            "Lasso",
            "Comment",
        };

        foreach (var toolName in tools)
        {
            var button = commentPanel
                .Descendants(ns + "Button")
                .Single(item => ((string?)item.Attribute("CommandParameter") ?? string.Empty).Contains(toolName, StringComparison.Ordinal));

            TestAssert.True(
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("SelectToolCommand"),
                $"The {toolName} button should select a tool instead of being a dead icon.");

            TestAssert.True(
                ((string?)button.Attribute("CommandParameter") ?? string.Empty).Contains(toolName),
                $"The {toolName} button should pass {toolName} to the tool-selection command.");
        }
    }

    private static void RibbonToolbar_ShouldBindTheExistingOcrButtonToRecognitionModeToggle()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var ocrButton = document
            .Descendants(ns + "Button")
            .Single(button => button.Descendants(ns + "Image")
                .Any(image => image.Attributes().Any(attribute =>
                    (attribute.Value ?? string.Empty).Contains("icon-ocr.png", StringComparison.Ordinal))));

        var commandBinding = ocrButton.Attribute("Command")?.Value ?? string.Empty;

        TestAssert.True(
            commandBinding.Contains("ToggleRecognitionModeCommand"),
            "The existing OCR button should toggle recognition mode instead of acting like a second recognition entry.");

        TestAssert.True(
            ocrButton.Attribute("Selector.IsSelected")?.Value.Contains("IsRecognitionModeEnabled", StringComparison.Ordinal) == true &&
            (string?)ocrButton.Attribute("Style") == "{StaticResource RibbonCommand}",
            "The OCR button should use the shared active state while recognition mode is enabled.");
    }

    private static void RibbonToolbar_ShouldLabelTheEraserAsStrokeErasing()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var button = document.Descendants(ns + "Button").Single(b =>
            (string?)b.Attribute("CommandParameter") == "{x:Static core:EditorToolKind.Eraser}");
        TestAssert.Equal("撤除笔画", (string?)button.Attribute("AutomationProperties.Name"),
            "The eraser tool should be labeled as stroke erasing.");
    }

    private static void RibbonToolbar_ShouldCollapseThePanelRowToContentHeight()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var topLevelGrid = document
            .Root?
            .Elements(ns + "Border")
            .Single()
            .Elements(ns + "Grid")
            .Single();

        var panelRow = topLevelGrid?
            .Elements(ns + "Grid.RowDefinitions")
            .Single()
            .Elements(ns + "RowDefinition")
            .Skip(1)
            .SingleOrDefault();

        TestAssert.True(panelRow is not null, "The ribbon should expose a dedicated panel row.");
        TestAssert.Equal("Auto", (string?)panelRow?.Attribute("Height"), "The ribbon panel should shrink to its content instead of leaving a blank band.");
    }

    private static void RibbonToolbar_ShouldAlignTabsAndCommands()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var tabStrip = document
            .Descendants(ns + "DockPanel")
            .Single(panel =>
                (string?)panel.Attribute("Grid.Row") == "0" &&
                panel.Descendants(ns + "RadioButton").Any());

        var panelShell = document
            .Descendants(ns + "Grid")
            .Single(grid =>
                (string?)grid.Attribute("Grid.Row") == "1" &&
                (string?)grid.Attribute("ClipToBounds") == "True");

        TestAssert.Equal("12,6,12,0", (string?)tabStrip.Attribute("Margin"), "Tabs should align with the left inset of the command groups.");
        TestAssert.Equal("12,6,12,6", (string?)panelShell.Attribute("Margin"), "The panel should give the tools equal space above and below.");
    }

    private static XDocument LoadStylesDocument() => XDocument.Load(Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..",
        "src", "InkboardPdfStudio", "Themes", "ControlStyles.xaml")));

    private static void RibbonToolbar_ShouldHaveConsistentPanels()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root!.Name.Namespace;
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var tabs = new[] { "File", "Start", "Edit", "Comment", "Page", "Insert", "View", "Protect" };
        var shell = document.Descendants(ns + "Grid").Single(grid => (string?)grid.Attribute("Grid.Row") == "1");
        var panels = shell.Elements(ns + "Border").ToArray();
        TestAssert.Equal(tabs.Length, panels.Length, "Every tab needs a panel.");
        var headers = document.Descendants(ns + "RadioButton").ToArray();
        TestAssert.Equal(tabs.Length, headers.Length, "Every panel needs a tab.");
        foreach (var name in tabs)
        {
            var key = "core:EditorRibbonTab." + name + "}";
            var header = headers.Single(button => button.Attribute("IsChecked")!.Value.Contains(key, StringComparison.Ordinal));
            TestAssert.Equal(name == "Protect", (string?)header.Attribute("IsEnabled") == "False",
                $"Only the reserved protection tab is unavailable, checking {name}.");
            var panel = panels.Single(item => item.Descendants(ns + "DataTrigger").Any(trigger =>
                (string?)trigger.Attribute("Binding") == "{Binding SelectedRibbonTab}" &&
                trigger.Attribute("Value")!.Value.EndsWith(key, StringComparison.Ordinal)));
            TestAssert.Equal("{StaticResource RibbonPanelScale}", (string?)panel.Element(ns + "Viewbox")?.Attribute("Style"),
                $"Unexpected content alignment in {name}.");
            TestAssert.True(panel.Descendants(ns + "Button").Any() || panel.Descendants(ns + "ContentPresenter").Any(),
                $"Missing content in {name}.");
        }

        var scale = document.Descendants(ns + "Style").Single(s => (string?)s.Attribute(x + "Key") == "RibbonPanelScale");
        TestAssert.True(scale.Elements(ns + "Setter").Any(s =>
            (string?)s.Attribute("Property") == "HorizontalAlignment" && (string?)s.Attribute("Value") == "Left"),
            "A short tab must keep the same content origin as the longest tab.");
        TestAssert.Equal(8, document.Descendants(ns + "Style").Count(s =>
            (string?)s.Attribute("BasedOn") == "{StaticResource RibbonPanelShellStyle}"),
            "Only the eight tab shells may start collapsed.");
        var pen = document.Descendants(ns + "Button").Single(b =>
            (string?)b.Attribute("Command") == "{Binding OpenPenSettingsCommand}");
        TestAssert.True(!pen.Ancestors(ns + "Border").Any(b => b.Attribute("Visibility") != null ||
            (string?)b.Attribute("Style") == "{StaticResource RibbonPanelShellStyle}"),
            "Pen settings must appear for both PDF and whiteboard.");
        TestAssert.True(pen.Ancestors(ns + "Border").Any(b => b.Elements(ns + "Border.Style")
            .Descendants(ns + "DataTrigger").Any(trigger =>
                (string?)trigger.Attribute("Value") == "{x:Static core:EditorRibbonTab.View}")),
            "Pen settings must remain in View.");
    }

    private static void RibbonToolbar_ShouldShareCommandLayoutAndFeedback()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root!.Name.Namespace;
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var commands = document.Descendants().Where(el => (el.Name == ns + "Button" || el.Name == ns + "CheckBox") &&
            !el.Ancestors(ns + "DockPanel").Any()).ToList();
        foreach (var command in commands)
        {
            var name = (string?)command.Attribute("AutomationProperties.Name");
            TestAssert.True(!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace((string?)command.Attribute("ToolTip")),
                $"Every command needs a visible name and a hint, checking {name}.");
            var style = (string?)command.Attribute("Style") ?? (string?)command.Descendants(ns + "Style").Single().Attribute("BasedOn");
            TestAssert.True(style is "{StaticResource RibbonCommand}" or "{StaticResource RibbonRestriction}", $"Unstyled {name}.");
            TestAssert.True(command.Attribute("Margin") == null && command.Attribute("Width") == null && command.Attribute("Height") == null,
                $"{name} should inherit the shared command cell.");
            var cell = command;
            if (name == "历史记录")
            {
                // The one icon shares its cell with the unsaved-draft indicator.
                cell = command.Elements(ns + "Grid").Single();
                TestAssert.Equal(2, cell.Elements().Count(), "Only one history icon and one recovery indicator.");
                var icon = cell.Elements(ns + "Image").Single();
                TestAssert.True(icon.Attributes().Any(a => a.Name.LocalName == "ThemeIcon.Asset" && a.Value == "history"));
                var dot = cell.Elements(ns + "Ellipse").Single();
                TestAssert.Equal("{Binding HasPendingRecovery, Converter={StaticResource BooleanToVisibilityConverter}}",
                    dot.Attribute("Visibility")?.Value);
            }
            TestAssert.Equal(1, cell.Elements().Count(e => e.Name.LocalName is "Image" or "AnnotationToolGlyph"),
                $"Expected one vector or live drawing glyph for {name}.");
            TestAssert.Equal(1, command.Descendants().Count(e => e.Name.LocalName is "Image" or "AnnotationToolGlyph"),
                $"Expected only one glyph anywhere inside {name}.");
        }

        var commandStyle = LoadStylesDocument().Descendants(ns + "Style").Single(s => (string?)s.Attribute(x + "Key") == "RibbonCommand");
        var slot = commandStyle.Descendants(ns + "ContentPresenter").Single();
        TestAssert.True((string?)slot.Attribute("Width") == "22" && (string?)slot.Attribute("Height") == "22",
            "All command icons share a 22 DIP slot.");
        TestAssert.True(commandStyle.Descendants(ns + "TextBlock").Single().Attribute("Text")!.Value.Contains("AutomationProperties.Name"),
            "Visible captions and automation names must agree.");
        foreach (var state in new[] { "Selector.IsSelected", "IsMouseOver", "IsPressed", "IsEnabled" })
            TestAssert.True(commandStyle.Descendants(ns + "Trigger").Any(t => (string?)t.Attribute("Property") == state), state);
        foreach (var property in new[] { "FocusVisualStyle", "ToolTipService.ShowOnDisabled" })
            TestAssert.True(commandStyle.Elements(ns + "Setter").Any(s => (string?)s.Attribute("Property") == property), property);
        var active = commandStyle.Descendants(ns + "Trigger").Single(t => (string?)t.Attribute("Property") == "Selector.IsSelected");
        TestAssert.True(active.Elements(ns + "Setter").Any(s => (string?)s.Attribute("Value") == "{DynamicResource AppSoftBlueBrush}") &&
            active.Elements(ns + "Setter").Any(s => (string?)s.Attribute("TargetName") == "ActiveMark"),
            "Active commands need color and a visible mark.");
        foreach (var binding in new[] { "IsSinglePageMode", "IsContinuousPageMode", "IsLayerPanelOpen", "IsThumbnailSidebarVisible", "IsRecognitionModeEnabled" })
            TestAssert.True(commands.Any(c => c.Attribute("Selector.IsSelected")?.Value.Contains(binding, StringComparison.Ordinal) == true), binding);
        foreach (var command in commands.Where(b => b.Attribute("Command")?.Value.Contains("SelectToolCommand") == true))
            TestAssert.True(command.Descendants(ns + "DataTrigger").Any(t =>
                (string?)t.Attribute("Binding") == "{Binding DisplayedTool}" &&
                (string?)t.Attribute("Value") == (string?)command.Attribute("CommandParameter") &&
                t.Elements(ns + "Setter").Any(s => (string?)s.Attribute("Property") == "Selector.IsSelected")),
                "Temporary and permanent tool selections must light up the matching command.");
    }

    private static void RibbonToolbar_ShouldUseImageAssetsForTheTopStartPanel()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        string[] expectedAssets =
        {
            "icon-text.png",
            "icon-underline.png",
            "icon-picture.png",
            "icon-link.png",
            "icon-ocr.png",
            "icon-export-pdf.png",
            "icon-rotate.png",
            "icon-crop.png",
            "icon-split.png",
            "icon-merge.png",
            "icon-delete-page.png",
            "icon-save.png",
        };

        foreach (var assetName in expectedAssets)
        {
            TestAssert.True(
                document.Descendants(ns + "Image").Any(image => image.Attributes().Any(attribute => (attribute.Value ?? string.Empty).Contains(assetName, StringComparison.Ordinal))),
                $"Expected the ribbon to reference {assetName} for one of the top toolbar buttons.");
        }

        string[] placeholderTexts =
        {
            "\u6587",
            "\u4E0B",
            "\u56FE",
            "OCR",
            "PDF",
            "\u8F6C",
            "\u88C1",
            "\u62C6",
            "\u5408",
            "\u5220",
            "\u5B58",
        };

        foreach (var placeholderText in placeholderTexts)
        {
            TestAssert.True(
                !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == placeholderText),
                $"The ribbon should no longer use the placeholder label '{placeholderText}' where an icon asset exists.");
        }
    }

    private static void RibbonToolbar_ShouldBindTheSaveAndMergeCommands()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var saveButton = document
            .Descendants(ns + "Button")
            .Single(button => button.Descendants(ns + "Image")
                .Any(image => image.Attributes().Any(attribute => (attribute.Value ?? string.Empty).Contains("icon-save.png", StringComparison.Ordinal))));

        var mergeButton = document
            .Descendants(ns + "Button")
            .Single(button => button.Descendants(ns + "Image")
                .Any(image => image.Attributes().Any(attribute => (attribute.Value ?? string.Empty).Contains("icon-merge.png", StringComparison.Ordinal))));

        TestAssert.True(
            ((string?)saveButton.Attribute("Command") ?? string.Empty).Contains("SaveActiveDocumentCommand"),
            "The save button should call the active-document save command.");

        TestAssert.True(
            ((string?)mergeButton.Attribute("Command") ?? string.Empty).Contains("MergeDocumentCommand"),
            "The merge button should call the new handwriting-aware merge command.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("OpenDocumentCommand", StringComparison.Ordinal) &&
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("AncestorType=Window", StringComparison.Ordinal)),
            "The file-tab open button should use the main-window async document workflow so tabs and duplicate-open protection stay consistent.");
    }

    private static void RibbonToolbar_ShouldExposeUndoAndRedoButtonsInTheEditTab()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("ApplicationCommands.Undo")),
            "The Edit tab should expose a real undo button.");

        TestAssert.True(
            document.Descendants(ns + "Button").Any(button =>
                ((string?)button.Attribute("Command") ?? string.Empty).Contains("ApplicationCommands.Redo")),
            "The Edit tab should expose a real redo button.");
    }

    private static void RibbonToolbar_ShouldBindWorkingStartActions()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        string[] expected =
        {
            "icon-picture.png|InsertImageCommand",
            "icon-export-pdf.png|ExportDocumentCommand",
            "icon-rotate.png|RotateSelectedImagesCommand",
            "icon-delete-page.png|DeleteCurrentPageCommand",
        };

        foreach (var mapping in expected)
        {
            var parts = mapping.Split('|');
            TestAssert.True(
                document.Descendants(ns + "Button").Any(button =>
                    button.Descendants(ns + "Image")
                        .Any(image => image.Attributes().Any(attribute => (attribute.Value ?? string.Empty).Contains(parts[0], StringComparison.Ordinal))) &&
                    ((string?)button.Attribute("Command") ?? string.Empty).Contains(parts[1], StringComparison.Ordinal)),
                $"The {parts[0]} action should bind to {parts[1]}.");
        }
    }

    private static void RibbonToolbar_ShouldDisableUnsupportedStartActionsExplicitly()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        foreach (var (handler,scope) in new[] { ("ToggleEditing","IsPdfDocument"), ("AddText","IsPdfDocument"), ("ApplyUnderline","HasTextRange") })
        {
            var action=document.Descendants(ns+"Button").Single(b => (string?)b.Attribute("Click")==handler);
            TestAssert.Equal("{Binding "+scope+"}",(string?)action.Attribute("IsEnabled"));
            TestAssert.True(!((string?)action.Attribute("ToolTip") ?? "").Contains("暂不支持"));
        }
        foreach (var asset in new[] { "icon-link.png", "icon-crop.png", "icon-split.png" })
        {
            var buttons = document.Descendants(ns + "Button")
                .Where(button => button.Descendants(ns + "Image")
                    .Any(image => image.Attributes().Any(attribute => (attribute.Value ?? string.Empty).Contains(asset, StringComparison.Ordinal))))
                .ToList();

            TestAssert.True(buttons.Any(button => (string?)button.Attribute("IsEnabled") == "False"), $"The unsupported {asset} action should be visibly disabled.");
            TestAssert.True(buttons.Any(button => !string.IsNullOrWhiteSpace((string?)button.Attribute("ToolTip"))), $"The unsupported {asset} action should explain its state.");
        }
    }
}
