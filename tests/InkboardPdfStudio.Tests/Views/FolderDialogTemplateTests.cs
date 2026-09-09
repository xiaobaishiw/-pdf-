using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Views;

public static class FolderDialogTemplateTests
{
    public static void Run()
    {
        FolderDialog_ShouldSupportNamingAndMoveTargets();
    }

    private static void FolderDialog_ShouldSupportNamingAndMoveTargets()
    {
        var dialogPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "InkboardPdfStudio",
            "Views",
            "FolderDialog.xaml"));
        var document = XDocument.Load(dialogPath);
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        TestAssert.True(document.Descendants(ns + "TextBox").Any(element => (string?)element.Attribute(xNs + "Name") == "NameTextBox"), "The folder dialog should collect a name.");
        TestAssert.True(document.Descendants(ns + "ComboBox").Any(element => (string?)element.Attribute(xNs + "Name") == "TargetComboBox"), "The folder dialog should select a move target.");
        TestAssert.True(document.Descendants(ns + "Button").Any(element => (string?)element.Attribute("Click") == "ConfirmButton_Click"), "The folder dialog should have a validated confirm action.");
    }
}
