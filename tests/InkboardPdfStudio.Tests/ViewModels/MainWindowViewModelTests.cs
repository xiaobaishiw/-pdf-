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

    private static void BackToHome_ShouldRefreshTheRecentFilesList()
    {
        var times = new[]
        {
            new DateTimeOffset(2026, 4, 29, 9, 20, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 4, 29, 9, 35, 0, TimeSpan.Zero),
        };
        var index = 0;
        var recentDocumentsService = new RecentDocumentsService(Array.Empty<DocumentCardItem>(), () => times[Math.Min(index, times.Length - 1)]);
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

    private sealed class EmptyDocumentSessionStore : IDocumentSessionStore
    {
        public DocumentTabSessionSnapshot? Load() => null;

        public void Save(DocumentTabSessionSnapshot snapshot)
        {
        }
    }
}
