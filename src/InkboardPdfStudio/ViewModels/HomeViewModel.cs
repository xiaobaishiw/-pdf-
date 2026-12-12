using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed class HomeViewModel : ObservableObject
{
    private bool _isRecentCardView;
    private bool _isDetailedLibraryView;
    private string _currentFolderPath = string.Empty;
    private string _searchText = string.Empty;
    private string _libraryErrorMessage = string.Empty;
    private readonly List<string> _folderHistory = [];
    private int _folderHistoryIndex;
    private readonly Action<string> _openFileLocation;
    private readonly IRecentDocumentsService _recentDocumentsService;
    private readonly DocumentLibraryService _libraryService;

    public HomeViewModel(Action<string>? openFileLocation = null, IRecentDocumentsService? recentDocumentsService = null, DocumentLibraryService? libraryService = null)
    {
        _openFileLocation = openFileLocation ?? OpenFileLocationInExplorer;
        _recentDocumentsService = recentDocumentsService ?? new RecentDocumentsService();
        _libraryService = libraryService ?? new DocumentLibraryService();
        RecentDocuments = _recentDocumentsService.RecentDocuments;
        RecentDocuments.CollectionChanged += (_, _) =>
        {
            RaisePropertyChanged(nameof(RecentDocumentsCountLabel));
            RaisePropertyChanged(nameof(HasRecentDocuments));
        };
        Folders = new ObservableCollection<FolderCardItem>();
        LibraryDocuments = new ObservableCollection<DocumentCardItem>();
        Breadcrumbs = new ObservableCollection<LibraryBreadcrumbItem>();
        _folderHistory.Add(_libraryService.RootPath);
        _folderHistoryIndex = 0;

        CloseRecentFilesCommand = new RelayCommand(() => { });
        ShowRecentListViewCommand = new RelayCommand(() => IsRecentCardView = false);
        ShowRecentCardViewCommand = new RelayCommand(() => IsRecentCardView = true);
        ShowLibraryCardViewCommand = new RelayCommand(() => IsDetailedLibraryView = false);
        ShowLibraryDetailViewCommand = new RelayCommand(() => IsDetailedLibraryView = true);
        GoToRootCommand = new RelayCommand(() => NavigateToFolder(null));
        GoToParentCommand = new RelayCommand(GoToParent);
        GoBackCommand = new RelayCommand(GoBack, () => CanGoBack);
        GoForwardCommand = new RelayCommand(GoForward, () => CanGoForward);
        EnterFolderCommand = new RelayCommand(EnterFolder);
        GoToBreadcrumbCommand = new RelayCommand(GoToBreadcrumb);
        NewFolderCommand = new RelayCommand(CreateDefaultFolder);
        OpenFileLocationCommand = new RelayCommand(OpenFileLocation);
        DeleteRecentDocumentCommand = new RelayCommand(DeleteRecentDocument);
        RefreshLibraryCommand = new RelayCommand(RefreshLibrary);
        DismissLibraryErrorCommand = new RelayCommand(() => LibraryErrorMessage = string.Empty);
        RefreshLibrary();
    }

    public ObservableCollection<DocumentCardItem> RecentDocuments { get; }
    public ObservableCollection<FolderCardItem> Folders { get; }
    public ObservableCollection<DocumentCardItem> LibraryDocuments { get; }
    public ObservableCollection<LibraryBreadcrumbItem> Breadcrumbs { get; }
    public string LibraryRootPath => _libraryService.RootPath;
    public string CurrentFolderPath => string.IsNullOrWhiteSpace(_currentFolderPath) ? _libraryService.RootPath : _currentFolderPath;
    public string CurrentFolderTitle => string.IsNullOrWhiteSpace(_currentFolderPath) ? "我的文件库" : Path.GetFileName(_currentFolderPath);
    public string RecentDocumentsCountLabel => FormattableString.Invariant($"最近文件（{RecentDocuments.Count}）");
    public bool HasRecentDocuments => RecentDocuments.Count > 0;
    public bool HasLibraryError => !string.IsNullOrWhiteSpace(LibraryErrorMessage);
    public bool IsLibraryEmpty => !HasLibraryError && Folders.Count == 0 && LibraryDocuments.Count == 0;
    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);
    public string LibraryEmptyTitle => HasSearchText ? "没有找到匹配项" : "文件库还是空的";
    public string LibraryEmptyDescription => HasSearchText
        ? "试试其他关键词，或清空搜索框查看全部内容。"
        : "打开一个 PDF，或新建文档和文件夹开始整理。";
    public string LibraryErrorMessage
    {
        get => _libraryErrorMessage;
        private set
        {
            if (SetProperty(ref _libraryErrorMessage, value))
            {
                RaisePropertyChanged(nameof(HasLibraryError));
                RaisePropertyChanged(nameof(IsLibraryEmpty));
            }
        }
    }
    public bool CanGoBack => _folderHistoryIndex > 0;
    public bool CanGoForward => _folderHistoryIndex >= 0 && _folderHistoryIndex < _folderHistory.Count - 1;
    public bool IsRecentCardView
    {
        get => _isRecentCardView;
        private set => SetProperty(ref _isRecentCardView, value);
    }
    public bool IsDetailedLibraryView
    {
        get => _isDetailedLibraryView;
        private set => SetProperty(ref _isDetailedLibraryView, value);
    }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                RaisePropertyChanged(nameof(HasSearchText));
                RaisePropertyChanged(nameof(LibraryEmptyTitle));
                RaisePropertyChanged(nameof(LibraryEmptyDescription));
                RefreshLibrary();
            }
        }
    }
    public RelayCommand CloseRecentFilesCommand { get; }
    public RelayCommand ShowRecentListViewCommand { get; }
    public RelayCommand ShowRecentCardViewCommand { get; }
    public RelayCommand ShowLibraryCardViewCommand { get; }
    public RelayCommand ShowLibraryDetailViewCommand { get; }
    public RelayCommand GoToRootCommand { get; }
    public RelayCommand GoToParentCommand { get; }
    public RelayCommand GoBackCommand { get; }
    public RelayCommand GoForwardCommand { get; }
    public RelayCommand EnterFolderCommand { get; }
    public RelayCommand GoToBreadcrumbCommand { get; }
    public RelayCommand NewFolderCommand { get; }
    public RelayCommand OpenFileLocationCommand { get; }
    public RelayCommand DeleteRecentDocumentCommand { get; }
    public RelayCommand RefreshLibraryCommand { get; }
    public RelayCommand DismissLibraryErrorCommand { get; }

    public void CreateFolder(string name)
    {
        _libraryService.CreateFolder(CurrentFolderPath, name);
        RefreshLibrary();
    }

    public void CreateChildFolder(FolderCardItem parent, string name)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _libraryService.CreateFolder(parent.FilePath, name);
        RefreshLibrary();
    }

    public string CreateChildFolderAndReturn(string? parentPath, string name)
    {
        var newFolderPath = _libraryService.CreateFolder(parentPath, name);
        RefreshLibrary();
        return newFolderPath;
    }

    public void RenameFolder(FolderCardItem folder, string newName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _libraryService.RenameFolder(folder.FilePath, newName);
        RefreshLibrary();
    }

    public void SetFolderColor(FolderCardItem folder, string colorHex)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _libraryService.SetFolderColor(folder.FilePath, colorHex);
        RefreshLibrary();
    }

    public void SetDocumentCardColor(DocumentCardItem document, string colorHex)
    {
        ArgumentNullException.ThrowIfNull(document);
        _libraryService.SetDocumentCardColor(document.FilePath, colorHex);
        RefreshLibrary();
    }

    public IReadOnlyList<FolderMoveTargetItem> GetMoveTargets(FolderCardItem folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return _libraryService.GetMoveTargets(folder.FilePath);
    }

    public string GetCurrentBreadcrumb()
    {
        if (Breadcrumbs.Count == 0)
        {
            return "根目录";
        }

        return string.Join(" / ", Breadcrumbs.Select(b => b.Title));
    }

    /// <summary>设置文件夹卡片文字色；null/空 = 回到按背景亮度自动适配（亮底黑字）。</summary>
    public void SetFolderTextColor(FolderCardItem folder, string? colorHex)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _libraryService.SetFolderTextColor(folder.FilePath, colorHex);
        RefreshLibrary();
    }

    public void MoveFolder(FolderCardItem folder, FolderMoveTargetItem target, bool navigateToTarget = false)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(target);
        _libraryService.MoveFolder(folder.FilePath, target.FolderPath);
        
        if (navigateToTarget && !target.IsRoot)
        {
            // 导航到目标文件夹
            NavigateToFolder(target.FolderPath);
        }
        else
        {
            RefreshLibrary();
        }
    }

    public void DeleteEmptyFolder(FolderCardItem folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _libraryService.DeleteEmptyFolder(folder.FilePath);
        RefreshLibrary();
    }

    public void OpenFolderLocation(FolderCardItem folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _openFileLocation(folder.FilePath);
    }

    public IReadOnlyList<FolderMoveTargetItem> GetDocumentMoveTargets(DocumentCardItem document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _libraryService.GetDocumentMoveTargets(document.FilePath);
    }

    public string RenameDocument(DocumentCardItem document, string newTitle)
    {
        ArgumentNullException.ThrowIfNull(document);
        var renamedPath = _libraryService.RenameDocument(document.FilePath, newTitle);
        _recentDocumentsService.ReplaceDocumentPath(document.FilePath, renamedPath, Path.GetFileNameWithoutExtension(renamedPath));
        RefreshLibrary();
        return renamedPath;
    }

    public string MoveDocument(DocumentCardItem document, FolderMoveTargetItem target, bool navigateToTarget = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);
        var movedPath = _libraryService.MoveDocument(document.FilePath, target.FolderPath);
        _recentDocumentsService.ReplaceDocumentPath(document.FilePath, movedPath, Path.GetFileNameWithoutExtension(movedPath));
        
        if (navigateToTarget && !target.IsRoot)
        {
            // 导航到目标文件夹
            NavigateToFolder(target.FolderPath);
        }
        else
        {
            RefreshLibrary();
        }
        
        return movedPath;
    }

    public void DeleteDocument(DocumentCardItem document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _libraryService.DeleteDocument(document.FilePath);
        _recentDocumentsService.RemoveDocument(document.FilePath);
        RefreshLibrary();
    }

    public void OpenDocumentLocation(DocumentCardItem document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _openFileLocation(document.FilePath);
    }

    public string ImportDocument(string sourcePath)
    {
        var importedPath = _libraryService.ImportDocument(sourcePath, CurrentFolderPath);
        RefreshLibrary();
        return importedPath;
    }

    /// <summary>
    /// 把文档复制到文件库根目录，但不刷新界面。保存遇到只读位置时会在后台线程调用，
    /// 由调用方在 UI 线程刷新文件库。
    /// </summary>
    public string ImportDocumentToLibraryRoot(string sourcePath)
        => _libraryService.ImportDocument(sourcePath, targetFolderPath: null);

    public void RefreshLibrary()
    {
        try
        {
            var folders = _libraryService.GetFolders(_currentFolderPath);
            var documents = _libraryService.GetDocuments(_currentFolderPath);
            if (!string.IsNullOrWhiteSpace(_searchText))
            {
                folders = folders.Where(folder => folder.Title.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)).ToArray();
                documents = documents.Where(document => document.Title.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            }

            Folders.Clear();
            foreach (var folder in folders) Folders.Add(folder);
            LibraryDocuments.Clear();
            foreach (var document in documents) LibraryDocuments.Add(document);
            Breadcrumbs.Clear();
            Breadcrumbs.Add(new LibraryBreadcrumbItem("我的文件库", _libraryService.RootPath));
            if (!string.IsNullOrWhiteSpace(_currentFolderPath))
            {
                var relative = Path.GetRelativePath(_libraryService.RootPath, _currentFolderPath);
                var accumulated = _libraryService.RootPath;
                foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    accumulated = Path.Combine(accumulated, segment);
                    Breadcrumbs.Add(new LibraryBreadcrumbItem(segment, accumulated));
                }
            }
            RaisePropertyChanged(nameof(CurrentFolderTitle));
            RaisePropertyChanged(nameof(IsLibraryEmpty));
            LibraryErrorMessage = string.Empty;
        }
        catch (Exception exception)
        {
            // Preserve the last good listing so a transient file-system error
            // does not look like an empty library.
            LibraryErrorMessage = $"无法刷新当前文件夹：{exception.Message}";
        }
    }

    private void EnterFolder(object? parameter)
    {
        if (parameter is FolderCardItem folder && !string.IsNullOrWhiteSpace(folder.FilePath))
        {
            NavigateToFolder(folder.FilePath);
        }
    }

    private void GoToBreadcrumb(object? parameter)
    {
        if (parameter is LibraryBreadcrumbItem breadcrumb)
        {
            NavigateToFolder(string.Equals(breadcrumb.FolderPath, _libraryService.RootPath, StringComparison.OrdinalIgnoreCase) ? null : breadcrumb.FolderPath);
        }
    }

    private void NavigateToFolder(string? folderPath)
    {
        var targetPath = string.IsNullOrWhiteSpace(folderPath) ? _libraryService.RootPath : Path.GetFullPath(folderPath);
        if (string.Equals(targetPath, CurrentFolderPath, StringComparison.OrdinalIgnoreCase))
        {
            RefreshLibrary();
            return;
        }

        if (_folderHistoryIndex < _folderHistory.Count - 1)
        {
            _folderHistory.RemoveRange(_folderHistoryIndex + 1, _folderHistory.Count - _folderHistoryIndex - 1);
        }

        _folderHistory.Add(targetPath);
        _folderHistoryIndex = _folderHistory.Count - 1;
        _currentFolderPath = string.Equals(targetPath, _libraryService.RootPath, StringComparison.OrdinalIgnoreCase) ? string.Empty : targetPath;
        RefreshLibrary();
        RefreshNavigationState();
    }

    private void GoBack()
        => NavigateHistory(_folderHistoryIndex - 1);

    private void GoForward()
        => NavigateHistory(_folderHistoryIndex + 1);

    private void NavigateHistory(int targetIndex)
    {
        if (targetIndex < 0 || targetIndex >= _folderHistory.Count)
        {
            return;
        }

        var targetPath = _folderHistory[targetIndex];
        if (!Directory.Exists(targetPath))
        {
            return;
        }

        _folderHistoryIndex = targetIndex;
        _currentFolderPath = string.Equals(targetPath, _libraryService.RootPath, StringComparison.OrdinalIgnoreCase) ? string.Empty : targetPath;
        RefreshLibrary();
        RefreshNavigationState();
    }

    private void RefreshNavigationState()
    {
        RaisePropertyChanged(nameof(CanGoBack));
        RaisePropertyChanged(nameof(CanGoForward));
        GoBackCommand.RaiseCanExecuteChanged();
        GoForwardCommand.RaiseCanExecuteChanged();
    }

    private void GoToParent()
    {
        if (string.Equals(CurrentFolderPath, _libraryService.RootPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var parent = Directory.GetParent(CurrentFolderPath)?.FullName;
        NavigateToFolder(string.Equals(parent, _libraryService.RootPath, StringComparison.OrdinalIgnoreCase) ? null : parent);
    }

    private void CreateDefaultFolder()
    {
        try
        {
            var baseName = "新建文件夹";
            var name = baseName;
            var index = 2;
            while (Directory.Exists(Path.Combine(string.IsNullOrWhiteSpace(_currentFolderPath) ? _libraryService.RootPath : _currentFolderPath, name)))
            {
                name = $"{baseName} {index++}";
            }

            CreateFolder(name);
        }
        catch (Exception exception)
        {
            LibraryErrorMessage = $"无法创建文件夹：{exception.Message}";
        }
    }

    private void OpenFileLocation(object? parameter)
    {
        if (parameter is not DocumentCardItem document || string.IsNullOrWhiteSpace(document.FilePath))
        {
            return;
        }

        _openFileLocation(document.FilePath);
    }

    private void DeleteRecentDocument(object? parameter)
    {
        if (parameter is not DocumentCardItem document || string.IsNullOrWhiteSpace(document.FilePath))
        {
            return;
        }

        _recentDocumentsService.RemoveDocument(document.FilePath);
    }

    private static void OpenFileLocationInExplorer(string filePath)
    {
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var targetPath = File.Exists(fullPath)
                ? fullPath
                : Directory.Exists(fullPath)
                    ? fullPath
                    : Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory;

            var arguments = File.Exists(fullPath)
                ? $"/select,\"{fullPath}\""
                : $"\"{targetPath}\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = arguments,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Best effort only.
        }
    }
}
