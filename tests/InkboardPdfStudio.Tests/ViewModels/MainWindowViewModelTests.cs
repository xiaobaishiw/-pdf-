using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class MainWindowViewModelTests
{
    public static void Run()
    {
        Constructor_ShouldStartOnHomeView();
        OpenEditor_ShouldSwitchToEditorView();
        BackToHome_ShouldRefreshTheRecentFilesList();
        ThemeToggleToolTip_ShouldMentionTheShortcut();
        OpenEditorCommand_ShouldImportAnExternalDocumentIntoTheCurrentFolder();
        OpenEditorCommand_ShouldReuseImportedTabWhenTheOriginalExternalPathIsOpenedAgain();
        OpenEditorCommand_ShouldReuseTheExistingTabForALibraryDocumentOutsideTheCurrentFolder();
        LibraryDocumentManagement_ShouldProtectOpenDocuments();
    }

    private static void Constructor_ShouldStartOnHomeView()
    {
        var viewModel = new MainWindowViewModel(new HomeViewModel(), TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

        TestAssert.Same(viewModel.Home, viewModel.CurrentViewModel);
    }

    private static void OpenEditor_ShouldSwitchToEditorView()
    {
        var viewModel = new MainWindowViewModel(new HomeViewModel(), TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

        viewModel.OpenEditor();

        TestAssert.Same(viewModel.Editor, viewModel.CurrentViewModel);
    }

    private static void ThemeToggleToolTip_ShouldMentionTheShortcut()
    {
        var viewModel = new MainWindowViewModel(new HomeViewModel(), TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

        TestAssert.True(
            viewModel.ThemeToggleToolTip.Contains("Ctrl+Shift+L", StringComparison.Ordinal),
            "The compact, icon-only theme toggle should advertise its keyboard shortcut in the tooltip.");
        TestAssert.True(
            viewModel.ThemeToggleToolTip.Contains(viewModel.ThemeModeLabel, StringComparison.Ordinal),
            "The tooltip should still surface the active theme mode.");
    }

    private static void BackToHome_ShouldRefreshTheRecentFilesList()
    {
        var times = new[]
        {
            new DateTimeOffset(2026, 4, 29, 9, 20, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 4, 29, 9, 35, 0, TimeSpan.Zero),
        };
        var index = 0;
        var persistencePath = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}.json");
        var recentDocumentsService = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>(), () => times[Math.Min(index, times.Length - 1)]);
        var home = new HomeViewModel(recentDocumentsService: recentDocumentsService);
        var editor = TestEditorViewModelFactory.Create();
        editor.SetRecentDocumentsService(recentDocumentsService);
        var viewModel = new MainWindowViewModel(home, editor, sessionStore: new EmptyDocumentSessionStore());

        editor.OpenDocument("C:\\docs\\proposal.pdf");
        index++;

        TestAssert.Equal(1, home.RecentDocuments.Count);
        TestAssert.Equal("proposal.pdf", home.RecentDocuments[0].Title);
        TestAssert.Equal("今天 09:20", home.RecentDocuments[0].OpenedLabel);

        viewModel.BackToHome();

        TestAssert.Equal(1, home.RecentDocuments.Count);
        TestAssert.Equal("proposal.pdf", home.RecentDocuments[0].Title);
        TestAssert.Equal("今天 09:35", home.RecentDocuments[0].OpenedLabel);
    }

    private static void OpenEditorCommand_ShouldImportAnExternalDocumentIntoTheCurrentFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(externalRoot);
        try
        {
            var source = Path.Combine(externalRoot, "proposal.pdf");
            File.WriteAllText(source, "external document");
            var home = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            var viewModel = new MainWindowViewModel(home, TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

            viewModel.OpenEditorCommand.Execute(source);

            TestAssert.True(
                SpinWait.SpinUntil(() => !viewModel.OpenEditorCommand.IsExecuting, TimeSpan.FromSeconds(5)),
                "Opening the document did not complete in time.");
            var importedPath = Path.Combine(root, "proposal.pdf");
            TestAssert.Equal(importedPath, viewModel.ActiveTab?.FilePath);
            TestAssert.Equal(1, viewModel.DocumentTabs.Count);
            TestAssert.Equal("external document", File.ReadAllText(importedPath));
            TestAssert.Equal(1, home.LibraryDocuments.Count);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void OpenEditorCommand_ShouldReuseImportedTabWhenTheOriginalExternalPathIsOpenedAgain()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(externalRoot);
        try
        {
            var source = Path.Combine(externalRoot, "未命名白板.inkboard");
            new WhiteboardDocumentService().Create(source);
            var home = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            var viewModel = new MainWindowViewModel(home, TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

            viewModel.OpenEditorCommand.Execute(source);
            TestAssert.True(
                SpinWait.SpinUntil(() => !viewModel.OpenEditorCommand.IsExecuting, TimeSpan.FromSeconds(5)),
                "Opening the external document did not complete in time.");

            var importedPath = Path.Combine(root, "未命名白板.inkboard");
            TestAssert.Equal(importedPath, viewModel.ActiveTab?.FilePath);
            TestAssert.Equal(1, viewModel.DocumentTabs.Count);

            viewModel.OpenEditorCommand.Execute(source);
            TestAssert.True(
                SpinWait.SpinUntil(() => !viewModel.OpenEditorCommand.IsExecuting, TimeSpan.FromSeconds(5)),
                "Reopening the original external path did not complete in time.");

            TestAssert.Equal(importedPath, viewModel.ActiveTab?.FilePath);
            TestAssert.Equal(1, viewModel.DocumentTabs.Count);
            TestAssert.Equal(1, home.LibraryDocuments.Count);
            TestAssert.True(
                !File.Exists(Path.Combine(root, "未命名白板 (2).inkboard")),
                "Reopening the original external file must reuse the library-backed tab instead of importing a duplicate.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void OpenEditorCommand_ShouldReuseTheExistingTabForALibraryDocumentOutsideTheCurrentFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        var folder = Path.Combine(root, "Projects");
        Directory.CreateDirectory(folder);
        try
        {
            var documentPath = Path.Combine(folder, "proposal.pdf");
            File.WriteAllText(documentPath, "library document");
            var home = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            var viewModel = new MainWindowViewModel(home, TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());

            viewModel.OpenEditorCommand.Execute(documentPath);
            TestAssert.True(
                SpinWait.SpinUntil(() => !viewModel.OpenEditorCommand.IsExecuting, TimeSpan.FromSeconds(5)),
                "Opening the library document did not complete in time.");
            viewModel.OpenEditorCommand.Execute(documentPath);
            TestAssert.True(
                SpinWait.SpinUntil(() => !viewModel.OpenEditorCommand.IsExecuting, TimeSpan.FromSeconds(5)),
                "Reopening the library document did not complete in time.");

            TestAssert.Equal(documentPath, viewModel.ActiveTab?.FilePath);
            TestAssert.Equal(1, viewModel.DocumentTabs.Count);
            TestAssert.True(
                !File.Exists(Path.Combine(root, "proposal.pdf")),
                "Opening a document from a subfolder must not copy it to the current folder before reusing its tab.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void LibraryDocumentManagement_ShouldProtectOpenDocuments()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var documentPath = Path.Combine(root, "open.pdf");
            File.WriteAllText(documentPath, "open document");
            var home = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            var viewModel = new MainWindowViewModel(home, TestEditorViewModelFactory.Create(), sessionStore: new EmptyDocumentSessionStore());
            viewModel.OpenDocumentAsync(documentPath).GetAwaiter().GetResult();

            var document = home.LibraryDocuments.Single();
            var blocked = false;
            try
            {
                viewModel.DeleteLibraryDocument(document);
            }
            catch (InvalidOperationException)
            {
                blocked = true;
            }

            TestAssert.True(blocked, "Document management must not invalidate an open document tab.");
            TestAssert.True(File.Exists(documentPath));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class EmptyDocumentSessionStore : IDocumentSessionStore
    {
        public DocumentTabSessionSnapshot? Load() => null;

        public void Save(DocumentTabSessionSnapshot snapshot)
        {
        }
    }
}
