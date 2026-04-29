using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Tests;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class HomeViewModelTests
{
    public static void Run()
    {
        Constructor_ShouldExposeRecentFiles();
        SetRecentFilesView_ShouldSwitchBetweenCompactAndDetailedModes();
        OpenFileLocationCommand_ShouldForwardSelectedDocumentPath();
        SharedRecentDocumentsService_ShouldRefreshTheBoundCollection();
    }

    private static void Constructor_ShouldExposeRecentFiles()
    {
        var viewModel = new HomeViewModel();

        TestAssert.NotEmpty(viewModel.RecentDocuments);
        TestAssert.True(!viewModel.IsDetailedRecentFilesView);
    }

    private static void SetRecentFilesView_ShouldSwitchBetweenCompactAndDetailedModes()
    {
        var viewModel = new HomeViewModel();

        viewModel.SetRecentFilesView(true);
        TestAssert.True(viewModel.IsDetailedRecentFilesView);

        viewModel.SetRecentFilesView(false);
        TestAssert.True(!viewModel.IsDetailedRecentFilesView);
    }

    private static void OpenFileLocationCommand_ShouldForwardSelectedDocumentPath()
    {
        string? capturedPath = null;
        var viewModel = new HomeViewModel(path => capturedPath = path);
        var document = viewModel.RecentDocuments[0];

        viewModel.OpenFileLocationCommand.Execute(document);

        TestAssert.Equal(document.FilePath, capturedPath);
    }

    private static void SharedRecentDocumentsService_ShouldRefreshTheBoundCollection()
    {
        var service = new RecentDocumentsService(Array.Empty<DocumentCardItem>(), () => new DateTimeOffset(2026, 4, 29, 10, 5, 0, TimeSpan.Zero));
        var viewModel = new HomeViewModel(recentDocumentsService: service);
        var document = new PdfDocumentInfo("C:\\docs\\budget.pdf", "budget.pdf", 5, false);

        TestAssert.Equal(0, viewModel.RecentDocuments.Count);

        service.RecordOpened(document);

        TestAssert.Equal(1, viewModel.RecentDocuments.Count);
        TestAssert.Equal("budget.pdf", viewModel.RecentDocuments[0].Title);
        TestAssert.Equal("今天 10:05", viewModel.RecentDocuments[0].OpenedLabel);
    }
}
