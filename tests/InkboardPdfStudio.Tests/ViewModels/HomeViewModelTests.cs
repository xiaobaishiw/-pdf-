using System.IO;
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
        OpenFileLocationCommand_ShouldForwardSelectedDocumentPath();
        SharedRecentDocumentsService_ShouldRefreshTheBoundCollection();
        FolderCommands_ShouldNavigateNestedLibrary();
        ImportDocument_ShouldRefreshTheCurrentFolder();
        ImportDocumentToLibraryRoot_ShouldIgnoreTheCurrentFolder();
        EmptyLibrary_ShouldExposeGuidance();
        SearchWithoutMatches_ShouldExposeSearchGuidance();
    }

    private static void Constructor_ShouldExposeRecentFiles()
    {
        var persistencePath = Path.Combine(Path.GetTempPath(), $"home-recent-{Guid.NewGuid():N}.json");
        var service = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>());
        var viewModel = new HomeViewModel(recentDocumentsService: service);

        TestAssert.Equal(0, viewModel.RecentDocuments.Count);
    }

    private static void OpenFileLocationCommand_ShouldForwardSelectedDocumentPath()
    {
        string? capturedPath = null;
        var viewModel = new HomeViewModel(path => capturedPath = path);
        var document = new DocumentCardItem("budget", "今天 10:05", "PDF", "C:\\docs\\budget.pdf");

        viewModel.OpenFileLocationCommand.Execute(document);

        TestAssert.Equal(document.FilePath, capturedPath);
    }

    private static void SharedRecentDocumentsService_ShouldRefreshTheBoundCollection()
    {
        var persistencePath = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}.json");
        var service = new RecentDocumentsService(persistencePath, Array.Empty<DocumentCardItem>(), () => new DateTimeOffset(2026, 4, 29, 10, 5, 0, TimeSpan.Zero));
        var viewModel = new HomeViewModel(recentDocumentsService: service);
        var document = new PdfDocumentInfo("C:\\docs\\budget.pdf", "budget.pdf", 5, false);

        TestAssert.Equal(0, viewModel.RecentDocuments.Count);

        service.RecordOpened(document);

        TestAssert.Equal(1, viewModel.RecentDocuments.Count);
        TestAssert.Equal("budget.pdf", viewModel.RecentDocuments[0].Title);
        TestAssert.Equal("今天 10:05", viewModel.RecentDocuments[0].OpenedLabel);
    }

    private static void FolderCommands_ShouldNavigateNestedLibrary()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Notebook", "Section"));
        try
        {
            var viewModel = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            TestAssert.Equal(1, viewModel.Folders.Count);
            viewModel.EnterFolderCommand.Execute(viewModel.Folders[0]);
            TestAssert.Equal("Notebook", viewModel.Breadcrumbs[1].Title);
            TestAssert.Equal(1, viewModel.Folders.Count);
            viewModel.EnterFolderCommand.Execute(viewModel.Folders[0]);
            TestAssert.True(viewModel.CanGoBack);
            viewModel.GoBackCommand.Execute(null);
            TestAssert.Equal("Notebook", viewModel.CurrentFolderTitle);
            TestAssert.True(viewModel.CanGoForward);
            viewModel.GoForwardCommand.Execute(null);
            TestAssert.Equal("Section", viewModel.CurrentFolderTitle);
            viewModel.GoToRootCommand.Execute(null);
            TestAssert.Equal("我的文件库", viewModel.Breadcrumbs[0].Title);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void ImportDocument_ShouldRefreshTheCurrentFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Notebook"));
        Directory.CreateDirectory(externalRoot);
        try
        {
            var source = Path.Combine(externalRoot, "lesson.inkboard");
            File.WriteAllText(source, "whiteboard");
            var viewModel = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            viewModel.EnterFolderCommand.Execute(viewModel.Folders[0]);

            var importedPath = viewModel.ImportDocument(source);

            TestAssert.Equal(Path.Combine(root, "Notebook", "lesson.inkboard"), importedPath);
            TestAssert.Equal(1, viewModel.LibraryDocuments.Count);
            TestAssert.Equal("lesson", viewModel.LibraryDocuments[0].Title);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void ImportDocumentToLibraryRoot_ShouldIgnoreTheCurrentFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-library-{Guid.NewGuid():N}");
        var externalRoot = Path.Combine(Path.GetTempPath(), $"external-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Notebook"));
        Directory.CreateDirectory(externalRoot);
        try
        {
            var source = Path.Combine(externalRoot, "lesson.pdf");
            File.WriteAllText(source, "pdf");
            var viewModel = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            viewModel.EnterFolderCommand.Execute(viewModel.Folders[0]);

            var importedPath = viewModel.ImportDocumentToLibraryRoot(source);

            TestAssert.Equal(Path.Combine(root, "lesson.pdf"), importedPath);
            TestAssert.True(
                !File.Exists(Path.Combine(root, "Notebook", "lesson.pdf")),
                "A save-recovery copy must not depend on which library folder is currently open.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(externalRoot)) Directory.Delete(externalRoot, recursive: true);
        }
    }

    private static void EmptyLibrary_ShouldExposeGuidance()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-empty-{Guid.NewGuid():N}");
        try
        {
            var viewModel = new HomeViewModel(libraryService: new DocumentLibraryService(root));

            TestAssert.True(viewModel.IsLibraryEmpty);
            TestAssert.Equal("文件库还是空的", viewModel.LibraryEmptyTitle);
            TestAssert.True(!viewModel.HasLibraryError);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void SearchWithoutMatches_ShouldExposeSearchGuidance()
    {
        var root = Path.Combine(Path.GetTempPath(), $"home-search-{Guid.NewGuid():N}");
        try
        {
            var viewModel = new HomeViewModel(libraryService: new DocumentLibraryService(root));
            viewModel.SearchText = "不存在的关键词";

            TestAssert.True(viewModel.IsLibraryEmpty);
            TestAssert.Equal("没有找到匹配项", viewModel.LibraryEmptyTitle);
            TestAssert.True(viewModel.LibraryEmptyDescription.Contains("清空搜索框", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
