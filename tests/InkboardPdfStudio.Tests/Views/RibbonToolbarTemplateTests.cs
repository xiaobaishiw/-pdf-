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
        RibbonToolbar_ShouldRemoveTheGapBetweenTabsAndThePanel();
        RibbonToolbar_ShouldExposeTabPanelPlaceholders();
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
        var labels = document.Descendants(ns + "CheckBox")
            .Select(checkBox => (string?)checkBox.Attribute("Content"))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var label in new[] { "上", "下", "左", "右" })
        {
            TestAssert.True(labels.Contains(label), $"The Page tab should expose a {label} expansion restriction checkbox.");
        }

        TestAssert.True(
            document.Descendants(ns + "CheckBox").Any(checkBox =>
                ((string?)checkBox.Attribute("IsChecked") ?? string.Empty).Contains("IsWhiteboardTopExpansionBlocked", StringComparison.Ordinal)),
            "The top restriction checkbox should bind to the whiteboard state.");

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border =>
                border.Descendants(ns + "TextBlock")
                    .Any(text => (string?)text.Attribute("Text") == "推展边限制") &&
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
                ((string?)button.Attribute("Visibility") ?? string.Empty).Contains("IsPdfDocument", StringComparison.Ordinal),
                $"The {asset} action should only be visible for PDF documents.");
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

        var stylesDocument = XDocument.Load(stylesPath);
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
                        (string?)setter.Attribute("Property") == "BorderThickness" &&
                        (string?)setter.Attribute("Value") == "4")),
            "The selected tab should use a thicker border so the active state is obvious.");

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
            ocrButton
                .Descendants(ns + "DataTrigger")
                .Any(trigger =>
                    ((string?)trigger.Attribute("Binding") ?? string.Empty).Contains("IsRecognitionModeEnabled") &&
                    trigger.Descendants(ns + "Setter").Any(setter =>
                        (string?)setter.Attribute("Property") == "Background" &&
                        (string?)setter.Attribute("Value") == "{DynamicResource AppSoftBlueBrush}")),
            "The OCR button should show an active light-blue state while recognition mode is enabled.");
    }

    private static void RibbonToolbar_ShouldLabelTheEraserAsStrokeErasing()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u64A4\u9664\u7B14\u753B"),
            "The eraser tool should be labeled as stroke erasing.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u6A61\u76AE"),
            "The old eraser label should not remain visible in the ribbon.");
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

    private static void RibbonToolbar_ShouldRemoveTheGapBetweenTabsAndThePanel()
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

        TestAssert.Equal("12,4,12,0", (string?)tabStrip.Attribute("Margin"), "The tab strip should no longer leave a gap under the tabs.");
        TestAssert.Equal("12,0,12,0", (string?)panelShell.Attribute("Margin"), "The ribbon panel should no longer leave empty space before the PDF area.");
    }

    private static void RibbonToolbar_ShouldExposeTabPanelPlaceholders()
    {
        var document = LoadRibbonToolbarDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var tabPanelTriggers = document
            .Descendants(ns + "DataTrigger")
            .Where(trigger => ((string?)trigger.Attribute("Binding") ?? string.Empty).Contains("SelectedRibbonTab"))
            .ToList();

        TestAssert.True(tabPanelTriggers.Count >= 8, "Each ribbon tab should have a corresponding panel visibility rule.");
        TestAssert.True(
            tabPanelTriggers.Any(trigger => ((string?)trigger.Attribute("Value") ?? string.Empty).Contains("Start")),
            "The Start tab should have a visible content panel.");
        TestAssert.True(
            tabPanelTriggers.Any(trigger => ((string?)trigger.Attribute("Value") ?? string.Empty).Contains("File")),
            "The File tab should reserve a blank placeholder panel.");
        TestAssert.True(
            tabPanelTriggers.Any(trigger => ((string?)trigger.Attribute("Value") ?? string.Empty).Contains("Insert")),
            "The Insert tab should reserve a blank placeholder panel.");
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

        foreach (var asset in new[] { "icon-text.png", "icon-underline.png", "icon-link.png", "icon-crop.png", "icon-split.png" })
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
