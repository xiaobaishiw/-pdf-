using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class PdfWorkspaceTemplateTests
{
    public static void Run()
    {
        PdfWorkspace_ShouldUseTheRenderedPageImageInsteadOfWebView2();
        PdfWorkspace_ShouldExposeAFixedFloatingPager();
        PdfWorkspace_ShouldExposeASelectedTextOverlay();
        PdfWorkspace_ShouldExposeCommentAnnotations();
        PdfWorkspace_ShouldExposeShapeAnnotations();
        PdfWorkspace_ShouldExposeLassoSelectionLayer();
        PdfWorkspace_ShouldAllowSelectedTextOverlayScrollWithMouseWheel();
        PdfWorkspace_ShouldRenderSelectionHighlightRects();
        PdfWorkspace_ShouldHostTheHandwritingLayerAboveThePageImage();
        PdfWorkspace_ShouldGateRecognitionSelectionByToolbarMode();
        PdfWorkspace_ShouldRemoveTheOuterWorkspaceInset();
    }

    private static XDocument LoadPdfWorkspaceDocument()
    {
        var workspacePath = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml"));

        return XDocument.Load(workspacePath);
    }

    private static void PdfWorkspace_ShouldUseTheRenderedPageImageInsteadOfWebView2()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants().Any(element => element.Name.LocalName.Contains("WebView2", StringComparison.OrdinalIgnoreCase)),
            "The PDF workspace should not keep the WebView2 control.");

        TestAssert.True(
            document.Descendants(ns + "Image").Any(image => (string?)image.Attribute("Source") == "{Binding CurrentPageImage}"),
            "The PDF workspace should bind the central page display to the rendered page image.");
    }

    private static void PdfWorkspace_ShouldExposeAFixedFloatingPager()
    {
        var document = LoadPdfWorkspaceDocument();
        var topLevelGrid = document
            .Descendants()
            .FirstOrDefault(element =>
                element.Name.LocalName == "Grid" &&
                element.Parent?.Name.LocalName == "Border");

        var rowDefinitionCount = topLevelGrid?
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == "Grid.RowDefinitions")
            ?.Elements()
            .Count(element => element.Name.LocalName == "RowDefinition") ?? 0;

        TestAssert.True(
            !document.Descendants().Any(text => text.Name.LocalName == "TextBlock" && (string?)text.Attribute("Text") == "{Binding CurrentPageStatus}"),
            "The workspace should no longer show the document-name and page-status header line.");

        TestAssert.True(
            rowDefinitionCount == 1,
            "The workspace should collapse the PDF area into a single main content row.");

        TestAssert.True(
            document.Descendants().Any(border =>
                border.Name.LocalName == "Border" &&
                (string?)border.Attribute("HorizontalAlignment") == "Right" &&
                (string?)border.Attribute("VerticalAlignment") == "Bottom" &&
                (string?)border.Attribute("Panel.ZIndex") == "20"),
            "The workspace should host the pager as a floating overlay in the PDF area.");

        TestAssert.True(
            document.Descendants().Any(button => button.Name.LocalName == "Button" && (string?)button.Attribute("Content") == "<"),
            "The pager should expose a previous-page button.");

        TestAssert.True(
            document.Descendants().Any(button => button.Name.LocalName == "Button" && (string?)button.Attribute("Content") == ">"),
            "The pager should expose a next-page button.");

        TestAssert.True(
            document.Descendants().Any(text => text.Name.LocalName == "TextBlock" && (string?)text.Attribute("Text") == "{Binding CurrentPageDisplay}"),
            "The pager should keep the current page counter in the center.");

        TestAssert.True(
            !document.Descendants().Any(button =>
                button.Name.LocalName == "Button" &&
                (((string?)button.Attribute("Content") == "\u4E0A\u4E00\u9875") ||
                 ((string?)button.Attribute("Content") == "\u4E0B\u4E00\u9875"))),
            "The old bottom-page buttons should be removed.");
    }

    private static void PdfWorkspace_ShouldExposeASelectedTextOverlay()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants().Any(border =>
                border.Name.LocalName == "Border" &&
                (string?)border.Attribute("HorizontalAlignment") == "Left" &&
                (string?)border.Attribute("VerticalAlignment") == "Bottom" &&
                (string?)border.Attribute("Panel.ZIndex") == "21"),
            "The workspace should expose a small floating overlay for selected text.");

        TestAssert.True(
            document.Descendants(ns + "TextBox").Any(text =>
                (string?)text.Attribute("Text") == "{Binding SelectedText, Mode=OneWay}"),
            "The selected-text overlay should bind directly to the SelectedText property in a selectable text box.");

        TestAssert.True(
            document.Descendants(ns + "TextBox").Any(text =>
                (string?)text.Attribute("IsReadOnly") == "True" &&
                (string?)text.Attribute("VerticalScrollBarVisibility") == "Auto"),
            "The selected-text overlay should be read-only and scrollable.");
    }

    private static void PdfWorkspace_ShouldExposeCommentAnnotations()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var path = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(canvas => (string?)canvas.Attribute(xNs + "Name") == "CommentLayer") ||
            document.Descendants(ns + "ItemsControl").Any(items => (string?)items.Attribute("ItemsSource") == "{Binding CurrentPageCommentAnnotations}"),
            "The workspace should expose a dedicated floating layer for page comments.");

        TestAssert.True(
            document.Descendants(ns + "TextBox").Any(text =>
                (string?)text.Attribute("Text") == "{Binding Text, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"),
            "Comment annotations should keep their text editable through a two-way textbox binding.");

        TestAssert.True(
            source.Contains("EditorToolKind.Comment", StringComparison.Ordinal) &&
            source.Contains("AddCommentAnnotation", StringComparison.Ordinal) &&
            source.Contains("CommentAnnotationRoot", StringComparison.Ordinal),
            "Comment clicks should create a note instead of being ignored.");
    }

    private static void PdfWorkspace_ShouldExposeShapeAnnotations()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var path = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "ItemsControl").Any(items => (string?)items.Attribute("ItemsSource") == "{Binding CurrentPageShapeAnnotations}"),
            "The workspace should expose a dedicated floating layer for shape annotations.");

        TestAssert.True(
            document.Descendants(ns + "Border").Any(border => (string?)border.Attribute(xNs + "Name") == "ShapeDraft"),
            "The workspace should keep a visible draft outline while the user drags a shape.");

        TestAssert.True(
            source.Contains("EditorToolKind.Shape", StringComparison.Ordinal) &&
            source.Contains("AddShapeAnnotation", StringComparison.Ordinal) &&
            source.Contains("ShapeDraft", StringComparison.Ordinal),
            "Shape clicks should create a shape annotation instead of being ignored.");
    }

    private static void PdfWorkspace_ShouldExposeLassoSelectionLayer()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var path = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(canvas => (string?)canvas.Attribute(xNs + "Name") == "LassoLayer"),
            "The workspace should expose a dedicated floating layer for lasso selection.");

        TestAssert.True(
            document.Descendants(ns + "Polyline").Any(polyline => (string?)polyline.Attribute(xNs + "Name") == "LassoDraft"),
            "The workspace should keep a visible lasso draft while the user drags.");

        TestAssert.True(
            source.Contains("EditorToolKind.Lasso", StringComparison.Ordinal) &&
            source.Contains("ApplyLassoSelection", StringComparison.Ordinal) &&
            source.Contains("LassoDraft", StringComparison.Ordinal),
            "Lasso clicks should be routed to a real selection routine.");
    }

    private static void PdfWorkspace_ShouldAllowSelectedTextOverlayScrollWithMouseWheel()
    {
        var document = LoadPdfWorkspaceDocument();
        var path = Path.GetFullPath(Path.Combine(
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
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            document.Descendants()
                .Any(element => element.Name.LocalName == "TextBox" && (string?)element.Attribute("PreviewMouseWheel") == "SelectedTextBox_PreviewMouseWheel"),
            "The selected-text box should wire a dedicated wheel handler so long selections can be scrolled.");

        TestAssert.True(
            source.Contains("SelectedTextBox_PreviewMouseWheel", StringComparison.Ordinal) &&
            source.Contains("ScrollToLine", StringComparison.Ordinal) &&
            source.Contains("GetFirstVisibleLineIndex", StringComparison.Ordinal),
            "The selected-text wheel handler should scroll by line instead of relying on the outer viewer.");
    }

    private static void PdfWorkspace_ShouldRenderSelectionHighlightRects()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "ItemsControl").Any(items =>
                (string?)items.Attribute("ItemsSource") == "{Binding SelectedTextHighlights}"),
            "The workspace should render selected text through a dedicated highlight collection.");

        TestAssert.True(
            document.Descendants(ns + "Canvas").Any(),
            "The workspace should provide a canvas-based highlight layer for text fragments.");
    }

    private static void PdfWorkspace_ShouldHostTheHandwritingLayerAboveThePageImage()
    {
        var document = LoadPdfWorkspaceDocument();

        TestAssert.True(
            document.Descendants().Any(element => element.Name.LocalName == "HandwritingLayer"),
            "The PDF workspace should host the handwriting layer above the rendered page image.");
    }

    private static void PdfWorkspace_ShouldGateRecognitionSelectionByToolbarMode()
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
            "Views",
            "Controls",
            "PdfWorkspace.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("IsRecognitionModeEnabled"),
            "The PDF workspace should explicitly check the recognition-mode toggle before starting a selection.");

        TestAssert.True(
            source.Contains("SelectTextAsync") && source.Contains("IsRecognitionModeEnabled"),
            "Recognition text extraction should be gated by the toolbar mode, not always executed.");
    }

    private static void PdfWorkspace_ShouldRemoveTheOuterWorkspaceInset()
    {
        var document = LoadPdfWorkspaceDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        var canvasStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(xNs + "Key") == "WorkspaceCanvasHostStyle");

        var marginSetter = canvasStyle
            .Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Margin");

        TestAssert.Equal("0", (string?)marginSetter.Attribute("Value"), "The workspace canvas should sit flush against the ribbon area.");
    }
}
