using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly EditorViewModel _editorPrototype;
    private readonly IPdfFileDialogService _fileDialogService;
    private readonly IUnsavedChangesPromptService _promptService;
    private readonly IDocumentSessionStore _sessionStore;
    private object _currentViewModel;
    private DocumentTabViewModel? _activeTab;

    public MainWindowViewModel()
        : this(new RecentDocumentsService())
    {
    }

    public MainWindowViewModel(IRecentDocumentsService recentDocumentsService)
        : this(
            new HomeViewModel(recentDocumentsService: recentDocumentsService),
            new EditorViewModel(),
            new PdfFileDialogService(),
            new MessageBoxUnsavedChangesPromptService(),
            new DocumentSessionStore())
    {
        _editorPrototype.SetRecentDocumentsService(recentDocumentsService);
    }

    public MainWindowViewModel(
        HomeViewModel home,
        EditorViewModel editor,
        IPdfFileDialogService? fileDialogService = null,
        IUnsavedChangesPromptService? promptService = null,
        IDocumentSessionStore? sessionStore = null)
    {
        Home = home;
        _editorPrototype = editor;
        _fileDialogService = fileDialogService ?? new PdfFileDialogService();
        _promptService = promptService ?? new MessageBoxUnsavedChangesPromptService();
        _sessionStore = sessionStore ?? new DocumentSessionStore();
        DocumentTabs = new ObservableCollection<DocumentTabViewModel>();

        OpenEditorCommand = new RelayCommand(OpenEditorCommandExecute);
        OpenPdfCommand = new RelayCommand(OpenPdf);
        BackToHomeCommand = new RelayCommand(BackToHome);
        _currentViewModel = Home;

        DocumentTabs.CollectionChanged += DocumentTabs_CollectionChanged;
        _editorPrototype.PropertyChanged += EditorPrototypeOnPropertyChanged;

        RestoreSession();
    }

    public string WindowTitle => ActiveTab is null
        ? "Inkboard PDF Studio"
        : FormattableString.Invariant($"{ActiveTab.Title} - Inkboard PDF Studio");

    public HomeViewModel Home { get; }
    public EditorViewModel Editor => _editorPrototype;
    public ObservableCollection<DocumentTabViewModel> DocumentTabs { get; }
    public DocumentTabViewModel? ActiveTab
    {
        get => _activeTab;
        private set
        {
            if (ReferenceEquals(_activeTab, value))
            {
                return;
            }

            if (_activeTab is not null)
            {
                _activeTab.PropertyChanged -= ActiveTabOnPropertyChanged;
                _activeTab.IsActive = false;
            }

            if (SetProperty(ref _activeTab, value))
            {
                if (_activeTab is not null)
                {
                    _activeTab.IsActive = true;
                    _activeTab.PropertyChanged += ActiveTabOnPropertyChanged;
                }

                RaisePropertyChanged(nameof(WindowTitle));
                RaisePropertyChanged(nameof(HasOpenTabs));
            }
        }
    }

    public bool HasOpenTabs => DocumentTabs.Count > 0;
    public RelayCommand OpenEditorCommand { get; }
    public RelayCommand OpenPdfCommand { get; }
    public RelayCommand BackToHomeCommand { get; }

    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set
        {
            if (SetProperty(ref _currentViewModel, value))
            {
                RaisePropertyChanged(nameof(WindowTitle));
            }
        }
    }

    private void DocumentTabs_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RaisePropertyChanged(nameof(HasOpenTabs));

        if (DocumentTabs.Count == 0 && ActiveTab is null)
        {
            RaisePropertyChanged(nameof(WindowTitle));
        }
    }

    private void ActiveTabOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == ActiveTab && e.PropertyName is nameof(DocumentTabViewModel.Title) or nameof(DocumentTabViewModel.DisplayTitle))
        {
            RaisePropertyChanged(nameof(WindowTitle));
        }
    }

    private void EditorPrototypeOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not EditorViewModel editor || !editor.HasDocument)
        {
            return;
        }

        if (DocumentTabs.Any(tab => ReferenceEquals(tab.Editor, editor)))
        {
            if (e.PropertyName is nameof(EditorViewModel.DocumentTitle))
            {
                RaisePropertyChanged(nameof(WindowTitle));
            }

            return;
        }

        var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
        DocumentTabs.Add(tab);
        ActivateTab(tab, persistSession: false);
    }

    public void OpenEditor()
    {
        DebugLog.Write("Switching to editor view.");

        if (ActiveTab is not null)
        {
            ActivateTab(ActiveTab);
            return;
        }

        if (DocumentTabs.Count > 0)
        {
            ActivateTab(DocumentTabs[0]);
            return;
        }

        CurrentViewModel = Editor;
    }

    public void OpenPdf()
    {
        try
        {
            var selectedPath = _fileDialogService.PickPdfFile();
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            OpenDocument(selectedPath);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法打开所选 PDF。\n\n{exception.Message}"),
                "打开 PDF",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    public void BackToHome()
    {
        DebugLog.Write("Switching to home view.");

        if (ActiveTab is not null)
        {
            CloseTab(ActiveTab);
            return;
        }

        CurrentViewModel = Home;
    }

    public void OpenDocument(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(path);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法打开所选 PDF。\n\n{exception.Message}"),
                "打开 PDF",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        var existingTab = FindTab(normalizedPath);
        if (existingTab is not null)
        {
            ActivateTab(existingTab);
            PersistSession();
            return;
        }

        var editor = DocumentTabs.Count == 0 ? _editorPrototype : _editorPrototype.CreateDetachedCopy();
        var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
        var previousViewModel = CurrentViewModel;
        var previousActiveTab = ActiveTab;

        DocumentTabs.Add(tab);

        try
        {
            editor.OpenDocument(normalizedPath);
            ActivateTab(tab);
            PersistSession();
        }
        catch (Exception exception)
        {
            DocumentTabs.Remove(tab);
            tab.Dispose();

            if (previousActiveTab is not null && DocumentTabs.Contains(previousActiveTab))
            {
                ActivateTab(previousActiveTab);
            }
            else
            {
                ActiveTab = null;
                CurrentViewModel = previousViewModel;
            }

            MessageBox.Show(
                FormattableString.Invariant($"无法打开所选 PDF。\n\n{exception.Message}"),
                "打开 PDF",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    public void CloseTab(DocumentTabViewModel? tab)
    {
        if (tab is null || !DocumentTabs.Contains(tab))
        {
            return;
        }

        if (!tab.Editor.TryCloseDocument(_promptService))
        {
            return;
        }

        var index = DocumentTabs.IndexOf(tab);
        tab.Editor.RecordCurrentDocumentClosed();

        if (ReferenceEquals(ActiveTab, tab))
        {
            var nextTab = index < DocumentTabs.Count - 1
                ? DocumentTabs[index + 1]
                : index > 0
                    ? DocumentTabs[index - 1]
                    : null;

            ActiveTab = null;
            CurrentViewModel = nextTab is null ? Home : nextTab.Editor;

            if (nextTab is not null)
            {
                ActiveTab = nextTab;
            }
        }

        DocumentTabs.Remove(tab);
        tab.Dispose();

        if (DocumentTabs.Count == 0)
        {
            ActiveTab = null;
            CurrentViewModel = Home;
        }

        PersistSession();
    }

    public bool TryCloseWindow()
    {
        var openTabs = DocumentTabs.ToArray();
        foreach (var tab in openTabs)
        {
            if (!tab.Editor.TryCloseDocument(_promptService))
            {
                return false;
            }
        }

        foreach (var tab in openTabs)
        {
            tab.Editor.RecordCurrentDocumentClosed();
        }

        return true;
    }

    public void ActivateTab(DocumentTabViewModel? tab)
    {
        if (tab is null)
        {
            ActiveTab = null;
            CurrentViewModel = Home;
            return;
        }

        if (!DocumentTabs.Contains(tab))
        {
            return;
        }

        ActiveTab = tab;
        CurrentViewModel = tab.Editor;
        PersistSession();
    }

    private void OpenEditorCommandExecute(object? parameter)
    {
        if (parameter is DocumentCardItem documentCard && !string.IsNullOrWhiteSpace(documentCard.FilePath))
        {
            OpenDocument(documentCard.FilePath);
            return;
        }

        if (parameter is string path && !string.IsNullOrWhiteSpace(path))
        {
            OpenDocument(path);
            return;
        }

        OpenEditor();
    }

    private DocumentTabViewModel? FindTab(string normalizedPath)
        => DocumentTabs.FirstOrDefault(tab => PathsEqual(tab.FilePath, normalizedPath));

    private void ActivateTab(DocumentTabViewModel tab, bool persistSession = true)
    {
        ActiveTab = tab;
        CurrentViewModel = tab.Editor;

        if (persistSession)
        {
            PersistSession();
        }
    }

    private void RestoreSession()
    {
        var snapshot = _sessionStore.Load();
        if (snapshot is null || snapshot.OpenDocumentPaths.Count == 0)
        {
            CurrentViewModel = Home;
            return;
        }

        var activePath = NormalizePathOrNull(snapshot.ActiveDocumentPath);
        var restoredTabs = new List<DocumentTabViewModel>();

        foreach (var documentPath in snapshot.OpenDocumentPaths
                     .Select(NormalizePathOrNull)
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var editor = _editorPrototype.CreateDetachedCopy();
            var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
            DocumentTabs.Add(tab);

            try
            {
                editor.OpenDocument(documentPath!);
                restoredTabs.Add(tab);
            }
            catch (Exception exception)
            {
                DocumentTabs.Remove(tab);
                tab.Dispose();
                DebugLog.WriteException(FormattableString.Invariant($"Restoring document session failed for {documentPath}"), exception);
            }
        }

        if (restoredTabs.Count == 0)
        {
            CurrentViewModel = Home;
            return;
        }

        var tabToActivate = !string.IsNullOrWhiteSpace(activePath)
            ? restoredTabs.FirstOrDefault(tab => PathsEqual(tab.FilePath, activePath))
            : null;

        ActivateTab(tabToActivate ?? restoredTabs[^1], persistSession: false);
        PersistSession();
    }

    private void PersistSession()
    {
        try
        {
            var paths = DocumentTabs
                .Select(tab => tab.FilePath)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            _sessionStore.Save(new DocumentTabSessionSnapshot(paths, ActiveTab?.FilePath));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Document session save failed", exception);
        }
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static string? NormalizePathOrNull(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }
}
