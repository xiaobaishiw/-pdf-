using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public enum SaveFeedbackState { None, Saving, Saved, NewChanges }

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly EditorViewModel _editorPrototype;
    private readonly IPdfFileDialogService _fileDialogService;
    private readonly IUnsavedChangesPromptService _promptService;
    private readonly IDocumentSessionStore _sessionStore;
    private readonly IWhiteboardDocumentService _whiteboardDocumentService;
    private readonly IPdfDocumentCreationService _pdfDocumentCreationService;
    private object _currentViewModel;
    private DocumentTabViewModel? _activeTab;
    private EditorViewModel? _savingEditor;
    private SaveFeedbackState _saveFeedback;
    private bool _commandStatesDirty;
    private bool _isRestoringSession;
    private bool _isDocumentOperationRunning;
    private bool _suppressPrototypeAutoTabs;
    private bool _isNormalizingDocumentTabs;
    private readonly SemaphoreSlim _documentOperationGate = new(1, 1);
    private readonly SemaphoreSlim _openDocumentGate = new(1, 1);
    private readonly Dictionary<string, string> _documentPathAliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(DocumentTabViewModel Tab, string Path)> _pendingSessionTabs = new();
    // 会话恢复时只加载当前标签页；其余标签在这里登记路径，用户第一次切换过去时才读取文档。
    private readonly Dictionary<DocumentTabViewModel, string> _lazyTabLoads = new();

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
        _whiteboardDocumentService = new WhiteboardDocumentService();
        _pdfDocumentCreationService = new PdfDocumentCreationService();
        DocumentTabs = new ObservableCollection<DocumentTabViewModel>();

        // 微信/QQ 接收目录、只读介质等位置无法写回原文件：保存时改为写入文档库副本。
        _editorPrototype.InaccessibleDocumentRelocator = RelocateInaccessibleDocument;
        _editorPrototype.DocumentRelocatedCallback = HandleDocumentRelocated;

        OpenEditorCommand = new AsyncRelayCommand(
            parameter => RunDocumentOperationAsync(() => OpenEditorCommandExecuteAsync(parameter)),
            CanStartDocumentOperation,
            HandleAsyncCommandError);
        OpenPdfCommand = new AsyncRelayCommand(
            () => RunDocumentOperationAsync(OpenPdfAsync),
            CanStartDocumentOperation,
            HandleAsyncCommandError);
        OpenDocumentCommand = new AsyncRelayCommand(
            () => RunDocumentOperationAsync(OpenDocumentFromDialogAsync),
            CanStartDocumentOperation,
            HandleAsyncCommandError);
        NewWhiteboardCommand = new AsyncRelayCommand(
            () => RunDocumentOperationAsync(NewWhiteboardAsync),
            CanStartDocumentOperation,
            HandleAsyncCommandError);
        NewDocumentCommand = new AsyncRelayCommand(
            () => RunDocumentOperationAsync(NewDocumentAsync),
            CanStartDocumentOperation,
            HandleAsyncCommandError);
        BackToHomeCommand = new RelayCommand(BackToHome);
        GoHomeCommand = new RelayCommand(GoHome);
        _editorPrototype.GoHomeCommand = GoHomeCommand;
        NextTabCommand = new RelayCommand(_ => SelectNextTab());
        PreviousTabCommand = new RelayCommand(_ => SelectPreviousTab());
        ActivateTabCommand = new RelayCommand(ActivateTabByIndex);
        SaveActiveDocumentCommand = new AsyncRelayCommand(
            SaveActiveDocumentAsync,
            () => ActiveTab?.Editor.HasDocument == true && ActiveTab.Editor.IsSaving != true,
            HandleSaveFailure);
        CopyActiveSelectionCommand = new RelayCommand(CopyActiveSelection, () => ActiveTab?.Editor.HasDocument == true);
        PasteImageCommand = new RelayCommand(
            PasteImage,
            CanPasteImage);
        CycleThemeModeCommand = new RelayCommand(() => ThemeManager.Shared.CycleMode());
        ThemeManager.Shared.ThemeChanged += ThemeManagerOnThemeChanged;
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
                _activeTab.Editor.ShareThicknessPresets(DocumentTabs.Select(tab => tab.Editor));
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
                RefreshCommandStates();
            }
        }
    }

    public SaveFeedbackState SaveFeedback
    {
        get => _saveFeedback;
        private set => SetProperty(ref _saveFeedback, value);
    }

    public bool HasOpenTabs => DocumentTabs.Count > 0;
    public bool IsRestoringSession
    {
        get => _isRestoringSession;
        private set => SetProperty(ref _isRestoringSession, value);
    }
    public bool IsDocumentOperationRunning
    {
        get => _isDocumentOperationRunning;
        private set
        {
            if (SetProperty(ref _isDocumentOperationRunning, value))
            {
                OpenEditorCommand.RaiseCanExecuteChanged();
                OpenPdfCommand.RaiseCanExecuteChanged();
                OpenDocumentCommand.RaiseCanExecuteChanged();
                NewWhiteboardCommand.RaiseCanExecuteChanged();
                NewDocumentCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public AsyncRelayCommand OpenEditorCommand { get; }
    public AsyncRelayCommand OpenPdfCommand { get; }
    public AsyncRelayCommand OpenDocumentCommand { get; }
    public AsyncRelayCommand NewWhiteboardCommand { get; }
    public AsyncRelayCommand NewDocumentCommand { get; }
    public RelayCommand BackToHomeCommand { get; }
    public RelayCommand GoHomeCommand { get; }
    public RelayCommand NextTabCommand { get; }
    public RelayCommand PreviousTabCommand { get; }
    public RelayCommand ActivateTabCommand { get; }
    public AsyncRelayCommand SaveActiveDocumentCommand { get; }
    public RelayCommand CopyActiveSelectionCommand { get; }
    public RelayCommand PasteImageCommand { get; }
    public RelayCommand CycleThemeModeCommand { get; }

    public string ThemeModeLabel => ThemeManager.Shared.ModeLabel;
    public string ThemeToggleGlyph => ThemeManager.Shared.ToggleGlyph;
    public string ThemeToggleToolTip => FormattableString.Invariant($"界面主题：{ThemeModeLabel}（点击或 Ctrl+Shift+L 切换）");

    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set
        {
            if (SetProperty(ref _currentViewModel, value))
            {
                // Never carry a completion notice over to a different tab or the library.
                SaveFeedback = ReferenceEquals(value, _savingEditor) ? SaveFeedbackState.Saving : SaveFeedbackState.None;
                RaisePropertyChanged(nameof(WindowTitle));
            }
        }
    }

    private void DocumentTabs_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        NormalizeDocumentTabs();
        RaisePropertyChanged(nameof(HasOpenTabs));
        RefreshCommandStates();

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

        if (sender == ActiveTab && e.PropertyName is nameof(DocumentTabViewModel.FilePath) or nameof(DocumentTabViewModel.Title) or nameof(DocumentTabViewModel.DisplayTitle))
        {
            RefreshCommandStates();
        }

        if (sender == ActiveTab)
        {
            if (e.PropertyName == nameof(DocumentTabViewModel.HasUnsavedChanges) && SaveFeedback == SaveFeedbackState.Saved)
            {
                SaveFeedback = SaveFeedbackState.None;
            }
            RefreshCommandStates();
        }
    }

    public void SaveActiveDocument()
    {
        if (ActiveTab?.Editor.HasDocument != true)
        {
            return;
        }

        try
        {
            ActiveTab.Editor.SaveDocument();
            RefreshCommandStates();
            RaisePropertyChanged(nameof(WindowTitle));
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法保存当前文件。\n\n{exception.Message}"),
                "保存失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void ThemeManagerOnThemeChanged(object? sender, EventArgs e)
    {
        RaisePropertyChanged(nameof(ThemeModeLabel));
        RaisePropertyChanged(nameof(ThemeToggleGlyph));
        RaisePropertyChanged(nameof(ThemeToggleToolTip));
    }

    internal async Task SaveActiveDocumentAsync()
    {
        var tab = ActiveTab;
        if (tab?.Editor.HasDocument != true)
        {
            return;
        }

        var target = tab.Editor.SaveTarget;
        _savingEditor = tab.Editor;
        var outcome = SaveFeedbackState.None;
        try
        {
            if (ReferenceEquals(CurrentViewModel, tab.Editor))
            {
                SaveFeedback = SaveFeedbackState.Saving;
                // Give WPF a render pass before capturing edits, without holding the save gate.
                if (SynchronizationContext.Current is DispatcherSynchronizationContext)
                {
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                }
            }

            if (DocumentTabs.Contains(tab) && tab.Editor.SaveTarget == target &&
                await tab.Editor.SaveDocumentAsync().ConfigureAwait(true))
            {
                outcome = tab.HasUnsavedChanges ? SaveFeedbackState.NewChanges : SaveFeedbackState.Saved;
            }
        }
        finally
        {
            _savingEditor = null;
            SaveFeedback = ReferenceEquals(CurrentViewModel, tab.Editor) ? outcome : SaveFeedbackState.None;
            RefreshCommandStates();
            RaisePropertyChanged(nameof(WindowTitle));
        }
    }

    private static void HandleSaveFailure(Exception exception)
    {
        MessageBox.Show(
            FormattableString.Invariant($"无法保存当前文件。\n\n{exception.Message}"),
            "保存失败",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    /// <summary>保存目标不可写时由编辑器在后台线程调用：只复制文件，不触碰文件库 UI。</summary>
    private string RelocateInaccessibleDocument(string sourcePath)
        => Home.ImportDocumentToLibraryRoot(sourcePath);

    /// <summary>保存已改写到文档库副本：刷新标签页路径、会话和文件库，并告知用户。</summary>
    private void HandleDocumentRelocated(string previousPath, string currentPath)
    {
        RegisterDocumentPathAlias(previousPath, currentPath);
        Home.RefreshLibrary();
        PersistSession();
        RaisePropertyChanged(nameof(WindowTitle));

        MessageBox.Show(
            FormattableString.Invariant(
                $"原文件当前无法写入（可能位于微信/QQ 接收目录、只读介质，或被其他程序占用）。\n\n已将编辑内容另存为文档库副本：\n{currentPath}\n\n后续保存会写入这个副本，原文件内容保持不变。"),
            "已另存副本",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    public void CopyActiveSelection()
    {
        if (ActiveTab?.Editor is null)
        {
            return;
        }

        // 优先复制选中文本；否则交给内容剪贴板（字迹 → 图片 → 当前整页）。
        if (!string.IsNullOrWhiteSpace(ActiveTab.Editor.SelectedText))
        {
            ActiveTab.Editor.CopySelectedText();
        }
        else
        {
            ActiveTab.Editor.CopySelectedContent();
        }

        RefreshCommandStates();
    }

    public void PasteImage()
    {
        try
        {
            // 内容剪贴板（字迹/图片/整页）优先，为空再回退系统剪贴板图片。
            if (ActiveTab?.Editor.HasDocument == true)
            {
                ActiveTab.Editor.PasteContentClipboard();
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Paste image command failed", exception);
        }
    }

    public bool CanPasteImage()
    {
        if (ActiveTab?.Editor.HasDocument != true)
        {
            return false;
        }

        try
        {
            return Clipboard.ContainsImage();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Clipboard image probe failed", exception);
            return false;
        }
    }

    private void EditorPrototypeOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not EditorViewModel editor)
        {
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.HasDocument) or
            nameof(EditorViewModel.HasUnsavedChanges) or
            nameof(EditorViewModel.SelectedText))
        {
            RefreshCommandStates();
        }

        // This fallback exists only for callers that open the prototype editor
        // directly. During a reset, DocumentTitle changes before the old path
        // and page count have both been cleared; treating every notification as
        // an open event could create a stale duplicate tab after all tabs were
        // closed. A tab may be auto-created only when HasDocument is raised.
        if (e.PropertyName != nameof(EditorViewModel.HasDocument))
        {
            return;
        }

        if (!editor.HasDocument)
        {
            return;
        }

        if (_suppressPrototypeAutoTabs)
        {
            return;
        }

        // Whiteboards always enter through the shell's explicit document-open
        // pipeline, which creates a loading tab before the asynchronous
        // whiteboard payload raises HasDocument. Unlike PDF loading, a
        // whiteboard applies several document-state changes in one batch. Do
        // not let that legacy prototype fallback create a second tab from one
        // of those notifications.
        if (editor.IsWhiteboardDocument)
        {
            return;
        }

        // The prototype editor can finish an asynchronous load while an
        // explicit folder/recent-file open is creating its tab. Reuse a tab
        // with the same path before the fallback auto-tab path runs; otherwise
        // one click can leave two identical tabs backed by different editors.
        var existingPathTab = FindTabForRequestedPath(editor.DocumentPath);
        if (existingPathTab is not null)
        {
            ActivateTab(existingPathTab);
            return;
        }

        if (DocumentTabs.Any(tab => ReferenceEquals(tab.Editor, editor)))
        {
            if (e.PropertyName is nameof(EditorViewModel.DocumentTitle))
            {
                RaisePropertyChanged(nameof(WindowTitle));
            }

            if (ReferenceEquals(ActiveTab?.Editor, editor))
            {
                RefreshCommandStates();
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

    private async Task OpenPdfAsync()
    {
        try
        {
            var selectedPath = _fileDialogService.PickPdfFile();
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            await OpenImportedDocumentAsync(selectedPath);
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

    public void GoHome()
    {
        DebugLog.Write("Navigating to home (preserving editor state).");
        CurrentViewModel = Home;
    }

    public void OpenDocument(string path)
    {
        OpenDocumentAsync(path).GetAwaiter().GetResult();
    }

    public void RenameLibraryDocument(DocumentCardItem document, string newTitle)
    {
        EnsureLibraryDocumentCanBeManaged(document);
        Home.RenameDocument(document, newTitle);
    }

    public void MoveLibraryDocument(DocumentCardItem document, FolderMoveTargetItem target)
    {
        EnsureLibraryDocumentCanBeManaged(document);
        Home.MoveDocument(document, target);
    }

    public void DeleteLibraryDocument(DocumentCardItem document)
    {
        EnsureLibraryDocumentCanBeManaged(document);
        Home.DeleteDocument(document);
    }

    public async Task OpenDocumentAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // Open requests can originate from several UI surfaces (folder cards,
        // recent files, and context menus). Serialize the check-and-create
        // sequence so two requests for the same path cannot both pass the
        // existing-tab check before either one adds its tab.
        await _openDocumentGate.WaitAsync().ConfigureAwait(true);
        try
        {
            await OpenDocumentCoreAsync(path).ConfigureAwait(true);
        }
        finally
        {
            _openDocumentGate.Release();
        }
    }

    /// <summary>
    /// 外部文件激活入口（文件关联启动、单实例转发、窗口拖拽）。按原路径直接打开，
    /// 不复制进文档库，保存时写回用户拖入/双击的那个文件。
    /// </summary>
    public async Task OpenExternalFilesAsync(IReadOnlyList<string> paths)
    {
        var supported = Infrastructure.SingleInstanceActivation.GetSupportedDocumentPaths(paths);
        if (supported.Count == 0)
        {
            return;
        }

        foreach (var path in supported)
        {
            await OpenDocumentAsync(path).ConfigureAwait(true);
        }
    }

    private async Task OpenImportedDocumentAsync(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return;
        }

        string requestedPath;
        try
        {
            requestedPath = Path.GetFullPath(sourcePath);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法打开所选文档。\n\n{exception.Message}"),
                "打开文档",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        await _openDocumentGate.WaitAsync().ConfigureAwait(true);
        try
        {
            var existingTab = FindTabForRequestedPath(requestedPath);
            if (existingTab is not null)
            {
                CollapseDuplicateTabsForPath(requestedPath, existingTab);
                ActivateTab(existingTab);
                PersistSession();
                return;
            }

            var importedPath = Home.ImportDocument(requestedPath);
            RegisterDocumentPathAlias(requestedPath, importedPath);
            await OpenDocumentCoreAsync(importedPath).ConfigureAwait(true);
        }
        finally
        {
            _openDocumentGate.Release();
        }
    }

    private async Task OpenDocumentCoreAsync(string path)
    {

        string requestedPath;
        string normalizedPath;
        try
        {
            requestedPath = Path.GetFullPath(path);
            normalizedPath = ResolvePathAlias(requestedPath);
            RegisterDocumentPathAlias(requestedPath, normalizedPath);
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

        var existingTab = FindTabForRequestedPath(requestedPath);
        if (existingTab is not null)
        {
            CollapseDuplicateTabsForPath(requestedPath, existingTab);
            ActivateTab(existingTab);
            PersistSession();
            return;
        }

        var editor = DocumentTabs.Count == 0 ? _editorPrototype : _editorPrototype.CreateDetachedCopy();
        var suppressPrototypeAutoTabs = ReferenceEquals(editor, _editorPrototype);
        if (suppressPrototypeAutoTabs)
        {
            _suppressPrototypeAutoTabs = true;
        }

        DocumentTabViewModel? tab = null;
        var previousViewModel = CurrentViewModel;
        var previousActiveTab = ActiveTab;

        try
        {
            editor.PrepareDocumentOpen(normalizedPath);
            tab = new DocumentTabViewModel(Guid.NewGuid(), editor)
            {
                IsLoading = true,
            };
            DocumentTabs.Add(tab);
            CollapseDuplicateTabsForPath(normalizedPath, tab);
            ActivateTab(tab, persistSession: false);

            await editor.OpenDocumentDeferredAsync(normalizedPath, deferEditableState: true, deferThumbnailRefresh: true);
            tab.IsLoading = false;
            tab.IsLoaded = true;
            CollapseDuplicateTabsForPath(normalizedPath, tab);
            ActivateTab(tab);
            PersistSession();
        }
        catch (Exception exception)
        {
            if (tab is not null)
            {
                tab.IsLoading = false;
                DocumentTabs.Remove(tab);
                _lazyTabLoads.Remove(tab);
                tab.Dispose();
            }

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
        finally
        {
            if (suppressPrototypeAutoTabs)
            {
                _suppressPrototypeAutoTabs = false;
            }
        }
    }

    private void CollapseDuplicateTabsForPath(string normalizedPath, DocumentTabViewModel tabToKeep)
    {
        var canonicalPath = ResolvePathAlias(normalizedPath);
        var duplicateTabs = DocumentTabs
            .Where(tab => !ReferenceEquals(tab, tabToKeep) && PathsEqual(ResolvePathAlias(tab.FilePath), canonicalPath))
            .ToArray();
        if (duplicateTabs.Length == 0)
        {
            return;
        }

        foreach (var duplicateTab in duplicateTabs)
        {
            if (ReferenceEquals(ActiveTab, duplicateTab))
            {
                ActiveTab = null;
            }

            DocumentTabs.Remove(duplicateTab);
            _lazyTabLoads.Remove(duplicateTab);
            duplicateTab.Dispose();
        }

        if (DocumentTabs.Contains(tabToKeep))
        {
            ActiveTab = tabToKeep;
            CurrentViewModel = tabToKeep.Editor;
        }
    }

    private void NormalizeDocumentTabs()
    {
        if (_isNormalizingDocumentTabs || DocumentTabs.Count < 2)
        {
            return;
        }

        _isNormalizingDocumentTabs = true;
        try
        {
            // A document tab owns an editor instance. Two tabs may never share
            // that instance, and two separately loaded editors may never point
            // at the same logical document. Enforce both rules here as a final
            // guard around every creation path, including delayed whiteboard
            // notifications and session restoration.
            var keptEditors = new HashSet<EditorViewModel>();
            var keptPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var tab in DocumentTabs
                         .OrderByDescending(tab => ReferenceEquals(tab, ActiveTab))
                         .ThenByDescending(tab => tab.IsLoaded)
                         .ToArray())
            {
                var path = NormalizePathOrNull(tab.FilePath);
                var canonicalPath = path is null ? null : ResolvePathAlias(path);
                var isDuplicateEditor = !keptEditors.Add(tab.Editor);
                var isDuplicatePath = canonicalPath is not null && !keptPaths.Add(canonicalPath);
                if (!isDuplicateEditor && !isDuplicatePath)
                {
                    continue;
                }

                if (ReferenceEquals(ActiveTab, tab))
                {
                    ActiveTab = null;
                }

                DebugLog.Write(
                    $"Collapsed duplicate document tab: path={tab.FilePath}; " +
                    $"duplicateEditor={isDuplicateEditor}; duplicatePath={isDuplicatePath}");
                DocumentTabs.Remove(tab);
                _lazyTabLoads.Remove(tab);
                tab.Dispose();
            }

            if (ActiveTab is null)
            {
                var survivingTab = DocumentTabs.FirstOrDefault();
                if (survivingTab is not null)
                {
                    ActiveTab = survivingTab;
                    CurrentViewModel = survivingTab.Editor;
                }
            }
        }
        finally
        {
            _isNormalizingDocumentTabs = false;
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
        _lazyTabLoads.Remove(tab);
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
                BeginLazyTabLoad(nextTab);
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
        DebugLog.Write($"TryCloseWindow begin: tabs={openTabs.Length}");
        foreach (var tab in openTabs)
        {
            if (!tab.Editor.TryCloseDocument(_promptService))
            {
                foreach (var openTab in openTabs)
                {
                    openTab.Editor.CancelClosePreparation();
                }
                DebugLog.Write($"TryCloseWindow cancelled: {tab.Editor.DocumentPath}");
                return false;
            }
        }

        foreach (var tab in openTabs)
        {
            tab.Editor.RecordCurrentDocumentClosed();
        }

        DebugLog.Write($"TryCloseWindow completed: tabs={openTabs.Length}");
        return true;
    }

    public void SaveRecoverySnapshots()
    {
        foreach (var tab in DocumentTabs)
        {
            tab.Editor.SaveRecoverySnapshotNow();
        }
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
        BeginLazyTabLoad(tab);
        PersistSession();
    }

    private async Task OpenEditorCommandExecuteAsync(object? parameter)
    {
        if (parameter is DocumentCardItem documentCard && !string.IsNullOrWhiteSpace(documentCard.FilePath))
        {
            await OpenImportedDocumentAsync(documentCard.FilePath);
            return;
        }

        if (parameter is string path && !string.IsNullOrWhiteSpace(path))
        {
            await OpenImportedDocumentAsync(path);
            return;
        }

        OpenEditor();
    }

    private bool CanStartDocumentOperation()
        => !IsDocumentOperationRunning && !IsRestoringSession;

    private async Task RunDocumentOperationAsync(Func<Task> operation)
    {
        if (!CanStartDocumentOperation())
        {
            return;
        }

        if (!await _documentOperationGate.WaitAsync(0).ConfigureAwait(true))
        {
            return;
        }

        IsDocumentOperationRunning = true;
        try
        {
            await operation().ConfigureAwait(true);
        }
        finally
        {
            IsDocumentOperationRunning = false;
            _documentOperationGate.Release();
        }
    }

    private static void HandleAsyncCommandError(Exception exception)
    {
        MessageBox.Show(
            FormattableString.Invariant($"操作失败。\n\n{exception.Message}"),
            "操作失败",
            MessageBoxButton.OK,
                MessageBoxImage.Error);
    }

    private void EnsureLibraryDocumentCanBeManaged(DocumentCardItem document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (IsDocumentOperationRunning)
        {
            throw new InvalidOperationException("Please wait for the current document operation to finish.");
        }

        if (FindTabForRequestedPath(document.FilePath) is not null)
        {
            throw new InvalidOperationException("Close this document before moving, renaming, or deleting it.");
        }
    }

    private void SelectNextTab()
    {
        if (DocumentTabs.Count == 0)
        {
            return;
        }

        var currentIndex = ActiveTab is null ? -1 : DocumentTabs.IndexOf(ActiveTab);
        var nextIndex = currentIndex < 0 ? 0 : (currentIndex + 1) % DocumentTabs.Count;
        ActivateTab(DocumentTabs[nextIndex]);
    }

    private void SelectPreviousTab()
    {
        if (DocumentTabs.Count == 0)
        {
            return;
        }

        var currentIndex = ActiveTab is null ? 0 : DocumentTabs.IndexOf(ActiveTab);
        var previousIndex = currentIndex <= 0 ? DocumentTabs.Count - 1 : currentIndex - 1;
        ActivateTab(DocumentTabs[previousIndex]);
    }

    private void ActivateTabByIndex(object? parameter)
    {
        if (DocumentTabs.Count == 0)
        {
            return;
        }

        var tabIndex = parameter switch
        {
            int value => value,
            string text when int.TryParse(text, out var parsed) => parsed,
            _ => -1,
        };

        if (tabIndex < 1)
        {
            return;
        }

        if (tabIndex == 9)
        {
            tabIndex = DocumentTabs.Count;
        }

        if (tabIndex > DocumentTabs.Count)
        {
            return;
        }

        ActivateTab(DocumentTabs[tabIndex - 1]);
    }

    private DocumentTabViewModel? FindTabForRequestedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string normalizedPath;
        string canonicalPath;
        try
        {
            normalizedPath = Path.GetFullPath(path);
            canonicalPath = ResolvePathAlias(normalizedPath);
        }
        catch
        {
            return null;
        }

        return DocumentTabs.FirstOrDefault(tab =>
            PathsEqual(tab.FilePath, normalizedPath) ||
            PathsEqual(ResolvePathAlias(tab.FilePath), canonicalPath));
    }

    private void ActivateTab(DocumentTabViewModel tab, bool persistSession = true)
    {
        ActiveTab = tab;
        CurrentViewModel = tab.Editor;
        RefreshCommandStates();
        BeginLazyTabLoad(tab);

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
        var normalizedPaths = snapshot.OpenDocumentPaths
            .Select(NormalizePathOrNull)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalizedPaths.Count == 0)
        {
            CurrentViewModel = Home;
            return;
        }

        var orderedPaths = normalizedPaths;
        var activeTabIndex = !string.IsNullOrWhiteSpace(activePath)
            ? orderedPaths.FindIndex(path => path is not null && PathsEqual(path, activePath))
            : -1;

        for (var index = 0; index < orderedPaths.Count; index++)
        {
            var documentPath = orderedPaths[index]!;
            var editor = index == 0 ? _editorPrototype : _editorPrototype.CreateDetachedCopy();
            editor.PrepareDocumentOpen(documentPath);
            var tab = new DocumentTabViewModel(Guid.NewGuid(), editor)
            {
                IsLoaded = false,
                IsLoading = true,
            };
            DocumentTabs.Add(tab);
            _pendingSessionTabs.Add((tab, documentPath));
        }

        var resolvedActiveIndex = activeTabIndex >= 0 && activeTabIndex < DocumentTabs.Count
            ? activeTabIndex
            : 0;
        ActivateTab(DocumentTabs[resolvedActiveIndex], persistSession: false);
        IsRestoringSession = true;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            RestorePreparedSessionAsync().GetAwaiter().GetResult();
            return;
        }

        dispatcher.BeginInvoke(
            new Action(BeginDeferredSessionRestore),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void BeginDeferredSessionRestore()
        => _ = RestorePreparedSessionAsync();

    private async Task OpenDocumentFromDialogAsync()
    {
        try
        {
            var selectedPath = _fileDialogService.PickDocumentFile();
            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                await OpenImportedDocumentAsync(selectedPath);
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法打开所选文档。\n\n{exception.Message}"),
                "打开文档",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task NewWhiteboardAsync()
    {
        try
        {
            var selectedPath = _fileDialogService.PickNewWhiteboardPath(Home.CurrentFolderPath);
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            _whiteboardDocumentService.Create(selectedPath);
            var createdPath = NormalizeCreatedDocumentPath(selectedPath, WhiteboardDocumentService.FileExtension);
            var libraryPath = Home.ImportDocument(createdPath);
            RegisterDocumentPathAlias(createdPath, libraryPath);
            await OpenDocumentAsync(libraryPath);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法新建白板。\n\n{exception.Message}"),
                "新建白板",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task NewDocumentAsync()
    {
        try
        {
            var options = new NewDocumentViewModel();
            var dialog = new Views.NewDocumentDialog
            {
                Owner = Application.Current?.MainWindow,
                DataContext = options,
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var selectedPath = options.SelectedKind == NewDocumentKind.Pdf
                ? _fileDialogService.PickNewPdfPath(Home.CurrentFolderPath)
                : _fileDialogService.PickNewWhiteboardPath(Home.CurrentFolderPath);
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return;
            }

            var extension = options.SelectedKind == NewDocumentKind.Pdf ? ".pdf" : WhiteboardDocumentService.FileExtension;
            var createdPath = NormalizeCreatedDocumentPath(selectedPath, extension);
            if (options.SelectedKind == NewDocumentKind.Pdf)
            {
                _pdfDocumentCreationService.Create(createdPath, options.ToPdfOptions());
            }
            else
            {
                _whiteboardDocumentService.Create(createdPath, options.ToWhiteboardOptions());
            }

            var libraryPath = Home.ImportDocument(createdPath);
            RegisterDocumentPathAlias(createdPath, libraryPath);
            await OpenDocumentAsync(libraryPath);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"无法新建文档。\n\n{exception.Message}"),
                "新建文档",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task RestorePreparedSessionAsync()
    {
        var initiallyActiveTab = ActiveTab;
        var restoreEntries = _pendingSessionTabs.ToArray();

        try
        {
            // 只完整加载启动时要显示的标签页；其余标签保留占位（标题/路径已就绪），
            // 用户第一次切换过去时才真正读取文档。上次打开的全部文档不再在启动时
            // 一次性载入内存。
            foreach (var (tab, documentPath) in restoreEntries)
            {
                if (!DocumentTabs.Contains(tab))
                {
                    continue;
                }

                if (ReferenceEquals(tab, initiallyActiveTab))
                {
                    await LoadRestoredTabAsync(tab, documentPath);
                    continue;
                }

                _lazyTabLoads[tab] = documentPath;
                tab.IsLoaded = false;
                tab.IsLoading = false;
            }

            if (ActiveTab is null || !DocumentTabs.Contains(ActiveTab))
            {
                var fallbackTab = DocumentTabs.FirstOrDefault();
                if (fallbackTab is not null)
                {
                    ActivateTab(fallbackTab, persistSession: false);
                }
                else
                {
                    CurrentViewModel = Home;
                }
            }

            DebugLog.Write(
                $"Session restore: active='{initiallyActiveTab?.Title}', lazy tabs={_lazyTabLoads.Count}");
            PersistSession();
        }
        finally
        {
            _pendingSessionTabs.Clear();
            IsRestoringSession = false;
        }
    }

    /// <summary>加载一个会话恢复的标签页；失败时移除标签并回退到首页。</summary>
    private async Task LoadRestoredTabAsync(DocumentTabViewModel tab, string documentPath)
    {
        try
        {
            await tab.Editor.OpenDocumentDeferredAsync(documentPath, deferEditableState: true, deferThumbnailRefresh: true);
            if (!DocumentTabs.Contains(tab))
            {
                // 加载期间标签已被关闭：把刚载入的文档收尾，避免占着内存。
                tab.Editor.TryCloseDocument(_promptService);
                return;
            }

            tab.IsLoaded = true;
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(ActiveTab, tab))
            {
                ActiveTab = null;
                CurrentViewModel = Home;
            }

            DocumentTabs.Remove(tab);
            _lazyTabLoads.Remove(tab);
            tab.Dispose();
            DebugLog.WriteException(FormattableString.Invariant($"Restoring document session failed for {documentPath}"), exception);
        }
        finally
        {
            if (DocumentTabs.Contains(tab))
            {
                tab.IsLoading = false;
            }
        }
    }

    /// <summary>激活或切换到尚未加载的会话标签页时，按需读取文档。</summary>
    private void BeginLazyTabLoad(DocumentTabViewModel tab)
    {
        if (!_lazyTabLoads.Remove(tab, out var documentPath))
        {
            return;
        }

        tab.IsLoading = true;
        DebugLog.Write($"Lazy tab load started: {tab.Title} ({documentPath})");
        _ = LoadRestoredTabAsync(tab, documentPath);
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

    private void RefreshCommandStates()
    {
        if (_commandStatesDirty)
        {
            return;
        }

        _commandStatesDirty = true;
        Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            _commandStatesDirty = false;
            SaveActiveDocumentCommand.RaiseCanExecuteChanged();
            CopyActiveSelectionCommand.RaiseCanExecuteChanged();
            PasteImageCommand.RaiseCanExecuteChanged();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private void RegisterDocumentPathAlias(string requestedPath, string openedPath)
    {
        var requested = Path.GetFullPath(requestedPath);
        var opened = Path.GetFullPath(openedPath);
        _documentPathAliases[requested] = opened;
        _documentPathAliases[opened] = opened;
    }

    private string ResolvePathAlias(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return _documentPathAliases.TryGetValue(fullPath, out var mappedPath)
            ? Path.GetFullPath(mappedPath)
            : fullPath;
    }

    private static string NormalizeCreatedDocumentPath(string path, string extension)
    {
        var fullPath = Path.GetFullPath(path);
        return string.Equals(Path.GetExtension(fullPath), extension, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : fullPath + extension;
    }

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
