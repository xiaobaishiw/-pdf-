using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.ViewModels;

public sealed class EditorViewModel : ObservableObject
{
    private readonly IPdfDocumentService _documentService;
    private readonly IPdfFileDialogService _fileDialogService;
    private readonly IPdfThumbnailService _thumbnailService;
    private readonly IPdfPageImageService _pageImageService;
    private readonly IPdfTextSelectionService _textSelectionService;
    private readonly IPdfOfflineOcrService _offlineOcrService;
    private readonly IClipboardService _clipboardService;
    private readonly IHandwritingPersistenceService _handwritingPersistenceService;
    private EditorToolKind _selectedTool = EditorToolKind.Select;
    private EditorRibbonTab _selectedRibbonTab = EditorRibbonTab.Start;
    private bool _isFullscreenFocusMode;
    private bool _isSettingsOpen;
    private bool _isRecognitionModeEnabled;
    private bool _isThumbnailSidebarVisible = true;
    private ToolbarDockState _toolbarDockState = new(ToolbarDockEdge.Right, 96);
    private double _pageFitScale = 1.0;
    private double _pageZoom = 1.0;
    private double _currentPageLayoutWidth;
    private double _currentPageLayoutHeight;
    private readonly Dictionary<int, (double LayoutWidth, double LayoutHeight)> _pageLayoutMetrics = new();
    private string _selectedText = string.Empty;
    private IReadOnlyList<Rect> _selectedTextHighlightSourceBounds = Array.Empty<Rect>();
    private Size _selectedTextHighlightSourceDisplaySize;
    private string _documentTitle = "\u672A\u6253\u5F00 PDF";
    private string _documentPath = string.Empty;
    private int _currentPageNumber;
    private int _totalPages;
    private bool _isSampleDocument;
    private bool _isInitializingDocument;
    private StrokeCollection _currentPageInkStrokes = new();
    private readonly Dictionary<int, ObservableCollection<CommentAnnotationViewModel>> _pageCommentAnnotations = new();
    private ObservableCollection<CommentAnnotationViewModel> _currentPageCommentAnnotations = new();
    private readonly Dictionary<int, ObservableCollection<ShapeAnnotationViewModel>> _pageShapeAnnotations = new();
    private ObservableCollection<ShapeAnnotationViewModel> _currentPageShapeAnnotations = new();
    private string _documentLoadErrorMessage = string.Empty;
    private PdfDocumentInfo? _currentDocument;
    private ImageSource? _currentPageImage;
    private bool _isCurrentPageRendering;
    private string _currentPageRenderErrorMessage = string.Empty;
    private bool _hasUnsavedChanges;
    private int _documentVersion;
    private bool _initialDocumentLoadRequested;
    private Task? _initialDocumentLoadTask;
    private CancellationTokenSource? _currentPageRenderCancellationSource;
    private Task _currentPageRenderTask = Task.CompletedTask;
    private int _currentPageRenderVersion;
    private CancellationTokenSource? _thumbnailRefreshCancellationSource;
    private Task _thumbnailRefreshTask = Task.CompletedTask;
    private int _thumbnailGenerationVersion;
    private readonly Dictionary<int, StrokeCollection> _pageInkStrokes = new();
    private readonly HashSet<StrokeCollection> _trackedStrokeCollections = new();
    private readonly HashSet<CommentAnnotationViewModel> _trackedComments = new();
    private IRecentDocumentsService _recentDocumentsService = new RecentDocumentsService();

    public EditorViewModel()
        : this(new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService)
        : this(documentService, fileDialogService, new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService)
        : this(documentService, fileDialogService, thumbnailService, new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, offlineOcrService, new ClipboardService(), new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IClipboardService clipboardService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, new WindowsOfflineOcrService(), clipboardService, new PdfHandwritingPersistenceService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService, IClipboardService clipboardService, IHandwritingPersistenceService handwritingPersistenceService)
    {
        _documentService = documentService;
        _fileDialogService = fileDialogService;
        _thumbnailService = thumbnailService;
        _pageImageService = pageImageService;
        _textSelectionService = textSelectionService;
        _offlineOcrService = offlineOcrService;
        _clipboardService = clipboardService;
        _handwritingPersistenceService = handwritingPersistenceService;

        ToolbarEntries = new ObservableCollection<EditorToolbarEntryViewModel>();
        Thumbnails = new ObservableCollection<ThumbnailItem>();
        SelectedTextHighlights = new ObservableCollection<Rect>();

        SelectToolCommand = new RelayCommand(parameter =>
        {
            if (parameter is EditorToolKind tool)
            {
                SelectTool(tool);
            }
        });
        ToggleFullscreenCommand = new RelayCommand(ToggleFullscreen);
        ToggleRecognitionModeCommand = new RelayCommand(ToggleRecognitionMode);
        ToggleThumbnailSidebarCommand = new RelayCommand(ToggleThumbnailSidebar);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        CloseSettingsCommand = new RelayCommand(CloseSettings);
        ToggleToolbarOrientationCommand = new RelayCommand(ToggleToolbarOrientation);
        ZoomInCommand = new RelayCommand(ZoomIn);
        ZoomOutCommand = new RelayCommand(ZoomOut);
        ResetZoomCommand = new RelayCommand(ResetZoom);
        OpenDocumentCommand = new RelayCommand(_ => OpenDocumentFromDialog());
        SelectThumbnailCommand = new RelayCommand(SelectThumbnail);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoToPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoToNextPage);
        SaveDocumentCommand = new RelayCommand(_ => SaveDocument());
        MergeDocumentCommand = new RelayCommand(_ => MergeDocument());

        RebuildToolbarEntries();
    }

    public string DocumentTitle
    {
        get => _documentTitle;
        private set => SetProperty(ref _documentTitle, value);
    }

    public string DocumentPath
    {
        get => _documentPath;
        private set => SetProperty(ref _documentPath, value);
    }

    public bool IsInitializingDocument
    {
        get => _isInitializingDocument;
        private set
        {
            if (SetProperty(ref _isInitializingDocument, value))
            {
                RaiseWorkspaceStatePropertiesChanged();
            }
        }
    }

    public ImageSource? CurrentPageImage
    {
        get => _currentPageImage;
        private set
        {
            if (SetProperty(ref _currentPageImage, value))
            {
                UpdateCurrentPageLayoutMetrics(value);
                RaiseWorkspaceStatePropertiesChanged();
            }
        }
    }

    public bool IsCurrentPageRendering
    {
        get => _isCurrentPageRendering;
        private set
        {
            if (SetProperty(ref _isCurrentPageRendering, value))
            {
                RaiseWorkspaceStatePropertiesChanged();
            }
        }
    }

    public string CurrentPageRenderErrorMessage
    {
        get => _currentPageRenderErrorMessage;
        private set
        {
            if (SetProperty(ref _currentPageRenderErrorMessage, value))
            {
                RaiseWorkspaceStatePropertiesChanged();
            }
        }
    }

    public string DocumentLoadErrorMessage
    {
        get => _documentLoadErrorMessage;
        private set
        {
            if (SetProperty(ref _documentLoadErrorMessage, value))
            {
                RaiseWorkspaceStatePropertiesChanged();
            }
        }
    }

    public int CurrentPageNumber
    {
        get => _currentPageNumber;
        private set
        {
            if (SetProperty(ref _currentPageNumber, value))
            {
                RaisePropertyChanged(nameof(CurrentPageDisplay));
                RaisePropertyChanged(nameof(CurrentPageStatus));
                RaisePropertyChanged(nameof(CanGoToPreviousPage));
                RaisePropertyChanged(nameof(CanGoToNextPage));
                PreviousPageCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (SetProperty(ref _totalPages, value))
            {
                RaisePropertyChanged(nameof(CurrentPageDisplay));
                RaisePropertyChanged(nameof(CurrentPageStatus));
                RaisePropertyChanged(nameof(CanGoToPreviousPage));
                RaisePropertyChanged(nameof(CanGoToNextPage));
                PreviousPageCommand.RaiseCanExecuteChanged();
                NextPageCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsSampleDocument
    {
        get => _isSampleDocument;
        private set => SetProperty(ref _isSampleDocument, value);
    }

    public StrokeCollection CurrentPageInkStrokes
    {
        get => _currentPageInkStrokes;
        private set => SetProperty(ref _currentPageInkStrokes, value);
    }

    public ObservableCollection<CommentAnnotationViewModel> CurrentPageCommentAnnotations
    {
        get => _currentPageCommentAnnotations;
        private set => SetProperty(ref _currentPageCommentAnnotations, value);
    }

    public ObservableCollection<ShapeAnnotationViewModel> CurrentPageShapeAnnotations
    {
        get => _currentPageShapeAnnotations;
        private set => SetProperty(ref _currentPageShapeAnnotations, value);
    }

    public string SelectedText
    {
        get => _selectedText;
        private set => SetProperty(ref _selectedText, value);
    }

    public ObservableCollection<Rect> SelectedTextHighlights { get; }

    public double PageFitScale
    {
        get => _pageFitScale;
        private set
        {
            if (SetProperty(ref _pageFitScale, value))
            {
                RaisePageScalePropertiesChanged();
            }
        }
    }

    public double PageZoom
    {
        get => _pageZoom;
        private set
        {
            if (SetProperty(ref _pageZoom, value))
            {
                RaisePageScalePropertiesChanged();
            }
        }
    }

    public double PageScale => PageFitScale * PageZoom;

    public double CurrentPageLayoutWidth
    {
        get => _currentPageLayoutWidth;
        private set
        {
            if (SetProperty(ref _currentPageLayoutWidth, value))
            {
                RaisePageDisplaySizePropertiesChanged();
            }
        }
    }

    public double CurrentPageLayoutHeight
    {
        get => _currentPageLayoutHeight;
        private set
        {
            if (SetProperty(ref _currentPageLayoutHeight, value))
            {
                RaisePageDisplaySizePropertiesChanged();
            }
        }
    }

    public double CurrentPageDisplayWidth => CurrentPageLayoutWidth * PageScale;
    public double CurrentPageDisplayHeight => CurrentPageLayoutHeight * PageScale;

    public string CurrentPageDisplay => TotalPages == 0
        ? "--/--"
        : FormattableString.Invariant($"{CurrentPageNumber}/{TotalPages}");

    public string CurrentPageStatus => TotalPages == 0
        ? "\u6682\u65E0\u9875\u9762"
        : FormattableString.Invariant($"\u7B2C {CurrentPageNumber} / \u5171 {TotalPages} \u9875");

    public bool CanGoToPreviousPage => CurrentPageNumber > 1;
    public bool CanGoToNextPage => CurrentPageNumber < TotalPages;
    public bool HasDocument => !string.IsNullOrWhiteSpace(DocumentPath) && TotalPages > 0;
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }
    public bool HasDocumentLoadError => !string.IsNullOrWhiteSpace(DocumentLoadErrorMessage);
    public bool HasCurrentPageRenderError => !string.IsNullOrWhiteSpace(CurrentPageRenderErrorMessage);
    public bool ShowWorkspacePlaceholder => !HasDocument || IsInitializingDocument || HasDocumentLoadError || IsCurrentPageRendering || HasCurrentPageRenderError || CurrentPageImage is null;
    public string WorkspaceStatusTitle => IsInitializingDocument
        ? "\u6B63\u5728\u51C6\u5907\u793A\u4F8B PDF"
        : IsCurrentPageRendering
            ? "\u6B63\u5728\u6E32\u67D3\u5F53\u524D\u9875\u9762"
        : HasDocumentLoadError
            ? "\u793A\u4F8B PDF \u52A0\u8F7D\u5931\u8D25"
            : HasCurrentPageRenderError
                ? "\u5F53\u524D\u9875\u9762\u6E32\u67D3\u5931\u8D25"
            : "\u5C1A\u672A\u6253\u5F00 PDF";
    public string WorkspaceStatusDescription => IsInitializingDocument
        ? "\u4E3B\u7A97\u53E3\u5DF2\u7ECF\u663E\u793A\uFF0C\u521D\u59CB\u6587\u6863\u6B63\u5728\u540E\u53F0\u52A0\u8F7D\u3002"
        : IsCurrentPageRendering
            ? "\u5F53\u524D PDF \u5DF2\u6253\u5F00\uFF0C\u6B63\u5728\u751F\u6210\u53EF\u89C1\u7684\u9875\u9762\u753B\u9762\u3002"
        : HasDocumentLoadError
            ? DocumentLoadErrorMessage
            : HasCurrentPageRenderError
                ? CurrentPageRenderErrorMessage
            : "\u70B9\u51FB\u201C\u6253\u5F00 PDF\u201D\u9009\u62E9\u6587\u4EF6\uFF0C\u6216\u7A0D\u540E\u91CD\u8BD5\u8FDB\u5165\u7F16\u8F91\u5668\u3002";

    public EditorToolKind SelectedTool
    {
        get => _selectedTool;
        private set
        {
            if (SetProperty(ref _selectedTool, value))
            {
                RebuildToolbarEntries();
            }
        }
    }

    public EditorRibbonTab SelectedRibbonTab
    {
        get => _selectedRibbonTab;
        set => SetProperty(ref _selectedRibbonTab, value);
    }

    public ToolbarDockState ToolbarDockState
    {
        get => _toolbarDockState;
        set
        {
            if (SetProperty(ref _toolbarDockState, value))
            {
                RaisePropertyChanged(nameof(ToolbarOrientation));
            }
        }
    }

    public ToolbarOrientation ToolbarOrientation => ToolbarDockState.Orientation;

    public bool IsFullscreenFocusMode
    {
        get => _isFullscreenFocusMode;
        private set => SetProperty(ref _isFullscreenFocusMode, value);
    }

    public bool ShowFullscreenTrigger => IsFullscreenFocusMode;

    public bool IsThumbnailSidebarVisible
    {
        get => _isThumbnailSidebarVisible;
        private set => SetProperty(ref _isThumbnailSidebarVisible, value);
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetProperty(ref _isSettingsOpen, value);
    }

    public bool IsRecognitionModeEnabled
    {
        get => _isRecognitionModeEnabled;
        private set => SetProperty(ref _isRecognitionModeEnabled, value);
    }

    public ObservableCollection<ThumbnailItem> Thumbnails { get; }
    public ObservableCollection<EditorToolbarEntryViewModel> ToolbarEntries { get; }
    public RelayCommand SelectToolCommand { get; }
    public RelayCommand ToggleFullscreenCommand { get; }
    public RelayCommand ToggleRecognitionModeCommand { get; }
    public RelayCommand ToggleThumbnailSidebarCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }
    public RelayCommand ToggleToolbarOrientationCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand ResetZoomCommand { get; }
    public RelayCommand OpenDocumentCommand { get; }
    public RelayCommand SelectThumbnailCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand SaveDocumentCommand { get; }
    public RelayCommand MergeDocumentCommand { get; }

    public void SelectTool(EditorToolKind tool) => SelectedTool = tool;

    public void SelectRibbonTab(EditorRibbonTab tab) => SelectedRibbonTab = tab;

    public CommentAnnotationViewModel? AddCommentAnnotation(Point displayPosition, string text = "")
    {
        if (CurrentPageNumber <= 0 || CurrentPageDisplayWidth <= 0 || CurrentPageDisplayHeight <= 0)
        {
            return null;
        }

        var clampedX = Math.Clamp(displayPosition.X - 12, 0, Math.Max(0, CurrentPageDisplayWidth - 220));
        var clampedY = Math.Clamp(displayPosition.Y - 12, 0, Math.Max(0, CurrentPageDisplayHeight - 140));
        var comment = CommentAnnotationViewModel.Create(CurrentPageNumber, new Point(clampedX, clampedY), PageScale, text);

        var comments = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        comments.Add(comment);
        CurrentPageCommentAnnotations = comments;
        TrackCommentAnnotation(comment);
        MarkDocumentDirty();
        RefreshCurrentPageCommentPositions();

        return comment;
    }

    public ShapeAnnotationViewModel? AddShapeAnnotation(Rect displayBounds)
    {
        if (CurrentPageNumber <= 0 || CurrentPageDisplayWidth <= 0 || CurrentPageDisplayHeight <= 0)
        {
            return null;
        }

        if (displayBounds.Width < 2 || displayBounds.Height < 2)
        {
            return null;
        }

        var clampedLeft = Math.Clamp(displayBounds.Left, 0, Math.Max(0, CurrentPageDisplayWidth - 2));
        var clampedTop = Math.Clamp(displayBounds.Top, 0, Math.Max(0, CurrentPageDisplayHeight - 2));
        var clampedWidth = Math.Clamp(displayBounds.Width, 2, Math.Max(2, CurrentPageDisplayWidth - clampedLeft));
        var clampedHeight = Math.Clamp(displayBounds.Height, 2, Math.Max(2, CurrentPageDisplayHeight - clampedTop));

        var shape = ShapeAnnotationViewModel.Create(
            CurrentPageNumber,
            new Rect(clampedLeft, clampedTop, clampedWidth, clampedHeight),
            PageScale);

        var shapes = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
        shapes.Add(shape);
        CurrentPageShapeAnnotations = shapes;
        MarkDocumentDirty();
        RefreshCurrentPageShapePositions();

        return shape;
    }

    public int ApplyLassoSelection(IReadOnlyList<Point> lassoPoints)
    {
        ClearAnnotationSelections();

        if (lassoPoints.Count < 3)
        {
            return 0;
        }

        var selectedCount = 0;

        foreach (var comment in CurrentPageCommentAnnotations)
        {
            var center = new Point(comment.X + 110, comment.Y + 64);
            if (IsPointInsidePolygon(center, lassoPoints))
            {
                comment.IsSelected = true;
                selectedCount++;
            }
        }

        foreach (var shape in CurrentPageShapeAnnotations)
        {
            var center = new Point(shape.X + (shape.Width / 2), shape.Y + (shape.Height / 2));
            if (IsPointInsidePolygon(center, lassoPoints))
            {
                shape.IsSelected = true;
                selectedCount++;
            }
        }

        return selectedCount;
    }

    public void ClearAnnotationSelections()
    {
        foreach (var comment in _pageCommentAnnotations.Values.SelectMany(value => value))
        {
            comment.IsSelected = false;
        }

        foreach (var shape in _pageShapeAnnotations.Values.SelectMany(value => value))
        {
            shape.IsSelected = false;
        }
    }

    public void ToggleFullscreen()
    {
        IsFullscreenFocusMode = !IsFullscreenFocusMode;
        CloseSettings();
        RaisePropertyChanged(nameof(ShowFullscreenTrigger));
    }

    public void ToggleRecognitionMode()
    {
        IsRecognitionModeEnabled = !IsRecognitionModeEnabled;
    }

    public void ToggleThumbnailSidebar()
    {
        IsThumbnailSidebarVisible = !IsThumbnailSidebarVisible;
    }

    public void OpenSettings() => IsSettingsOpen = true;

    public void CloseSettings() => IsSettingsOpen = false;

    public void ZoomIn() => SetPageZoom(PageZoom * 1.15);

    public void ZoomOut() => SetPageZoom(PageZoom / 1.15);

    public void ResetZoom() => SetPageZoom(1.0);

    public void SetViewportFitScale(double fitScale)
    {
        var clamped = Math.Clamp(fitScale, 0.25, 4.0);
        if (Math.Abs(clamped - PageFitScale) < 0.0001)
        {
            return;
        }

        PageFitScale = clamped;
        RefreshCurrentPageForScaleChange();
    }

    public async Task<string> SelectTextAsync(Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
    {
        if (_currentDocument is null || CurrentPageNumber <= 0 || displaySize.Width <= 0 || displaySize.Height <= 0)
        {
            ClearSelectedText();
            return string.Empty;
        }

        if (selectionBounds.Width <= 0 || selectionBounds.Height <= 0)
        {
            ClearSelectedText();
            return string.Empty;
        }

        var selection = await _textSelectionService
            .SelectTextAsync(_currentDocument, CurrentPageNumber, selectionBounds, displaySize, cancellationToken);

        if (string.IsNullOrWhiteSpace(selection.Text) && _currentPageImage is BitmapSource currentPageBitmap)
        {
            var ocrSelection = await _offlineOcrService
                .RecognizeAsync(currentPageBitmap, selectionBounds, displaySize, cancellationToken);

            if (!string.IsNullOrWhiteSpace(ocrSelection.Text))
            {
                selection = ocrSelection;
            }
        }

        SelectedText = selection.Text;
        UpdateSelectedTextHighlights(selection.HighlightBounds, displaySize);

        return selection.Text;
    }

    public void ClearSelectedText()
    {
        SelectedText = string.Empty;
        _selectedTextHighlightSourceBounds = Array.Empty<Rect>();
        _selectedTextHighlightSourceDisplaySize = Size.Empty;
        SelectedTextHighlights.Clear();
    }

    private void TrackCurrentPageStateForDirtyTracking()
    {
        TrackInkCollection(CurrentPageInkStrokes);

        foreach (var comment in CurrentPageCommentAnnotations)
        {
            TrackCommentAnnotation(comment);
        }
    }

    private void TrackInkCollection(StrokeCollection strokes)
    {
        if (!_trackedStrokeCollections.Add(strokes))
        {
            return;
        }

        if (strokes is INotifyCollectionChanged collectionChanged)
        {
            collectionChanged.CollectionChanged += CurrentPageInkStrokes_CollectionChanged;
        }
    }

    private void TrackCommentAnnotation(CommentAnnotationViewModel comment)
    {
        if (!_trackedComments.Add(comment))
        {
            return;
        }

        comment.PropertyChanged += CommentAnnotation_PropertyChanged;
    }

    private void CurrentPageInkStrokes_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is StrokeCollection)
        {
            MarkDocumentDirty();
        }
    }

    private void CommentAnnotation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommentAnnotationViewModel.Text))
        {
            MarkDocumentDirty();
        }
    }

    private void MarkDocumentDirty()
    {
        if (HasDocument)
        {
            HasUnsavedChanges = true;
        }
    }

    private void ClearUnsavedChanges()
    {
        HasUnsavedChanges = false;
    }

    public void MoveToolbar(Point pointer, Size workspaceSize, Size toolbarSize)
        => ToolbarDockState = ToolbarDockMath.Move(ToolbarDockState, workspaceSize, pointer, toolbarSize);

    public void ToggleToolbarOrientation()
    {
        ToolbarDockState = ToolbarDockState with
        {
            Edge = ToolbarDockState.Edge switch
            {
                ToolbarDockEdge.Left => ToolbarDockEdge.Top,
                ToolbarDockEdge.Top => ToolbarDockEdge.Right,
                ToolbarDockEdge.Right => ToolbarDockEdge.Bottom,
                _ => ToolbarDockEdge.Left,
            }
        };
    }

    public Task EnsureInitialDocumentLoadedAsync()
    {
        if (HasDocument || _initialDocumentLoadRequested)
        {
            return _initialDocumentLoadTask ?? Task.CompletedTask;
        }

        _initialDocumentLoadRequested = true;
        var versionAtStart = _documentVersion;
        BeginInitialDocumentLoad();
        _initialDocumentLoadTask = LoadInitialDocumentAsync(versionAtStart);
        return _initialDocumentLoadTask;
    }

    public Task EnsureThumbnailPreviewsLoadedAsync() => _thumbnailRefreshTask;

    public Task EnsureCurrentPagePreviewLoadedAsync() => _currentPageRenderTask;

    public bool OpenDocumentFromDialog()
    {
        try
        {
            var selectedPath = _fileDialogService.PickPdfFile();
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return false;
            }

            OpenDocument(selectedPath);
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"\u65E0\u6CD5\u6253\u5F00\u6240\u9009 PDF\u3002\n\n{exception.Message}"),
                "\u6253\u5F00 PDF",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    public void OpenDocument(string path)
    {
        _documentVersion++;
        IsInitializingDocument = false;
        DocumentLoadErrorMessage = string.Empty;
        ApplyDocument(_documentService.LoadDocument(path));
    }

    public void SelectPage(int pageNumber)
    {
        if (TotalPages == 0)
        {
            return;
        }

        ClearAnnotationSelections();
        var nextPage = Math.Max(1, Math.Min(pageNumber, TotalPages));
        CurrentPageNumber = nextPage;
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(nextPage);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(nextPage);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(nextPage);
        if (!ApplyPageLayoutMetrics(nextPage))
        {
            CurrentPageLayoutWidth = 0;
            CurrentPageLayoutHeight = 0;
        }
        TrackCurrentPageStateForDirtyTracking();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        ClearSelectedText();
        UpdateThumbnailSelection();
        StartCurrentPageRefresh(nextPage);
    }

    public void SaveDocument()
    {
        if (!HasDocument)
        {
            return;
        }

        _handwritingPersistenceService.SaveEditableState(DocumentPath, BuildHandwritingDocumentState());
        ClearUnsavedChanges();
    }

    public void MergeDocument()
    {
        if (!HasDocument)
        {
            return;
        }

        _handwritingPersistenceService.MergeIntoPdf(DocumentPath, BuildHandwritingDocumentState());
        OpenDocument(DocumentPath);
        ClearUnsavedChanges();
    }

    public void SetRecentDocumentsService(IRecentDocumentsService recentDocumentsService)
    {
        _recentDocumentsService = recentDocumentsService;
    }

    public EditorViewModel CreateDetachedCopy()
    {
        var copy = new EditorViewModel(
            _documentService,
            _fileDialogService,
            _thumbnailService,
            _pageImageService,
            _textSelectionService,
            _offlineOcrService,
            _clipboardService,
            _handwritingPersistenceService);

        copy.SetRecentDocumentsService(_recentDocumentsService);
        return copy;
    }

    public void RecordCurrentDocumentClosed()
    {
        if (_currentDocument is null)
        {
            return;
        }

        _recentDocumentsService.RecordClosed(_currentDocument);
    }

    public bool TryCloseDocument(IUnsavedChangesPromptService promptService)
    {
        if (!HasDocument || !HasUnsavedChanges)
        {
            return true;
        }

        if (!promptService.ShouldSaveChanges(DocumentTitle))
        {
            return true;
        }

        try
        {
            SaveDocument();
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                FormattableString.Invariant($"\u65E0\u6CD5\u4FDD\u5B58\u5F53\u524D PDF\u3002\n\n{exception.Message}"),
                "\u4FDD\u5B58\u5931\u8D25",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private HandwritingDocumentState BuildHandwritingDocumentState()
    {
        var pageNumbers = _pageInkStrokes.Keys
            .Concat(_pageCommentAnnotations.Keys)
            .Concat(_pageShapeAnnotations.Keys)
            .Distinct()
            .OrderBy(pageNumber => pageNumber);

        var pages = pageNumbers
            .Select(pageNumber =>
            {
                var strokes = _pageInkStrokes.TryGetValue(pageNumber, out var pageStrokes)
                    ? ConvertStrokeCollection(pageStrokes, pageNumber)
                    : Array.Empty<HandwritingStroke>();

                var (layoutWidth, layoutHeight) = TryGetPageLayoutMetrics(pageNumber, out var cachedLayoutWidth, out var cachedLayoutHeight)
                    ? (cachedLayoutWidth, cachedLayoutHeight)
                    : (0d, 0d);
                return new HandwritingPageState(pageNumber, strokes, layoutWidth, layoutHeight);
            })
            .ToArray();

        var comments = _pageCommentAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(comment => new HandwritingCommentState(
                item.Key,
                comment.BaseX,
                comment.BaseY,
                comment.Text ?? string.Empty)))
            .ToArray();

        var shapes = _pageShapeAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(shape => new HandwritingShapeState(
                item.Key,
                shape.BaseX,
                shape.BaseY,
                shape.BaseWidth,
                shape.BaseHeight)))
            .ToArray();

        return new HandwritingDocumentState(DocumentPath, pages, comments, shapes);
    }

    private static IReadOnlyList<HandwritingStroke> ConvertStrokeCollection(StrokeCollection strokes, int pageNumber)
    {
        var convertedStrokes = new List<HandwritingStroke>();

        foreach (var stroke in strokes)
        {
            var tool = stroke.DrawingAttributes.IsHighlighter
                ? EditorToolKind.Highlighter
                : EditorToolKind.Pen;
            var color = stroke.DrawingAttributes.Color;
            var thickness = Math.Max(stroke.DrawingAttributes.Width, stroke.DrawingAttributes.Height);
            var opacity = color.A / 255.0;
            var points = new List<HandwritingPoint>(stroke.StylusPoints.Count);

            for (var index = 0; index < stroke.StylusPoints.Count; index++)
            {
                var point = stroke.StylusPoints[index];
                points.Add(new HandwritingPoint(point.X, point.Y, point.PressureFactor, index * 16L));
            }

            convertedStrokes.Add(new HandwritingStroke(
                pageNumber,
                tool,
                Color.FromArgb(255, color.R, color.G, color.B),
                thickness,
                opacity,
                stroke.DrawingAttributes.FitToCurve,
                points));
        }

        return convertedStrokes;
    }

    private void RebuildToolbarEntries()
    {
        ToolbarEntries.Clear();

        foreach (var tool in Enum.GetValues<EditorToolKind>())
        {
            ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, false, tool == SelectedTool));
            if (tool == SelectedTool)
            {
                ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, true, false));
            }
        }
    }

    private void BeginInitialDocumentLoad()
    {
        ResetDocumentState("\u6B63\u5728\u51C6\u5907\u793A\u4F8B PDF");
        IsInitializingDocument = true;
        DocumentLoadErrorMessage = string.Empty;
    }

    private async Task LoadInitialDocumentAsync(int versionAtStart)
    {
        try
        {
            var document = await Task.Run(_documentService.LoadInitialDocument);
            if (versionAtStart != _documentVersion || HasDocument)
            {
                return;
            }

            ApplyDocument(document);
            await EnsureCurrentPagePreviewLoadedAsync();
            await EnsureThumbnailPreviewsLoadedAsync();
        }
        catch (Exception exception)
        {
            if (versionAtStart != _documentVersion || HasDocument)
            {
                return;
            }

            ResetDocumentState(
                "\u793A\u4F8B PDF \u52A0\u8F7D\u5931\u8D25");
            DocumentLoadErrorMessage = FormattableString.Invariant($"\u9519\u8BEF\u4FE1\u606F\uFF1A{exception.Message}");
        }
        finally
        {
            if (versionAtStart == _documentVersion || !HasDocument)
            {
                IsInitializingDocument = false;
            }
        }
    }

    private void ApplyDocument(PdfDocumentInfo document)
    {
        _documentVersion++;
        _currentDocument = document;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _trackedStrokeCollections.Clear();
        _trackedComments.Clear();
        ClearAnnotationSelections();
        CurrentPageInkStrokes = new StrokeCollection();
        CurrentPageCommentAnnotations = new ObservableCollection<CommentAnnotationViewModel>();
        CurrentPageShapeAnnotations = new ObservableCollection<ShapeAnnotationViewModel>();
        DocumentTitle = document.Title;
        DocumentPath = document.FilePath;
        IsSampleDocument = document.IsSampleDocument;
        IsInitializingDocument = false;
        DocumentLoadErrorMessage = string.Empty;
        ClearSelectedText();
        CurrentPageLayoutWidth = 0;
        CurrentPageLayoutHeight = 0;
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        TotalPages = document.PageCount;
        CurrentPageNumber = 0;
        RebuildThumbnails();
        LoadEditableStateIfAvailable(document.FilePath);
        SelectPage(1);
        StartThumbnailRefresh(document);
        ClearUnsavedChanges();
        _recentDocumentsService.RecordOpened(document);
        RaiseWorkspaceStatePropertiesChanged();
    }

    private void ResetDocumentState(string title)
    {
        CancelThumbnailRefresh();
        CancelCurrentPageRefresh();
        _currentDocument = null;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _trackedStrokeCollections.Clear();
        _trackedComments.Clear();
        ClearAnnotationSelections();
        CurrentPageInkStrokes = new StrokeCollection();
        CurrentPageCommentAnnotations = new ObservableCollection<CommentAnnotationViewModel>();
        CurrentPageShapeAnnotations = new ObservableCollection<ShapeAnnotationViewModel>();
        DocumentTitle = title;
        DocumentPath = string.Empty;
        IsSampleDocument = false;
        TotalPages = 0;
        CurrentPageNumber = 0;
        CurrentPageLayoutWidth = 0;
        CurrentPageLayoutHeight = 0;
        Thumbnails.Clear();
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        ClearSelectedText();
        ClearUnsavedChanges();
        RaiseWorkspaceStatePropertiesChanged();
    }

    private StrokeCollection GetOrCreatePageInkStrokes(int pageNumber)
    {
        if (_pageInkStrokes.TryGetValue(pageNumber, out var strokes))
        {
            return strokes;
        }

        strokes = new StrokeCollection();
        _pageInkStrokes[pageNumber] = strokes;
        return strokes;
    }

    private ObservableCollection<CommentAnnotationViewModel> GetOrCreatePageCommentAnnotations(int pageNumber)
    {
        if (_pageCommentAnnotations.TryGetValue(pageNumber, out var comments))
        {
            return comments;
        }

        comments = new ObservableCollection<CommentAnnotationViewModel>();
        _pageCommentAnnotations[pageNumber] = comments;
        return comments;
    }

    private ObservableCollection<ShapeAnnotationViewModel> GetOrCreatePageShapeAnnotations(int pageNumber)
    {
        if (_pageShapeAnnotations.TryGetValue(pageNumber, out var shapes))
        {
            return shapes;
        }

        shapes = new ObservableCollection<ShapeAnnotationViewModel>();
        _pageShapeAnnotations[pageNumber] = shapes;
        return shapes;
    }

    private void LoadEditableStateIfAvailable(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            ApplyEditableState(_handwritingPersistenceService.LoadEditableState(filePath));
        }
        catch (FileNotFoundException)
        {
            // Ignore missing editable payloads and keep the document usable.
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Editable state load failed", exception);
        }
    }

    private void ApplyEditableState(HandwritingDocumentState state)
    {
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        ClearAnnotationSelections();

        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1)
            {
                continue;
            }

            SetPageLayoutMetrics(pageState.PageNumber, pageState.LayoutWidth, pageState.LayoutHeight);
            _pageInkStrokes[pageState.PageNumber] = CreateStrokeCollection(pageState.Strokes);
        }

        foreach (var commentState in state.Comments ?? Array.Empty<HandwritingCommentState>())
        {
            if (commentState.PageNumber < 1)
            {
                continue;
            }

            GetOrCreatePageCommentAnnotations(commentState.PageNumber).Add(new CommentAnnotationViewModel(
                commentState.PageNumber,
                commentState.X,
                commentState.Y,
                commentState.Text ?? string.Empty));
        }

        foreach (var shapeState in state.Shapes ?? Array.Empty<HandwritingShapeState>())
        {
            if (shapeState.PageNumber < 1)
            {
                continue;
            }

            GetOrCreatePageShapeAnnotations(shapeState.PageNumber).Add(new ShapeAnnotationViewModel(
                shapeState.PageNumber,
                shapeState.X,
                shapeState.Y,
                shapeState.Width,
                shapeState.Height));
        }

        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
    }

    private static StrokeCollection CreateStrokeCollection(IEnumerable<HandwritingStroke> strokes)
    {
        var restoredStrokes = new List<Stroke>();

        foreach (var stroke in strokes)
        {
            var stylusPoints = new StylusPointCollection();
            foreach (var point in stroke.Points)
            {
                stylusPoints.Add(new StylusPoint(point.X, point.Y, (float)Math.Clamp(point.Pressure, 0.0, 1.0)));
            }

            if (stylusPoints.Count == 0)
            {
                continue;
            }

            var drawingAttributes = new DrawingAttributes
            {
                Color = Color.FromArgb(
                    (byte)Math.Clamp((int)Math.Round(stroke.Opacity * 255.0), 0, 255),
                    stroke.Color.R,
                    stroke.Color.G,
                    stroke.Color.B),
                Width = Math.Max(0.5, stroke.Thickness),
                Height = Math.Max(0.5, stroke.Thickness),
                FitToCurve = stroke.SmoothLines,
                IsHighlighter = stroke.Tool == EditorToolKind.Highlighter,
            };

            var restoredStroke = new Stroke(stylusPoints)
            {
                DrawingAttributes = drawingAttributes,
            };

            restoredStrokes.Add(restoredStroke);
        }

        return new StrokeCollection(restoredStrokes);
    }

    private void UpdateSelectedTextHighlights(IEnumerable<Rect> highlightBounds, Size displaySize)
    {
        if (displaySize.Width <= 0 || displaySize.Height <= 0)
        {
            _selectedTextHighlightSourceBounds = Array.Empty<Rect>();
            _selectedTextHighlightSourceDisplaySize = Size.Empty;
            SelectedTextHighlights.Clear();
            return;
        }

        _selectedTextHighlightSourceBounds = highlightBounds
            .Where(bounds => bounds.Width > 0 && bounds.Height > 0)
            .Select(bounds => new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height))
            .ToArray();
        _selectedTextHighlightSourceDisplaySize = displaySize;

        SelectedTextHighlights.Clear();
        foreach (var bounds in _selectedTextHighlightSourceBounds)
        {
            SelectedTextHighlights.Add(bounds);
        }
    }

    private void RefreshSelectedTextHighlights()
    {
        SelectedTextHighlights.Clear();

        if (_selectedTextHighlightSourceBounds.Count == 0 ||
            _selectedTextHighlightSourceDisplaySize.Width <= 0 ||
            _selectedTextHighlightSourceDisplaySize.Height <= 0 ||
            CurrentPageDisplayWidth <= 0 ||
            CurrentPageDisplayHeight <= 0)
        {
            return;
        }

        var widthScale = CurrentPageDisplayWidth / _selectedTextHighlightSourceDisplaySize.Width;
        var heightScale = CurrentPageDisplayHeight / _selectedTextHighlightSourceDisplaySize.Height;

        foreach (var bounds in _selectedTextHighlightSourceBounds)
        {
            var rect = new Rect(
                bounds.Left * widthScale,
                bounds.Top * heightScale,
                bounds.Width * widthScale,
                bounds.Height * heightScale);
            if (rect.Width > 0 && rect.Height > 0)
            {
                SelectedTextHighlights.Add(rect);
            }
        }
    }

    private void SelectThumbnail(object? parameter)
    {
        switch (parameter)
        {
            case ThumbnailItem thumbnail:
                SelectPage(thumbnail.PageNumber);
                break;
            case int pageNumber:
                SelectPage(pageNumber);
                break;
        }
    }

    private void GoToPreviousPage()
    {
        if (CanGoToPreviousPage)
        {
            SelectPage(CurrentPageNumber - 1);
        }
    }

    private void GoToNextPage()
    {
        if (CanGoToNextPage)
        {
            SelectPage(CurrentPageNumber + 1);
        }
    }

    private void RaiseWorkspaceStatePropertiesChanged()
    {
        RaisePropertyChanged(nameof(HasDocument));
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        RaisePropertyChanged(nameof(HasDocumentLoadError));
        RaisePropertyChanged(nameof(HasCurrentPageRenderError));
        RaisePropertyChanged(nameof(ShowWorkspacePlaceholder));
        RaisePropertyChanged(nameof(WorkspaceStatusTitle));
        RaisePropertyChanged(nameof(WorkspaceStatusDescription));
        RaisePropertyChanged(nameof(CurrentPageDisplay));
        RaisePropertyChanged(nameof(CurrentPageStatus));
        RaisePropertyChanged(nameof(CanGoToPreviousPage));
        RaisePropertyChanged(nameof(CanGoToNextPage));
        RaisePropertyChanged(nameof(ShowFullscreenTrigger));
    }

    private void RaisePageScalePropertiesChanged()
    {
        RaisePropertyChanged(nameof(PageScale));
        RaisePropertyChanged(nameof(CurrentPageDisplayWidth));
        RaisePropertyChanged(nameof(CurrentPageDisplayHeight));
        RefreshCurrentPageForScaleChange();
    }

    private void RaisePageDisplaySizePropertiesChanged()
    {
        RaisePropertyChanged(nameof(CurrentPageDisplayWidth));
        RaisePropertyChanged(nameof(CurrentPageDisplayHeight));
        RefreshSelectedTextHighlights();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RaiseWorkspaceStatePropertiesChanged();
    }

    private void SetPageZoom(double zoom)
    {
        var clamped = Math.Clamp(zoom, 0.25, 4.0);
        if (Math.Abs(clamped - PageZoom) < 0.0001)
        {
            return;
        }

        PageZoom = clamped;
    }

    private void RefreshCurrentPageForScaleChange()
    {
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshSelectedTextHighlights();

        if (CurrentPageNumber > 0 && HasDocument)
        {
            StartCurrentPageRefresh(CurrentPageNumber);
        }
    }

    private void RefreshCurrentPageCommentPositions()
    {
        foreach (var comment in CurrentPageCommentAnnotations)
        {
            comment.UpdateDisplayPosition(PageScale);
        }
    }

    private void RefreshCurrentPageShapePositions()
    {
        foreach (var shape in CurrentPageShapeAnnotations)
        {
            shape.UpdateDisplayBounds(PageScale);
        }
    }

    private static bool IsPointInsidePolygon(Point point, IReadOnlyList<Point> polygon)
    {
        if (polygon.Count < 3)
        {
            return false;
        }

        var inside = false;
        for (int index = 0, previous = polygon.Count - 1; index < polygon.Count; previous = index++)
        {
            var current = polygon[index];
            var prior = polygon[previous];

            var denominator = prior.Y - current.Y;
            if (Math.Abs(denominator) < 0.000001)
            {
                continue;
            }

            var intersects = ((current.Y > point.Y) != (prior.Y > point.Y)) &&
                             (point.X < ((prior.X - current.X) * (point.Y - current.Y) / denominator) + current.X);
            if (intersects)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private void UpdateThumbnailSelection()
    {
        foreach (var thumbnail in Thumbnails)
        {
            thumbnail.IsActive = thumbnail.PageNumber == CurrentPageNumber;
        }
    }

    private void RebuildThumbnails()
    {
        Thumbnails.Clear();

        if (_currentDocument is null || _currentDocument.PageCount <= 0)
        {
            return;
        }

        for (var pageNumber = 1; pageNumber <= _currentDocument.PageCount; pageNumber++)
        {
            Thumbnails.Add(new ThumbnailItem(pageNumber, pageNumber == CurrentPageNumber));
        }
    }

    private void StartThumbnailRefresh(PdfDocumentInfo document)
    {
        CancelThumbnailRefresh();

        if (document.PageCount <= 0)
        {
            return;
        }

        var versionAtStart = ++_thumbnailGenerationVersion;
        var cancellationSource = new CancellationTokenSource();
        _thumbnailRefreshCancellationSource = cancellationSource;
        _thumbnailRefreshTask = RefreshThumbnailsAsync(document, versionAtStart, cancellationSource.Token);
    }

    private async Task RefreshThumbnailsAsync(PdfDocumentInfo document, int versionAtStart, CancellationToken cancellationToken)
    {
        try
        {
            var previews = await _thumbnailService.RenderThumbnailsAsync(document, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || versionAtStart != _thumbnailGenerationVersion)
            {
                return;
            }

            foreach (var preview in previews)
            {
                RunOnUiThread(() =>
                {
                    var thumbnail = Thumbnails.FirstOrDefault(item => item.PageNumber == preview.PageNumber);
                    if (thumbnail is not null)
                    {
                        thumbnail.PreviewImage = preview.PreviewImage;
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Thumbnail refresh failed", exception);
        }
    }

    private void CancelThumbnailRefresh()
    {
        try
        {
            _thumbnailRefreshCancellationSource?.Cancel();
        }
        catch
        {
            // Best effort only.
        }
        finally
        {
            _thumbnailRefreshCancellationSource?.Dispose();
            _thumbnailRefreshCancellationSource = null;
        }
    }

    private void StartCurrentPageRefresh(int pageNumber)
    {
        CancelCurrentPageRefresh();

        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            return;
        }

        var versionAtStart = ++_currentPageRenderVersion;
        var cancellationSource = new CancellationTokenSource();
        _currentPageRenderCancellationSource = cancellationSource;
        CurrentPageRenderErrorMessage = string.Empty;
        IsCurrentPageRendering = true;
        _currentPageRenderTask = RefreshCurrentPageAsync(_currentDocument, pageNumber, PageScale, versionAtStart, cancellationSource.Token);
    }

    private async Task RefreshCurrentPageAsync(PdfDocumentInfo document, int pageNumber, double scale, int versionAtStart, CancellationToken cancellationToken)
    {
        try
        {
            var pageImage = await _pageImageService.RenderPageAsync(document, pageNumber, scale, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || versionAtStart != _currentPageRenderVersion || pageNumber != CurrentPageNumber)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (!cancellationToken.IsCancellationRequested &&
                    versionAtStart == _currentPageRenderVersion &&
                    pageNumber == CurrentPageNumber)
                {
                    CurrentPageImage = pageImage;
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            RunOnUiThread(() =>
            {
                if (versionAtStart == _currentPageRenderVersion)
                {
                    CurrentPageRenderErrorMessage = exception.Message;
                }
            });
        }
        finally
        {
            RunOnUiThread(() =>
            {
                if (versionAtStart == _currentPageRenderVersion)
                {
                    IsCurrentPageRendering = false;
                }
            });
        }
    }

    private void CancelCurrentPageRefresh()
    {
        try
        {
            _currentPageRenderCancellationSource?.Cancel();
        }
        catch
        {
            // Best effort only.
        }
        finally
        {
            _currentPageRenderCancellationSource?.Dispose();
            _currentPageRenderCancellationSource = null;
        }
    }

    private void UpdateCurrentPageLayoutMetrics(ImageSource? image)
    {
        if (image is not BitmapSource bitmapSource || bitmapSource.PixelWidth <= 0 || bitmapSource.PixelHeight <= 0)
        {
            SetPageLayoutMetrics(CurrentPageNumber, 0, 0);
            return;
        }

        var scale = Math.Max(0.0001, PageScale);
        SetPageLayoutMetrics(CurrentPageNumber, bitmapSource.PixelWidth / scale, bitmapSource.PixelHeight / scale);
    }

    private bool ApplyPageLayoutMetrics(int pageNumber)
    {
        if (TryGetPageLayoutMetrics(pageNumber, out var layoutWidth, out var layoutHeight))
        {
            CurrentPageLayoutWidth = layoutWidth;
            CurrentPageLayoutHeight = layoutHeight;
            return true;
        }

        return false;
    }

    private void SetPageLayoutMetrics(int pageNumber, double layoutWidth, double layoutHeight)
    {
        if (pageNumber < 1)
        {
            return;
        }

        if (layoutWidth <= 0 || layoutHeight <= 0)
        {
            return;
        }

        _pageLayoutMetrics[pageNumber] = (layoutWidth, layoutHeight);

        if (pageNumber == CurrentPageNumber)
        {
            CurrentPageLayoutWidth = layoutWidth;
            CurrentPageLayoutHeight = layoutHeight;
        }
    }

    private bool TryGetPageLayoutMetrics(int pageNumber, out double layoutWidth, out double layoutHeight)
    {
        if (_pageLayoutMetrics.TryGetValue(pageNumber, out var metrics))
        {
            layoutWidth = metrics.LayoutWidth;
            layoutHeight = metrics.LayoutHeight;
            return true;
        }

        layoutWidth = 0;
        layoutHeight = 0;
        return false;
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.Invoke(action);
    }
}

public sealed record EditorToolbarEntryViewModel(EditorToolKind Tool, bool IsSettingsButton, bool IsSelected)
{
    public string IconAsset => IsSettingsButton
        ? "icon-more.png"
        : Tool switch
        {
            EditorToolKind.Select => "icon-select.png",
            EditorToolKind.Pen => "icon-pen.png",
            EditorToolKind.Highlighter => "icon-highlighter.png",
            EditorToolKind.Eraser => "icon-eraser.png",
            EditorToolKind.Shape => "icon-shape.png",
            EditorToolKind.Lasso => "icon-lasso.png",
            EditorToolKind.Comment => "icon-comment.png",
            EditorToolKind.Signature => "icon-signatur.png",
            _ => "icon-more.png",
        };
}
