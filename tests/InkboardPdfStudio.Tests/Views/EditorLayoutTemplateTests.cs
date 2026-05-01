using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class EditorLayoutTemplateTests
{
    public static void Run()
    {
        EditorLayout_ShouldKeepOnlyThumbnailCardsAndPageNumbers();
        EditorLayout_ThumbnailCards_ShouldKeepCurrentPageBadge();
        EditorLayout_ThumbnailCards_ShouldBindRealPreviewImage();
        EditorLayout_ShouldRemoveTheBottomContentGap();
        EditorLayout_ShouldRouteUndoAndRedoThroughTheWorkspace();
    }

    private static XDocument LoadEditorLayoutDocument()
    {
        var editorLayoutPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "EditorLayout.xaml"));

        return XDocument.Load(editorLayoutPath);
    }

    private static void EditorLayout_ShouldKeepOnlyThumbnailCardsAndPageNumbers()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u9875\u9762\u7F29\u7565\u56FE\u5BFC\u822A"),
            "The thumbnail sidebar header should be removed.");

        TestAssert.True(
            !document.Descendants(ns + "Button").Any(button =>
            {
                var content = (string?)button.Attribute("Content");
                return content == "\u6536\u8D77"
                    || content == "\u771F\u5B9E PDF"
                    || content == "\u6D3B\u8DC3\u9875\u7801"
                    || content == "\u7F29\u7565\u56FE\u8054\u52A8";
            }),
            "The thumbnail sidebar should no longer keep the auxiliary top action buttons.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding Title}"),
            "Thumbnail cards should no longer bind a title line.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding DocumentTitle}"),
            "The sidebar footer should be removed.");

        TestAssert.True(
            !document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding DocumentSourceLabel}"),
            "The sidebar footer should be removed.");
    }

    private static void EditorLayout_ThumbnailCards_ShouldKeepCurrentPageBadge()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "{Binding PageNumber}"),
            "Each thumbnail card should still show its page number below the preview.");

        TestAssert.True(
            document.Descendants(ns + "TextBlock").Any(text => (string?)text.Attribute("Text") == "\u5F53\u524D\u9875\u9762"),
            "The active thumbnail badge should still be present.");
    }

    private static void EditorLayout_ThumbnailCards_ShouldBindRealPreviewImage()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        TestAssert.True(
            document.Descendants(ns + "Image").Any(image => (string?)image.Attribute("Source") == "{Binding PreviewImage}"),
            "The thumbnail card should bind to the rendered page preview image.");

        TestAssert.True(
            !document.Descendants(ns + "Rectangle").Any(rectangle => (string?)rectangle.Attribute("Fill") == "#D9E6FB"),
            "The simulated content lines should be removed from the thumbnail card.");
    }

    private static void EditorLayout_ShouldRemoveTheBottomContentGap()
    {
        var document = LoadEditorLayoutDocument();
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var contentGridStyle = document
            .Descendants(ns + "Style")
            .Single(style => (string?)style.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ContentGridStyle");

        var marginSetter = contentGridStyle
            .Elements(ns + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == "Margin");

        TestAssert.Equal("10,0,10,0", (string?)marginSetter.Attribute("Value"), "The content grid should no longer keep a bottom gap under the ribbon.");
    }

    private static void EditorLayout_ShouldRouteUndoAndRedoThroughTheWorkspace()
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
            "EditorLayout.xaml.cs"));

        var source = File.ReadAllText(path);

        TestAssert.True(
            source.Contains("ApplicationCommands.Undo", StringComparison.Ordinal) &&
            source.Contains("ApplicationCommands.Redo", StringComparison.Ordinal) &&
            source.Contains("Workspace.Undo()", StringComparison.Ordinal) &&
            source.Contains("Workspace.Redo()", StringComparison.Ordinal),
            "The editor layout should route the routed undo/redo commands into the workspace control.");
    }
}
