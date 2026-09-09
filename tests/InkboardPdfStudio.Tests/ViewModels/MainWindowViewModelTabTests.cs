using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.Infrastructure;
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
        ConcurrentOpenRequests_ShouldCreateOnlyOneTab();
        PrototypeEditorNotifications_ShouldNotCreateDuplicatePathTabs();
        WhiteboardPrototypeNotifications_ShouldNotCreateTabsOutsideTheOpenPipeline();
        ReopenAfterClosingAllTabs_ShouldCreateOnlyOneTab();
        SuppressedPrototypeNotifications_ShouldNotCreateHiddenTabs();
        OpenDocument_ShouldCollapseExistingDuplicatePathTabs();
        CloseLastTab_ShouldReturnToHomeView();
        RestoreSession_ShouldReopenTabsAndReactivateLastDocument();
        TabNavigationCommands_ShouldCycleBetweenOpenTabs();
        ActivateTabCommand_ShouldJumpToAnIndexedTab();
        AsyncDocumentCommands_ShouldExposeExecutionGating();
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
        var activeTab = GetActiveTab(viewModel);
        TestAssert.True(activeTab is not null);
        TestAssert.Same(documentTabs[0], activeTab!);
    }

    private static void ConcurrentOpenRequests_ShouldCreateOnlyOneTab()
    {
        var viewModel = CreateViewModel();
        var first = viewModel.OpenDocumentAsync(@"C:\docs\proposal.pdf");
        var second = viewModel.OpenDocumentAsync(@"C:\docs\proposal.pdf");
        Task.WhenAll(first, second).GetAwaiter().GetResult();

        TestAssert.Equal(1, viewModel.DocumentTabs.Count);
        TestAssert.Equal(@"C:\docs\proposal.pdf", viewModel.ActiveTab?.FilePath);
    }

    private static void PrototypeEditorNotifications_ShouldNotCreateDuplicatePathTabs()
    {
        var viewModel = CreateViewModel();
        viewModel.OpenDocument(@"C:\docs\proposal.pdf");
        TestAssert.Equal(1, viewModel.DocumentTabs.Count);

        // Simulate a late prototype notification for the same path. The
        // handler must activate the existing tab instead of adding another.
        var prototype = viewModel.Editor;
        var notify = typeof(MainWindowViewModel).GetMethod(
            "EditorPrototypeOnPropertyChanged",
            BindingFlags.Instance | BindingFlags.NonPublic);
        TestAssert.True(notify is not null);
        notify!.Invoke(
            viewModel,
            new object?[]
            {
                prototype,
                new System.ComponentModel.PropertyChangedEventArgs(nameof(EditorViewModel.HasDocument)),
            });

        TestAssert.Equal(1, viewModel.DocumentTabs.Count);
    }

    private static void WhiteboardPrototypeNotifications_ShouldNotCreateTabsOutsideTheOpenPipeline()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"inkboard-tab-notification-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "未命名白板.inkboard");
            new WhiteboardDocumentService().Create(path);
            var viewModel = CreateViewModel();
            var prototype = viewModel.Editor;
            prototype.OpenDocument(path);

            TestAssert.True(prototype.IsWhiteboardDocument);
            TestAssert.True(prototype.HasDocument);
            TestAssert.Equal(0, viewModel.DocumentTabs.Count);

            var notify = typeof(MainWindowViewModel).GetMethod(
                "EditorPrototypeOnPropertyChanged",
                BindingFlags.Instance | BindingFlags.NonPublic);
            TestAssert.True(notify is not null);
            notify!.Invoke(
                viewModel,
                new object?[]
                {
                    prototype,
                    new System.ComponentModel.PropertyChangedEventArgs(nameof(EditorViewModel.HasDocument)),
                });

            TestAssert.Equal(0, viewModel.DocumentTabs.Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static void ReopenAfterClosingAllTabs_ShouldCreateOnlyOneTab()
    {
        var viewModel = CreateViewModel();
        const string documentPath = @"C:\docs\proposal.pdf";

        viewModel.OpenDocument(documentPath);
        viewModel.CloseTab(viewModel.ActiveTab);
        TestAssert.Equal(0, viewModel.DocumentTabs.Count);

        viewModel.OpenDocument(documentPath);

        TestAssert.Equal(1, viewModel.DocumentTabs.Count);
        TestAssert.Equal(documentPath, viewModel.ActiveTab?.FilePath);
    }

    private static void SuppressedPrototypeNotifications_ShouldNotCreateHiddenTabs()
    {
        var viewModel = CreateViewModel();
        var suppressField = typeof(MainWindowViewModel).GetField(
            "_suppressPrototypeAutoTabs",
            BindingFlags.Instance | BindingFlags.NonPublic);
        TestAssert.True(suppressField is not null);

        suppressField!.SetValue(viewModel, true);
        viewModel.Editor.OpenDocument(@"C:\docs\proposal.pdf");

        TestAssert.Equal(0, viewModel.DocumentTabs.Count);
    }

    private static void OpenDocument_ShouldCollapseExistingDuplicatePathTabs()
    {
        var viewModel = CreateViewModel();
        const string documentPath = @"C:\docs\proposal.pdf";

        viewModel.OpenDocument(documentPath);
        var duplicateEditor = TestEditorViewModelFactory.Create();
        duplicateEditor.OpenDocument(documentPath);
        viewModel.DocumentTabs.Add(new DocumentTabViewModel(Guid.NewGuid(), duplicateEditor));
        TestAssert.Equal(1, viewModel.DocumentTabs.Count);

        viewModel.OpenDocument(documentPath);

        TestAssert.Equal(1, viewModel.DocumentTabs.Count);
        TestAssert.Equal(documentPath, viewModel.ActiveTab?.FilePath);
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
            TestAssert.True(viewModel.ActiveTab is not null);
            TestAssert.Same(viewModel.ActiveTab!.Editor, viewModel.CurrentViewModel);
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

    private static void AsyncDocumentCommands_ShouldExposeExecutionGating()
    {
        var viewModel = CreateViewModel();

        TestAssert.True(viewModel.OpenDocumentCommand is AsyncRelayCommand,
            "Document open should use an async command boundary.");
        TestAssert.True(viewModel.NewDocumentCommand is AsyncRelayCommand,
            "New document should use an async command boundary.");
        TestAssert.True(viewModel.OpenDocumentCommand.CanExecute(null));
        TestAssert.True(!viewModel.IsDocumentOperationRunning);
    }

    private static IReadOnlyList<object> GetDocumentTabs(MainWindowViewModel viewModel)
    {
        var property = typeof(MainWindowViewModel).GetProperty("DocumentTabs", BindingFlags.Instance | BindingFlags.Public);
        TestAssert.True(property is not null, "DocumentTabs must exist before tab behavior can be validated.");

        var value = property!.GetValue(viewModel);
        TestAssert.True(value is not null, "DocumentTabs should never be null.");
        TestAssert.True(value is IEnumerable<object>, "DocumentTabs should be enumerable.");

        return ((IEnumerable<object>)value!).ToList();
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
