using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class CardColorDialogTemplateTests
{
    public static void Run()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "InkboardPdfStudio", "Views", "CardColorDialog.xaml"));
        var document = XDocument.Load(path);
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        TestAssert.Equal("设置卡片背景色", (string?)document.Root?.Attribute("Title"));
        TestAssert.True(document.Descendants(ns + "UniformGrid").Any(grid => (string?)grid.Attribute("Columns") == "4"), "The card color dialog should expose a compact color palette.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Click") == "ConfirmButton_Click"), "The card color dialog should have an apply action.");
        TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("IsCancel") == "True"), "The card color dialog should have a cancel action.");
    }
}
