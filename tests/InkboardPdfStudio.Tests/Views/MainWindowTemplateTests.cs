using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class MainWindowTemplateTests
{
    public static void Run()
    {
        MainWindow_ShouldHostTheDocumentTabStrip();
        MainWindow_ShouldKeepTheCurrentViewHost();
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
}
