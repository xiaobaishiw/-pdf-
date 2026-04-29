using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class MainWindowViewModelTabTests
{
    public static void Run()
    {
        MainWindowViewModel_ShouldExposeDocumentTabsAndActiveTab();
        OpenDocument_ShouldReuseExistingTabForSamePath();
        CloseLastTab_ShouldReturnToHomeView();
        RestoreSession_ShouldReopenTabsAndReactivateLastDocument();
    }

    private static MainWindowViewModel CreateViewModel()
        => new(new HomeViewModel(), TestEditorViewModelFactory.Create());

    private static void MainWindowViewModel_ShouldExposeDocumentTabsAndActiveTab()
    {
        var type = typeof(MainWindowViewModel);

        var documentTabsProperty = type.GetProperty("DocumentTabs", BindingFlags.Instance | BindingFlags.Public);
        TestAssert.True(documentTabsProperty is not null, "MainWindowViewModel should expose a DocumentTabs collection for the tab strip.");
        TestAssert.True(
            documentTabsProperty!.PropertyType.IsGenericType &&
            documentTabsProperty.PropertyType.GetGenericTypeDefinition() == typeof(ObservableCollection<>),
            "DocumentTabs should be an observable collection so the shell updates when tabs change.");

        TestAssert.True(type.GetProperty("ActiveTab", BindingFlags.Instance | BindingFlags.Public) is not null, "MainWindowViewModel should expose the currently active tab.");
        TestAssert.True(type.GetMethod("OpenDocument", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null) is not null, "MainWindowViewModel should expose OpenDocument(string).");
        TestAssert.True(type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(method => method.Name == "CloseTab" && method.GetParameters().Length == 1), "MainWindowViewModel should expose a one-parameter CloseTab method.");
    }

    private static void OpenDocument_ShouldReuseExistingTabForSamePath()
    {
        var viewModel = CreateViewModel();
        var openDocument = typeof(MainWindowViewModel).GetMethod("OpenDocument", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
        TestAssert.True(openDocument is not null, "OpenDocument(string) is required for tab reuse.");

        openDocument!.Invoke(viewModel, new object[] { @"C:\docs\proposal.pdf" });
        openDocument.Invoke(viewModel, new object[] { @"C:\docs\proposal.pdf" });

        var documentTabs = GetDocumentTabs(viewModel);
        TestAssert.Equal(1, documentTabs.Count);
        TestAssert.Same(documentTabs[0], GetActiveTab(viewModel));
    }

    private static void CloseLastTab_ShouldReturnToHomeView()
    {
        var viewModel = CreateViewModel();
        var openDocument = typeof(MainWindowViewModel).GetMethod("OpenDocument", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
        TestAssert.True(openDocument is not null, "OpenDocument(string) is required for this close behavior test.");

        openDocument!.Invoke(viewModel, new object[] { @"C:\docs\proposal.pdf" });
        var documentTabs = GetDocumentTabs(viewModel);
        TestAssert.Equal(1, documentTabs.Count);

        var closeTab = typeof(MainWindowViewModel)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(method => method.Name == "CloseTab" && method.GetParameters().Length == 1);

        closeTab.Invoke(viewModel, new[] { documentTabs[0] });

        TestAssert.Equal(0, GetDocumentTabs(viewModel).Count);
        TestAssert.Same(viewModel.Home, viewModel.CurrentViewModel);
    }

    private static void RestoreSession_ShouldReopenTabsAndReactivateLastDocument()
    {
        var sessionFile = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");

        try
        {
            var store = new DocumentSessionStore(sessionFile);
            store.Save(new DocumentTabSessionSnapshot(
                new[]
                {
                    @"C:\docs\first.pdf",
                    @"C:\docs\second.pdf",
                },
                @"C:\docs\first.pdf"));

            var viewModel = new MainWindowViewModel(new HomeViewModel(), TestEditorViewModelFactory.Create(), sessionStore: store);

            TestAssert.Equal(2, GetDocumentTabs(viewModel).Count);
            TestAssert.Equal("first.pdf", viewModel.ActiveTab?.Title);
            TestAssert.Same(viewModel.ActiveTab?.Editor, viewModel.CurrentViewModel);
        }
        finally
        {
            if (File.Exists(sessionFile))
            {
                File.Delete(sessionFile);
            }
        }
    }

    private static IReadOnlyList<object> GetDocumentTabs(MainWindowViewModel viewModel)
    {
        var property = typeof(MainWindowViewModel).GetProperty("DocumentTabs", BindingFlags.Instance | BindingFlags.Public);
        TestAssert.True(property is not null, "DocumentTabs must exist before tab behavior can be validated.");

        var value = property!.GetValue(viewModel);
        TestAssert.True(value is not null, "DocumentTabs should never be null.");
        TestAssert.True(value is IEnumerable<object>, "DocumentTabs should be enumerable.");

        return ((IEnumerable<object>)value).ToList();
    }

    private static object? GetActiveTab(MainWindowViewModel viewModel)
    {
        var property = typeof(MainWindowViewModel).GetProperty("ActiveTab", BindingFlags.Instance | BindingFlags.Public);
        TestAssert.True(property is not null, "ActiveTab must exist before tab behavior can be validated.");

        return property!.GetValue(viewModel);
    }
}
