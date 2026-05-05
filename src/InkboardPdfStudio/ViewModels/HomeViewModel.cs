using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed class HomeViewModel : ObservableObject
{
    private bool _isDetailedRecentFilesView;
    private readonly Action<string> _openFileLocation;
    private readonly IRecentDocumentsService _recentDocumentsService;

    public HomeViewModel(Action<string>? openFileLocation = null, IRecentDocumentsService? recentDocumentsService = null)
    {
        _openFileLocation = openFileLocation ?? OpenFileLocationInExplorer;
        _recentDocumentsService = recentDocumentsService ?? new RecentDocumentsService();
        RecentDocuments = _recentDocumentsService.RecentDocuments;

        ShowCompactRecentFilesViewCommand = new RelayCommand(() => SetRecentFilesView(false));
        ShowDetailedRecentFilesViewCommand = new RelayCommand(() => SetRecentFilesView(true));
        OpenFileLocationCommand = new RelayCommand(OpenFileLocation);
        DeleteRecentDocumentCommand = new RelayCommand(DeleteRecentDocument);
    }

    public ObservableCollection<DocumentCardItem> RecentDocuments { get; }
    public bool IsDetailedRecentFilesView
    {
        get => _isDetailedRecentFilesView;
        private set => SetProperty(ref _isDetailedRecentFilesView, value);
    }

    public RelayCommand ShowCompactRecentFilesViewCommand { get; }
    public RelayCommand ShowDetailedRecentFilesViewCommand { get; }
    public RelayCommand OpenFileLocationCommand { get; }
    public RelayCommand DeleteRecentDocumentCommand { get; }

    public void SetRecentFilesView(bool detailed)
    {
        IsDetailedRecentFilesView = detailed;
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
