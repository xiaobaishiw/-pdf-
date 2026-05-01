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
        TabNavigationCommands_ShouldCycleBetweenOpenTabs();
        ActivateTabCommand_ShouldJumpToAnIndexedTab();
    }

    private static MainWindowViewModel CreateViewModel()
        => new(new HomeViewModel(), TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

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
        TestAssert.True(type.GetProperty("NextTabCommand", BindingFlags.Instance | BindingFlags.Public) is not null, "MainWindowViewModel should expose a next-tab command for Ctrl+Tab.");
        TestAssert.True(type.GetProperty("PreviousTabCommand", BindingFlags.Instance | BindingFlags.Public) is not null, "MainWindowViewModel should expose a previous-tab command for Ctrl+Shift+Tab.");
        TestAssert.True(type.GetProperty("ActivateTabCommand", BindingFlags.Instance | BindingFlags.Public) is not null, "MainWindowViewModel should expose a tab-index command for Ctrl+1 through Ctrl+9.");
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

    private static void TabNavigationCommands_ShouldCycleBetweenOpenTabs()
    {
        var viewModel = CreateViewModel();

        viewModel.OpenDocument(@"C:\docs\first.pdf");
        viewModel.OpenDocument(@"C:\docs\second.pdf");
        viewModel.OpenDocument(@"C:\docs\third.pdf");

        TestAssert.Equal("third.pdf", viewModel.ActiveTab?.Title);

        viewModel.NextTabCommand.Execute(null);
        TestAssert.Equal("first.pdf", viewModel.ActiveTab?.Title);

        viewModel.PreviousTabCommand.Execute(null);
        TestAssert.Equal("third.pdf", viewModel.ActiveTab?.Title);
    }

    private static void ActivateTabCommand_ShouldJumpToAnIndexedTab()
    {
        var viewModel = CreateViewModel();

        viewModel.OpenDocument(@"C:\docs\first.pdf");
        viewModel.OpenDocument(@"C:\docs\second.pdf");
        viewModel.OpenDocument(@"C:\docs\third.pdf");

        viewModel.ActivateTabCommand.Execute("1");
        TestAssert.Equal("first.pdf", viewModel.ActiveTab?.Title);

        viewModel.ActivateTabCommand.Execute("2");
        TestAssert.Equal("second.pdf", viewModel.ActiveTab?.Title);

        viewModel.ActivateTabCommand.Execute("9");
        TestAssert.Equal("third.pdf", viewModel.ActiveTab?.Title);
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

    private sealed class EmptyDocumentSessionStore : IDocumentSessionStore
    {
        public DocumentTabSessionSnapshot? Load() => null;

        public void Save(DocumentTabSessionSnapshot snapshot)
        {
        }
    }
}
