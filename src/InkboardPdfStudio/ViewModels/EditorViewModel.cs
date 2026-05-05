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
    private readonly IToolSettingsStore _toolSettingsStore;
    private readonly Dictionary<EditorToolKind, EditorToolSettingsViewModel> _toolSettings = new();
    private EditorToolKind _selectedTool = EditorToolKind.Select;
    private EditorRibbonTab _selectedRibbonTab = EditorRibbonTab.Start;
    private bool _isFullscreenFocusMode;
    private bool _isChromeCollapsed;
    private bool _isSettingsOpen;
    private bool _isFullscreenToolbarExpanded;
    private bool _isRecognitionModeEnabled;
    private bool _isThumbnailSidebarVisible = true;
    private PageDisplayMode _pageDisplayMode = PageDisplayMode.SinglePage;
    private ToolbarDockState _toolbarDockState = new(ToolbarDockEdge.Right, 96);
    private double _pageFitScale = 1.0;
    private double _pageZoom = 1.0;
    private double _currentPageLayoutWidth;
    private double _currentPageLayoutHeight;
    private readonly Dictionary<int, (double LayoutWidth, double LayoutHeight)> _pageLayoutMetrics = new();
    private readonly Dictionary<int, (double LayoutWidth, double LayoutHeight)> _pageDocumentLayoutMetrics = new();
    private readonly Dictionary<int, bool> _pageHasNativeText = new();
    private readonly Dictionary<int, PdfTextSelectionState> _pageTextSelections = new();
    private bool _currentPageHasNativeText;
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
    private readonly Dictionary<int, ObservableCollection<ImageAnnotationViewModel>> _pageImageAnnotations = new();
    private ObservableCollection<ImageAnnotationViewModel> _currentPageImageAnnotations = new();
    private ObservableCollection<ContinuousPageItemViewModel> _continuousPages = new();
    private string _documentLoadErrorMessage = string.Empty;
    private PdfDocumentInfo? _currentDocument;
    private ImageSource? _currentPageImage;
    private bool _isCurrentPageRendering;
    private string _currentPageRenderErrorMessage = string.Empty;
    private bool _hasUnsavedChanges;
    private int _documentVersion;
    private int _deferredOpenVersion;
    private bool _initialDocumentLoadRequested;
    private Task? _initialDocumentLoadTask;
    private CancellationTokenSource? _currentPageRenderCancellationSource;
    private Task _currentPageRenderTask = Task.CompletedTask;
    private int _currentPageRenderVersion;
    private CancellationTokenSource? _thumbnailRefreshCancellationSource;
    private Task _thumbnailRefreshTask = Task.CompletedTask;
    private int _thumbnailGenerationVersion;
    private CancellationTokenSource? _continuousPagesRenderCancellationSource;
    private Task _continuousPagesRenderTask = Task.CompletedTask;
    private int _continuousPagesRenderVersion;
    private CancellationTokenSource? _pageScaleRefreshDebounceCancellationSource;
    private readonly Dictionary<int, StrokeCollection> _pageInkStrokes = new();
    private readonly HashSet<StrokeCollection> _trackedStrokeCollections = new();
    private readonly HashSet<CommentAnnotationViewModel> _trackedComments = new();
    private IRecentDocumentsService _recentDocumentsService = new RecentDocumentsService();
    private EditorToolSettingsViewModel? _activeToolSettings;
    private ColorSlotViewModel? _selectedColorSlot;
    private ColorSlotViewModel? _editingColorSlot;
    private readonly IPageOperationService _pageOperationService;
    private bool _isPageManagerOpen;
    private bool _isAddPageOpen;
    private bool _isWhiteMarginOpen;
    private ImageSource?[]? _pendingThumbnailPreviews;
    private int _copiedPageNumber;
    private ObservableCollection<Views.Controls.PageManagerItemViewModel> _pageManagerItems = new();

    // Image annotation undo/redo
    private readonly Stack<ImageAnnotationSnapshot> _imageUndoStack = new();
    private readonly Stack<ImageAnnotationSnapshot> _imageRedoStack = new();

    public ObservableCollection<Views.Controls.PageManagerItemViewModel> PageManagerItems
    {
        get => _pageManagerItems;
        private set => SetProperty(ref _pageManagerItems, value);
    }

    public EditorViewModel()
        : this(new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService)
        : this(documentService, fileDialogService, new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService)
        : this(documentService, fileDialogService, thumbnailService, new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, new PdfTextSelectionService(), new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, new WindowsOfflineOcrService(), new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, offlineOcrService, new ClipboardService(), new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IClipboardService clipboardService)
        : this(documentService, fileDialogService, thumbnailService, pageImageService, textSelectionService, new WindowsOfflineOcrService(), clipboardService, new PdfHandwritingPersistenceService(), new PageOperationService())
    {
    }

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService, IClipboardService clipboardService, IHandwritingPersistenceService handwritingPersistenceService, IPageOperationService? pageOperationService = null)
    {
        _documentService = documentService;
        _fileDialogService = fileDialogService;
        _thumbnailService = thumbnailService;
        _pageImageService = pageImageService;
        _textSelectionService = textSelectionService;
        _offlineOcrService = offlineOcrService;
        _clipboardService = clipboardService;
        _handwritingPersistenceService = handwritingPersistenceService;
        _pageOperationService = pageOperationService ?? new PageOperationService();
        _toolSettingsStore = new ToolSettingsStore();

        ToolbarEntries = new ObservableCollection<EditorToolbarEntryViewModel>();
        Thumbnails = new ObservableCollection<ThumbnailItem>();
        SelectedTextHighlights = new ObservableCollection<Rect>();
        ContinuousPages = new ObservableCollection<ContinuousPageItemViewModel>();
        ColorSlots = new ObservableCollection<ColorSlotViewModel>
        {
            new(Guid.NewGuid(), (Color)ColorConverter.ConvertFromString("#111827"), true),
            new(Guid.NewGuid(), (Color)ColorConverter.ConvertFromString("#DC2626")),
            new(Guid.NewGuid(), (Color)ColorConverter.ConvertFromString("#2563EB")),
            new(Guid.NewGuid(), (Color)ColorConverter.ConvertFromString("#059669")),
            new(Guid.NewGuid(), (Color)ColorConverter.ConvertFromString("#FACC15")),
        };

        SelectToolCommand = new RelayCommand(parameter =>
        {
            if (parameter is EditorToolKind tool)
            {
                SelectTool(tool);
            }
        });
        CopySelectedTextCommand = new RelayCommand(CopySelectedText, () => !string.IsNullOrWhiteSpace(SelectedText));
        ToggleFullscreenCommand = new RelayCommand(ToggleFullscreen);
        ToggleFullscreenToolbarCommand = new RelayCommand(ToggleFullscreenToolbar, CanToggleFullscreenToolbar);
        ToggleRecognitionModeCommand = new RelayCommand(ToggleRecognitionMode);
        ToggleThumbnailSidebarCommand = new RelayCommand(ToggleThumbnailSidebar);
        SetPageDisplayModeCommand = new RelayCommand(SetPageDisplayMode);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        CloseSettingsCommand = new RelayCommand(CloseSettings);
        ToggleToolbarOrientationCommand = new RelayCommand(ToggleToolbarOrientation);
        ZoomInCommand = new RelayCommand(ZoomIn);
        ZoomOutCommand = new RelayCommand(ZoomOut);
        ResetZoomCommand = new RelayCommand(ResetZoom);
        OpenDocumentCommand = new RelayCommand(_ => OpenDocumentFromDialog());
        EscapeCommand = new RelayCommand(HandleEscape);
        SelectThumbnailCommand = new RelayCommand(SelectThumbnail);
        PreviousPageCommand = new RelayCommand(GoToPreviousPage, () => CanGoToPreviousPage);
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoToNextPage);
        SaveDocumentCommand = new RelayCommand(_ => SaveDocument());
        MergeDocumentCommand = new RelayCommand(_ => MergeDocument());
        ApplyPresetColorCommand = new RelayCommand(ApplyPresetColor);
        ApplyRgbColorCommand = new RelayCommand(ApplyRgbColorText);
        OpenCustomColorPickerCommand = new RelayCommand(OpenCustomColorPicker);
        CloseCustomColorPickerCommand = new RelayCommand(CloseCustomColorPicker);
        ApplyCustomColorCommand = new RelayCommand(ApplyCustomColor);
        SelectColorSlotCommand = new RelayCommand(SelectColorSlot);
        EditColorSlotCommand = new RelayCommand(EditColorSlot);
        AddColorSlotCommand = new RelayCommand(AddColorSlot, _ => ColorSlots.Count < 8);
        DeleteColorSlotCommand = new RelayCommand(DeleteColorSlot, _ => ColorSlots.Count > 1);
        OpenPageManagerCommand = new RelayCommand(_ => OpenPageManager());
        OpenAddPageCommand = new RelayCommand(_ => OpenAddPage());
        OpenWhiteMarginCommand = new RelayCommand(_ => OpenWhiteMargin());
        ClosePopupCommand = new RelayCommand(_ => CloseAllPopups());
        InsertImageCommand = new RelayCommand(_ => InsertImageFromFile());

        InitializeToolSettings();
        LoadToolSettings();
        _selectedColorSlot = ColorSlots.FirstOrDefault(slot => slot.IsSelected) ?? ColorSlots.FirstOrDefault();
        if (_selectedColorSlot is not null)
        {
            _selectedColorSlot.IsSelected = true;
        }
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

    public ObservableCollection<ContinuousPageItemViewModel> ContinuousPages
    {
        get => _continuousPages;
        private set => SetProperty(ref _continuousPages, value);
    }

    public PageDisplayMode PageDisplayMode
    {
        get => _pageDisplayMode;
        private set => SetProperty(ref _pageDisplayMode, value);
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

    public ObservableCollection<ImageAnnotationViewModel> CurrentPageImageAnnotations
    {
        get => _currentPageImageAnnotations;
        private set => SetProperty(ref _currentPageImageAnnotations, value);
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
    public bool CurrentPageHasNativeText
    {
        get => _currentPageHasNativeText;
        private set
        {
            if (SetProperty(ref _currentPageHasNativeText, value))
            {
                RaisePropertyChanged(nameof(CanPanPageWithTouch));
            }
        }
    }

    public string CurrentPageDisplay => TotalPages == 0
        ? "--/--"
        : FormattableString.Invariant($"{CurrentPageNumber}/{TotalPages}");

    public string CurrentPageStatus => TotalPages == 0
        ? "\u6682\u65E0\u9875\u9762"
        : FormattableString.Invariant($"\u7B2C {CurrentPageNumber} / \u5171 {TotalPages} \u9875");

    public bool CanGoToPreviousPage => CurrentPageNumber > 1;
    public bool CanGoToNextPage => CurrentPageNumber < TotalPages;
    public bool HasDocument => !string.IsNullOrWhiteSpace(DocumentPath) && TotalPages > 0;
    public bool CanPanPageWithTouch => HasDocument && SelectedTool == EditorToolKind.Select && !CurrentPageHasNativeText;
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }
    public bool HasDocumentLoadError => !string.IsNullOrWhiteSpace(DocumentLoadErrorMessage);
    public bool HasCurrentPageRenderError => !string.IsNullOrWhiteSpace(CurrentPageRenderErrorMessage);
    public bool ShowWorkspacePlaceholder => !HasDocument || IsInitializingDocument || HasDocumentLoadError || IsCurrentPageRendering || HasCurrentPageRenderError || CurrentPageImage is null;
    public bool HasSelectedAnnotations => CurrentPageCommentAnnotations.Any(comment => comment.IsSelected) ||
                                          CurrentPageShapeAnnotations.Any(shape => shape.IsSelected) ||
                                          CurrentPageImageAnnotations.Any(img => img.IsSelected);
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
                RaisePropertyChanged(nameof(CanPanPageWithTouch));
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

    public bool IsChromeCollapsed
    {
        get => _isChromeCollapsed;
        private set => SetProperty(ref _isChromeCollapsed, value);
    }

    public bool IsFullscreenToolbarExpanded
    {
        get => _isFullscreenToolbarExpanded;
        private set => SetProperty(ref _isFullscreenToolbarExpanded, value);
    }

    public bool ShowFullscreenTrigger => IsChromeCollapsed;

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

    public bool IsPageManagerOpen
    {
        get => _isPageManagerOpen;
        private set => SetProperty(ref _isPageManagerOpen, value);
    }

    public bool IsAddPageOpen
    {
        get => _isAddPageOpen;
        private set => SetProperty(ref _isAddPageOpen, value);
    }

    public bool IsWhiteMarginOpen
    {
        get => _isWhiteMarginOpen;
        private set => SetProperty(ref _isWhiteMarginOpen, value);
    }

    public bool IsAnyPopupOpen => IsPageManagerOpen || IsAddPageOpen || IsWhiteMarginOpen;

    public int CopiedPageNumber
    {
        get => _copiedPageNumber;
        set => _copiedPageNumber = value;
    }

    public IPageOperationService PageOperationService => _pageOperationService;

    public bool IsRecognitionModeEnabled
    {
        get => _isRecognitionModeEnabled;
        private set => SetProperty(ref _isRecognitionModeEnabled, value);
    }

    public ObservableCollection<ThumbnailItem> Thumbnails { get; }
    public ObservableCollection<EditorToolbarEntryViewModel> ToolbarEntries { get; }
    public ObservableCollection<ColorSlotViewModel> ColorSlots { get; }
    public ColorSlotViewModel? SelectedColorSlot
    {
        get => _selectedColorSlot;
        private set => SetProperty(ref _selectedColorSlot, value);
    }
    public ColorSlotViewModel? EditingColorSlot
    {
        get => _editingColorSlot;
        private set => SetProperty(ref _editingColorSlot, value);
    }
    public EditorToolSettingsViewModel? ActiveToolSettings
    {
        get => _activeToolSettings;
        private set => SetProperty(ref _activeToolSettings, value);
    }
    public RelayCommand SelectToolCommand { get; }
    public RelayCommand CopySelectedTextCommand { get; }
    public RelayCommand ToggleFullscreenCommand { get; }
    public RelayCommand ToggleFullscreenToolbarCommand { get; }
    public RelayCommand ToggleRecognitionModeCommand { get; }
    public RelayCommand ToggleThumbnailSidebarCommand { get; }
    public RelayCommand SetPageDisplayModeCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }
    public RelayCommand ToggleToolbarOrientationCommand { get; }
    public RelayCommand ZoomInCommand { get; }
    public RelayCommand ZoomOutCommand { get; }
    public RelayCommand ResetZoomCommand { get; }
    public RelayCommand OpenDocumentCommand { get; }
    public RelayCommand EscapeCommand { get; }
    public RelayCommand SelectThumbnailCommand { get; }
    public RelayCommand PreviousPageCommand { get; }
    public RelayCommand NextPageCommand { get; }
    public RelayCommand SaveDocumentCommand { get; }
    public RelayCommand MergeDocumentCommand { get; }
    public RelayCommand ApplyPresetColorCommand { get; }
    public RelayCommand ApplyRgbColorCommand { get; }
    public RelayCommand OpenCustomColorPickerCommand { get; }
    public RelayCommand CloseCustomColorPickerCommand { get; }
    public RelayCommand ApplyCustomColorCommand { get; }
    public RelayCommand SelectColorSlotCommand { get; }
    public RelayCommand EditColorSlotCommand { get; }
    public RelayCommand AddColorSlotCommand { get; }
    public RelayCommand DeleteColorSlotCommand { get; }
    public RelayCommand OpenPageManagerCommand { get; }
    public RelayCommand OpenAddPageCommand { get; }
    public RelayCommand OpenWhiteMarginCommand { get; }
    public RelayCommand ClosePopupCommand { get; }
    public RelayCommand InsertImageCommand { get; }
    public ICommand? GoHomeCommand { get; set; }

    public void SelectTool(EditorToolKind tool)
    {
        SelectedTool = tool;
        ActiveToolSettings = ResolveToolSettings(tool);
        ApplyCurrentToolSettingsToWorkspace();
        SaveToolSettings();
    }

    public async Task SelectTextOnPageAsync(int pageNumber, Rect selectionBounds, Size displaySize)
    {
        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            return;
        }

        var result = await _textSelectionService.SelectTextAsync(_currentDocument, pageNumber, selectionBounds, displaySize).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            foreach (var page in ContinuousPages)
            {
                if (page.PageNumber != pageNumber)
                {
                    page.SelectionHighlights.Clear();
                }
            }

            SelectedText = result.Text;
            var continuousPage = ContinuousPages.FirstOrDefault(item => item.PageNumber == pageNumber);
            if (continuousPage is not null)
            {
                continuousPage.SelectionHighlights.Clear();
                foreach (var rect in result.HighlightBounds)
                {
                    continuousPage.SelectionHighlights.Add(rect);
                }
            }

            if (pageNumber == CurrentPageNumber)
            {
                _selectedTextHighlightSourceBounds = result.HighlightBounds;
                _selectedTextHighlightSourceDisplaySize = displaySize;
                RefreshSelectedTextHighlights();
            }
        });
    }

    public async Task<bool> HasTextAtOnPageAsync(int pageNumber, Rect probeBounds, Size displaySize)
    {
        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            return false;
        }

        var result = await _textSelectionService.SelectTextAsync(_currentDocument, pageNumber, probeBounds, displaySize).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(result.Text);
    }

    private void SetPageDisplayMode(object? parameter)
    {
        if (parameter is PageDisplayMode mode && PageDisplayMode != mode)
        {
            PageDisplayMode = mode;
            RaisePropertyChanged(nameof(IsSinglePageMode));
            RaisePropertyChanged(nameof(IsContinuousPageMode));

            if (mode == PageDisplayMode.Continuous)
            {
                StartContinuousPagesRefresh();
            }
            else
            {
                ClearContinuousPageHighlights();
            }
        }
    }

    public void SelectRibbonTab(EditorRibbonTab tab) => SelectedRibbonTab = tab;

    public bool IsSinglePageMode => PageDisplayMode == PageDisplayMode.SinglePage;
    public bool IsContinuousPageMode => PageDisplayMode == PageDisplayMode.Continuous;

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
        RefreshCurrentPageImagePositions();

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

        foreach (var image in CurrentPageImageAnnotations)
        {
            var center = new Point(image.X + (image.Width / 2), image.Y + (image.Height / 2));
            if (IsPointInsidePolygon(center, lassoPoints))
            {
                image.IsSelected = true;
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

        foreach (var image in _pageImageAnnotations.Values.SelectMany(value => value))
        {
            image.IsSelected = false;
        }
    }

    public int DeleteSelectedAnnotations()
    {
        var deletedCount = 0;

        for (var index = CurrentPageCommentAnnotations.Count - 1; index >= 0; index--)
        {
            if (!CurrentPageCommentAnnotations[index].IsSelected)
            {
                continue;
            }

            CurrentPageCommentAnnotations.RemoveAt(index);
            deletedCount++;
        }

        for (var index = CurrentPageShapeAnnotations.Count - 1; index >= 0; index--)
        {
            if (!CurrentPageShapeAnnotations[index].IsSelected)
            {
                continue;
            }

            CurrentPageShapeAnnotations.RemoveAt(index);
            deletedCount++;
        }

        for (var index = CurrentPageImageAnnotations.Count - 1; index >= 0; index--)
        {
            if (!CurrentPageImageAnnotations[index].IsSelected)
            {
                continue;
            }

            var img = CurrentPageImageAnnotations[index];
            // Capture state for undo before removing
            _imageUndoStack.Push(new ImageAnnotationSnapshot
            {
                ImageId = img.ImageId,
                PageNumber = img.PageNumber,
                ActionType = "Delete",
                BaseX = img.BaseX,
                BaseY = img.BaseY,
                BaseWidth = img.BaseWidth,
                BaseHeight = img.BaseHeight,
                Rotation = img.Rotation,
            });
            _imageRedoStack.Clear();

            CurrentPageImageAnnotations.RemoveAt(index);
            deletedCount++;
        }

        if (deletedCount > 0)
        {
            MarkDocumentDirty();
        }

        return deletedCount;
    }

    public bool IsSelectedAnnotationAt(Point displayPoint)
    {
        return CurrentPageCommentAnnotations.Any(comment =>
                comment.IsSelected &&
                new Rect(comment.X, comment.Y, 220, 140).Contains(displayPoint)) ||
            CurrentPageShapeAnnotations.Any(shape =>
                shape.IsSelected &&
                new Rect(shape.X, shape.Y, shape.Width, shape.Height).Contains(displayPoint)) ||
            CurrentPageImageAnnotations.Any(img =>
                img.IsSelected &&
                new Rect(img.X, img.Y, img.Width, img.Height).Contains(displayPoint));
    }

    public int MoveSelectedAnnotations(Vector displayDelta)
    {
        if (CurrentPageNumber <= 0 || CurrentPageLayoutWidth <= 0 || CurrentPageLayoutHeight <= 0)
        {
            return 0;
        }

        if (Math.Abs(displayDelta.X) < 0.001 && Math.Abs(displayDelta.Y) < 0.001)
        {
            return 0;
        }

        var movedCount = 0;
        var basePageSize = new Size(CurrentPageLayoutWidth, CurrentPageLayoutHeight);

        foreach (var comment in CurrentPageCommentAnnotations.Where(comment => comment.IsSelected))
        {
            comment.MoveByDisplayDelta(displayDelta, PageScale, basePageSize, new Size(220, 140));
            movedCount++;
        }

        foreach (var shape in CurrentPageShapeAnnotations.Where(shape => shape.IsSelected))
        {
            shape.MoveByDisplayDelta(displayDelta, PageScale, basePageSize);
            movedCount++;
        }

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.MoveByDisplayDelta(displayDelta, PageScale, basePageSize);
            movedCount++;
        }

        if (movedCount > 0)
        {
            MarkDocumentDirty();
        }

        return movedCount;
    }

    public void MarkCurrentPageInkEdited()
    {
        MarkDocumentDirty();
    }

    public ImageAnnotationViewModel? FindImageAtPoint(Point displayPoint)
    {
        for (var i = CurrentPageImageAnnotations.Count - 1; i >= 0; i--)
        {
            var img = CurrentPageImageAnnotations[i];
            if (new Rect(img.X, img.Y, img.Width, img.Height).Contains(displayPoint))
            {
                return img;
            }
        }

        return null;
    }

    public int ResizeSelectedImageAnnotations(
        double deltaLeft, double deltaTop, double deltaRight, double deltaBottom)
    {
        if (CurrentPageNumber <= 0 || CurrentPageLayoutWidth <= 0 || CurrentPageLayoutHeight <= 0)
        {
            return 0;
        }

        var resizedCount = 0;
        var basePageSize = new Size(CurrentPageLayoutWidth, CurrentPageLayoutHeight);

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.ResizeByDisplayDelta(deltaLeft, deltaTop, deltaRight, deltaBottom, PageScale, basePageSize);
            resizedCount++;
        }

        if (resizedCount > 0)
        {
            MarkDocumentDirty();
        }

        return resizedCount;
    }

    public int RotateSelectedImageAnnotations(double degrees)
    {
        var rotatedCount = 0;

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.RotateBy(degrees);
            rotatedCount++;
        }

        if (rotatedCount > 0)
        {
            MarkDocumentDirty();
        }

        return rotatedCount;
    }

    public int ScaleSelectedImageAnnotations(double scaleFactor)
    {
        if (CurrentPageNumber <= 0 || CurrentPageLayoutWidth <= 0 || CurrentPageLayoutHeight <= 0)
        {
            return 0;
        }

        var scaledCount = 0;
        var basePageSize = new Size(CurrentPageLayoutWidth, CurrentPageLayoutHeight);

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.ScaleBy(scaleFactor, PageScale, basePageSize);
            scaledCount++;
        }

        if (scaledCount > 0)
        {
            MarkDocumentDirty();
        }

        return scaledCount;
    }

    public void SelectImageAnnotation(ImageAnnotationViewModel image)
    {
        ClearAnnotationSelections();
        image.IsSelected = true;
    }

    public bool CanUndoImage => _imageUndoStack.Count > 0;
    public bool CanRedoImage => _imageRedoStack.Count > 0;

    public void PushImageUndoState(string actionType)
    {
        var snapshot = CaptureCurrentImageState(actionType);
        if (snapshot is not null)
        {
            _imageUndoStack.Push(snapshot);
            _imageRedoStack.Clear();
        }
    }

    public bool UndoImageOperation()
    {
        if (_imageUndoStack.Count == 0) return false;

        var entry = _imageUndoStack.Pop();
        var redoSnapshot = CaptureCurrentImageState(entry.ActionType);
        if (redoSnapshot is not null)
        {
            _imageRedoStack.Push(redoSnapshot);
        }

        ApplyImageSnapshot(entry);
        return true;
    }

    public bool RedoImageOperation()
    {
        if (_imageRedoStack.Count == 0) return false;

        var entry = _imageRedoStack.Pop();
        var undoSnapshot = CaptureCurrentImageState(entry.ActionType);
        if (undoSnapshot is not null)
        {
            _imageUndoStack.Push(undoSnapshot);
        }

        ApplyImageSnapshot(entry);
        return true;
    }

    private ImageAnnotationSnapshot? CaptureCurrentImageState(string actionType)
    {
        if (CurrentPageNumber <= 0 || CurrentPageImageAnnotations.Count == 0) return null;

        // Capture state of all selected images, or all images on page if none selected
        var targets = CurrentPageImageAnnotations.Where(i => i.IsSelected).ToList();
        if (targets.Count == 0) return null;

        // For simplicity, capture the first selected image (most operations affect one)
        var img = targets[0];
        return new ImageAnnotationSnapshot
        {
            ImageId = img.ImageId,
            PageNumber = CurrentPageNumber,
            ActionType = actionType,
            BaseX = img.BaseX,
            BaseY = img.BaseY,
            BaseWidth = img.BaseWidth,
            BaseHeight = img.BaseHeight,
            Rotation = img.Rotation,
        };
    }

    private void ApplyImageSnapshot(ImageAnnotationSnapshot snapshot)
    {
        var pageAnnotations = GetOrCreatePageImageAnnotations(snapshot.PageNumber);
        var target = pageAnnotations.FirstOrDefault(i => i.ImageId == snapshot.ImageId);

        if (snapshot.ActionType == "Insert")
        {
            // Undo insert = delete the image
            if (target is not null)
            {
                pageAnnotations.Remove(target);
            }
        }
        else if (snapshot.ActionType == "Delete")
        {
            // Undo delete = re-create the image
            if (target is null)
            {
                var restored = new ImageAnnotationViewModel(
                    snapshot.PageNumber, snapshot.BaseX, snapshot.BaseY,
                    snapshot.BaseWidth, snapshot.BaseHeight, snapshot.ImageId);
                restored.UpdateDisplayBounds(PageScale);
                // Try to reload the image from storage
                var storageDir = GetImageStorageDirectory();
                var imageFiles = Directory.GetFiles(storageDir, $"{snapshot.ImageId}.*");
                if (imageFiles.Length > 0)
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(imageFiles[0]);
                    bitmap.EndInit();
                    if (bitmap.CanFreeze) bitmap.Freeze();
                    restored.SetImageForDisplaySize(bitmap, restored.Width, restored.Height);
                }
                pageAnnotations.Add(restored);
            }
        }
        else
        {
            // Transform: restore position/size/rotation
            if (target is not null)
            {
                target.UpdateFromBaseValues(snapshot.BaseX, snapshot.BaseY,
                    snapshot.BaseWidth, snapshot.BaseHeight, snapshot.Rotation, PageScale);
            }
        }

        RefreshCurrentPageImagePositions();
        MarkDocumentDirty();
    }

    public void ToggleFullscreen()
    {
        SetChromeCollapsed(!IsChromeCollapsed);
        CloseSettings();
    }

    public void ToggleFullscreenToolbar()
    {
        if (!IsChromeCollapsed)
        {
            IsFullscreenToolbarExpanded = false;
            return;
        }

        IsFullscreenToolbarExpanded = !IsFullscreenToolbarExpanded;
    }


    public void ToggleRecognitionMode()
    {
        IsRecognitionModeEnabled = !IsRecognitionModeEnabled;
    }

    public void ToggleThumbnailSidebar()
    {
        IsThumbnailSidebarVisible = !IsThumbnailSidebarVisible;
    }

    public void OpenSettings()
    {
        ActiveToolSettings = ResolveToolSettings(SelectedTool);
        IsSettingsOpen = true;
    }

    public void CloseSettings() => IsSettingsOpen = false;

    public void OpenPageManager()
    {
        RefreshPageManagerItems();
        IsPageManagerOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    private void RefreshPageManagerItems()
    {
        var items = new ObservableCollection<Views.Controls.PageManagerItemViewModel>();
        for (var i = 1; i <= TotalPages; i++)
        {
            var item = new Views.Controls.PageManagerItemViewModel(i);
            var thumb = Thumbnails.FirstOrDefault(t => t.PageNumber == i);
            if (thumb is not null)
            {
                item.PreviewImage = thumb.PreviewImage;
            }

            items.Add(item);
        }

        PageManagerItems = items;
    }

    public void OpenAddPage()
    {
        IsAddPageOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void OpenWhiteMargin()
    {
        IsWhiteMarginOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CloseAllPopups()
    {
        IsPageManagerOpen = false;
        IsAddPageOpen = false;
        IsWhiteMarginOpen = false;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
        if (_currentDocument is not null)
        {
            StartThumbnailRefresh(_currentDocument);
        }
    }

    public void InsertImageFromFile()
    {
        if (!HasDocument || _currentDocument is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "插入图片",
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        InsertImageFromPath(dialog.FileName);
    }

    public async void InsertImageFromClipboard()
    {
        if (!HasDocument || _currentDocument is null)
        {
            return;
        }

        try
        {
            var clipboardImage = GetClipboardImage();
            if (clipboardImage is null)
            {
                MessageBox.Show("剪贴板中没有找到图片内容。", "粘贴图片",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await InsertImageAnnotationAsync(clipboardImage, ".png");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"粘贴图片失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static BitmapSource? GetClipboardImage()
    {
        var dataObject = System.Windows.Clipboard.GetDataObject();
        if (dataObject is null)
        {
            return null;
        }

        // Try standard bitmap format
        if (dataObject.GetDataPresent(System.Windows.DataFormats.Bitmap))
        {
            if (System.Windows.Clipboard.GetImage() is { } img)
            {
                return img;
            }
        }

        // Try DIB format (used by Win+Shift+S, Snipping Tool)
        if (dataObject.GetDataPresent(System.Windows.DataFormats.Dib)
            && dataObject.GetData(System.Windows.DataFormats.Dib) is System.IO.MemoryStream dibStream)
        {
            return ConvertDibToBitmap(dibStream);
        }

        // Try file drop (some tools copy image as file)
        if (dataObject.GetDataPresent(System.Windows.DataFormats.FileDrop)
            && dataObject.GetData(System.Windows.DataFormats.FileDrop) is string[] files
            && files.Length > 0)
        {
            var ext = System.IO.Path.GetExtension(files[0]).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tiff" or ".webp")
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(files[0], UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }

        return null;
    }

    private static BitmapSource? ConvertDibToBitmap(System.IO.MemoryStream dibStream)
    {
        try
        {
            dibStream.Position = 0;
            var dibBytes = dibStream.ToArray();

            // DIB format: BITMAPINFOHEADER starts at offset 0
            // We need to prepend a BMP file header (14 bytes)
            var headerSize = BitConverter.ToInt32(dibBytes, 0);
            var width = BitConverter.ToInt32(dibBytes, 4);
            var height = BitConverter.ToInt32(dibBytes, 8);
            var pixelDataOffset = 14 + headerSize;

            var bmpBytes = new byte[14 + dibBytes.Length];
            // BMP file header
            bmpBytes[0] = (byte)'B';
            bmpBytes[1] = (byte)'M';
            BitConverter.GetBytes(bmpBytes.Length).CopyTo(bmpBytes, 2);
            BitConverter.GetBytes(pixelDataOffset).CopyTo(bmpBytes, 10);
            // Copy DIB header + pixel data
            dibBytes.CopyTo(bmpBytes, 14);

            using var bmpStream = new System.IO.MemoryStream(bmpBytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = bmpStream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private async void InsertImageFromPath(string imagePath)
    {
        if (!HasDocument || _currentDocument is null)
        {
            return;
        }

        try
        {
            var imageSource = new BitmapImage();
            imageSource.BeginInit();
            imageSource.UriSource = new Uri(imagePath, UriKind.Absolute);
            imageSource.CacheOption = BitmapCacheOption.OnLoad;
            imageSource.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            imageSource.EndInit();
            if (imageSource.CanFreeze) imageSource.Freeze();

            await InsertImageAnnotationAsync(imageSource, System.IO.Path.GetExtension(imagePath));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"插入图片失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Task InsertImageAnnotationAsync(BitmapSource imageSource, string fileExtension)
    {
        var imageId = $"img-{Guid.NewGuid():N}";
        var imgWidth = imageSource.PixelWidth;
        var imgHeight = imageSource.PixelHeight;

        var pageW = CurrentPageLayoutWidth;
        var pageH = CurrentPageLayoutHeight;
        if (pageW <= 0 || pageH <= 0) return Task.CompletedTask;

        var maxDisplayW = pageW * PageScale * 0.95;
        var maxDisplayH = pageH * PageScale * 0.95;
        var scale = Math.Min(maxDisplayW / imgWidth, maxDisplayH / imgHeight);
        if (scale > 1) scale = 1;

        var displayW = imgWidth * scale;
        var displayH = imgHeight * scale;
        var displayX = (CurrentPageDisplayWidth - displayW) / 2;
        var displayY = (CurrentPageDisplayHeight - displayH) / 2;

        var annotation = ImageAnnotationViewModel.Create(
            CurrentPageNumber,
            new Rect(displayX, displayY, displayW, displayH),
            PageScale,
            imageId);
        annotation.SetImageForDisplaySize(imageSource, displayW, displayH);

        var storageDir = GetImageStorageDirectory();
        Directory.CreateDirectory(storageDir);
        var ext = string.IsNullOrWhiteSpace(fileExtension) ? ".png" : fileExtension;
        var destPath = Path.Combine(storageDir, imageId + ext);
        SaveBitmapSource(imageSource, destPath);

        var annotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);

        // Push undo state for image insert (undo will delete this image)
        _imageUndoStack.Push(new ImageAnnotationSnapshot
        {
            ImageId = imageId,
            PageNumber = CurrentPageNumber,
            ActionType = "Insert",
        });
        _imageRedoStack.Clear();

        annotations.Add(annotation);
        CurrentPageImageAnnotations = annotations;
        MarkDocumentDirty();

        return Task.CompletedTask;
    }

    private static void SaveBitmapSource(BitmapSource source, string filePath)
    {
        BitmapEncoder encoder = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
            ".bmp" => new BmpBitmapEncoder(),
            ".tiff" => new TiffBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new FileStream(filePath, FileMode.Create);
        encoder.Save(stream);
    }

    private ObservableCollection<ImageAnnotationViewModel> GetOrCreatePageImageAnnotations(int pageNumber)
    {
        if (_pageImageAnnotations.TryGetValue(pageNumber, out var annotations))
        {
            return annotations;
        }

        annotations = new ObservableCollection<ImageAnnotationViewModel>();
        _pageImageAnnotations[pageNumber] = annotations;
        return annotations;
    }

    private string GetImageStorageDirectory()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "InkboardPdfStudio", "image-annotations");
    }

    public void RemapPageData(Func<int, int> pageMapping)
    {
        RemapDictionary(_pageInkStrokes, pageMapping);
        RemapDictionary(_pageCommentAnnotations, pageMapping);
        RemapDictionary(_pageShapeAnnotations, pageMapping);
        RemapDictionary(_pageImageAnnotations, pageMapping);

        if (CurrentPageNumber > 0)
        {
            CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
            CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
            CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
            CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
        }
    }

    private static void RemapDictionary<T>(Dictionary<int, T> dict, Func<int, int> mapping)
    {
        var entries = dict.ToList();
        dict.Clear();
        foreach (var (oldPage, value) in entries)
        {
            var newPage = mapping(oldPage);
            if (newPage >= 1)
            {
                dict[newPage] = value;
            }
        }
    }

    public void CacheThumbnailPreviews()
    {
        _pendingThumbnailPreviews = Thumbnails
            .OrderBy(t => t.PageNumber)
            .Select(t => t.PreviewImage)
            .ToArray();
    }

    public async Task ReloadAfterPageChange()
    {
        if (string.IsNullOrEmpty(DocumentPath))
        {
            return;
        }

        await OpenDocumentDeferredAsync(DocumentPath, deferEditableState: false, deferThumbnailRefresh: true);

        // Restore cached previews immediately so UI shows existing images
        if (_pendingThumbnailPreviews is not null)
        {
            for (var i = 0; i < Math.Min(_pendingThumbnailPreviews.Length, Thumbnails.Count); i++)
            {
                Thumbnails[i].PreviewImage = _pendingThumbnailPreviews[i];
            }
            _pendingThumbnailPreviews = null;
        }

        // Always refresh page manager after page change
        if (IsPageManagerOpen)
        {
            RefreshPageManagerItems();
        }

        // Start background thumbnail refresh (don't block UI)
        if (_currentDocument is not null)
        {
            StartThumbnailRefresh(_currentDocument);
        }
    }

    private void HandleEscape()
    {
        if (IsAnyPopupOpen)
        {
            CloseAllPopups();
            return;
        }

        if (IsSettingsOpen)
        {
            CloseSettings();
            return;
        }

        if (IsChromeCollapsed)
        {
            SetChromeCollapsed(false);
        }
    }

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

    private void SetFullscreenFocusMode(bool value)
    {
        if (SetProperty(ref _isFullscreenFocusMode, value))
        {
            if (!value)
            {
                IsFullscreenToolbarExpanded = false;
            }
        }
    }

    private void SetChromeCollapsed(bool value)
    {
        if (SetProperty(ref _isChromeCollapsed, value))
        {
            SetFullscreenFocusMode(value);
            RaisePropertyChanged(nameof(IsChromeCollapsed));
            RaisePropertyChanged(nameof(ShowFullscreenTrigger));
        }
    }

    private bool CanToggleFullscreenToolbar()
    {
        return IsChromeCollapsed;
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

        RunOnUiThread(() =>
        {
            SetSelectedText(selection.Text);
            UpdateSelectedTextHighlights(selection.HighlightBounds, displaySize);
            SaveSelectedTextStateForCurrentPage();
        });

        return selection.Text;
    }

    public async Task<bool> HasTextAtAsync(Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
    {
        if (_currentDocument is null || CurrentPageNumber <= 0 || displaySize.Width <= 0 || displaySize.Height <= 0)
        {
            return false;
        }

        if (!CurrentPageHasNativeText || selectionBounds.Width <= 0 || selectionBounds.Height <= 0)
        {
            return false;
        }

        try
        {
            var text = await _textSelectionService
                .ExtractTextAsync(_currentDocument, CurrentPageNumber, selectionBounds, displaySize, cancellationToken)
                .ConfigureAwait(false);

            return !string.IsNullOrWhiteSpace(text);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Native text probe failed", exception);
            return false;
        }
    }

    public void ClearSelectedText()
    {
        RunOnUiThread(ClearSelectedTextStateForCurrentPage);
    }

    public void CopySelectedText()
    {
        if (string.IsNullOrWhiteSpace(SelectedText))
        {
            return;
        }

        _clipboardService.CopyText(SelectedText);
    }

    private void SetSelectedText(string text)
    {
        if (SetProperty(ref _selectedText, text))
        {
            CopySelectedTextCommand.RaiseCanExecuteChanged();
        }
    }

    private void SaveSelectedTextStateForCurrentPage()
    {
        if (CurrentPageNumber <= 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedText) ||
            _selectedTextHighlightSourceBounds.Count == 0 ||
            _selectedTextHighlightSourceDisplaySize.Width <= 0 ||
            _selectedTextHighlightSourceDisplaySize.Height <= 0)
        {
            _pageTextSelections.Remove(CurrentPageNumber);
            return;
        }

        _pageTextSelections[CurrentPageNumber] = new PdfTextSelectionState(
            SelectedText,
            _selectedTextHighlightSourceBounds.ToArray(),
            _selectedTextHighlightSourceDisplaySize);
    }

    private void ApplySelectedTextStateForCurrentPage()
    {
        if (CurrentPageNumber <= 0 || !_pageTextSelections.TryGetValue(CurrentPageNumber, out var textSelectionState))
        {
            ClearSelectedTextStateForCurrentPage();
            return;
        }

        SetSelectedText(textSelectionState.Text);
        _selectedTextHighlightSourceBounds = textSelectionState.HighlightBounds;
        _selectedTextHighlightSourceDisplaySize = textSelectionState.DisplaySize;
        RefreshSelectedTextHighlights();
    }

    private void ClearSelectedTextStateForCurrentPage()
    {
        if (CurrentPageNumber > 0)
        {
            _pageTextSelections.Remove(CurrentPageNumber);
        }

        SetSelectedText(string.Empty);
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
            CommandManager.InvalidateRequerySuggested();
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
        _deferredOpenVersion++;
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

        if (!IsContinuousPageMode)
        {
            ClearContinuousPageHighlights();
        }
        SaveSelectedTextStateForCurrentPage();
        ClearAnnotationSelections();
        var nextPage = Math.Max(1, Math.Min(pageNumber, TotalPages));
        CurrentPageNumber = nextPage;
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(nextPage);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(nextPage);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(nextPage);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(nextPage);
        if (!ApplyPageLayoutMetrics(nextPage))
        {
            CurrentPageLayoutWidth = 0;
            CurrentPageLayoutHeight = 0;
        }
        else
        {
            ApplyPageNativeTextState(nextPage);
        }
        TrackCurrentPageStateForDirtyTracking();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
        ApplySelectedTextStateForCurrentPage();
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
        if (_currentDocument is not null)
        {
            _recentDocumentsService.RecordOpened(_currentDocument);
        }
        ClearUnsavedChanges();
    }

    public async Task OpenDocumentDeferredAsync(string path, bool deferEditableState = true, bool deferThumbnailRefresh = true)
    {
        _documentVersion++;
        var openVersion = ++_deferredOpenVersion;
        IsInitializingDocument = false;
        DocumentLoadErrorMessage = string.Empty;

        var document = await Task.Run(() => _documentService.LoadDocument(path)).ConfigureAwait(false);
        RunOnUiThread(() => ApplyDocument(document, skipEditableStateLoad: deferEditableState, skipThumbnailRefresh: deferThumbnailRefresh));

        if (openVersion != _deferredOpenVersion || !HasDocument || !string.Equals(DocumentPath, document.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (deferEditableState)
        {
            await Task.Run(() => LoadEditableStateIfAvailable(document.FilePath)).ConfigureAwait(false);
        }

        if (openVersion != _deferredOpenVersion || !HasDocument || !string.Equals(DocumentPath, document.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_currentDocument is not null)
            {
                InitializeContinuousPages(_currentDocument);
            }
            CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
            CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
            CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
            CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
            TrackCurrentPageStateForDirtyTracking();
            RefreshCurrentPageCommentPositions();
            RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
        });

        if (deferThumbnailRefresh)
        {
            RunOnUiThread(() =>
            {
                if (_currentDocument is not null)
                {
                    StartThumbnailRefresh(_currentDocument);
                }
            });
        }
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
        copy.GoHomeCommand = GoHomeCommand;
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
            .Concat(_pageImageAnnotations.Keys)
            .Distinct()
            .OrderBy(pageNumber => pageNumber);

        var pages = pageNumbers
            .Select(pageNumber =>
            {
                var strokes = _pageInkStrokes.TryGetValue(pageNumber, out var pageStrokes)
                    ? ConvertStrokeCollection(pageStrokes, pageNumber)
                    : Array.Empty<HandwritingStroke>();

                var (layoutWidth, layoutHeight) = TryGetDocumentPageLayoutMetrics(pageNumber, out var documentLayoutWidth, out var documentLayoutHeight)
                    ? (documentLayoutWidth, documentLayoutHeight)
                    : TryGetPageLayoutMetrics(pageNumber, out var cachedLayoutWidth, out var cachedLayoutHeight)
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

        var images = _pageImageAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(img => new HandwritingImageState(
                item.Key,
                img.BaseX,
                img.BaseY,
                img.BaseWidth,
                img.BaseHeight,
                img.ImageId,
                img.Rotation)))
            .ToArray();

        return new HandwritingDocumentState(DocumentPath, pages, comments, shapes, images);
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
                points.Add(new HandwritingPoint(point.X, point.Y, point.PressureFactor));
            }

            var optimizedPoints = HandwritingStrokeOptimizer.OptimizeForPersistence(points);

            convertedStrokes.Add(new HandwritingStroke(
                pageNumber,
                tool,
                Color.FromArgb(255, color.R, color.G, color.B),
                thickness,
                opacity,
                stroke.DrawingAttributes.FitToCurve,
                optimizedPoints));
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

    private void InitializeToolSettings()
    {
        _toolSettings[EditorToolKind.Select] = new EditorToolSettingsViewModel(EditorToolKind.Select, Colors.Black, 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Pen] = new EditorToolSettingsViewModel(EditorToolKind.Pen, Color.FromRgb(17, 24, 39), 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Highlighter] = new EditorToolSettingsViewModel(EditorToolKind.Highlighter, Color.FromRgb(250, 204, 21), 12, 0.26, true);
        _toolSettings[EditorToolKind.Eraser] = new EditorToolSettingsViewModel(EditorToolKind.Eraser, Colors.White, 12, 1.0, false);
        _toolSettings[EditorToolKind.Shape] = new EditorToolSettingsViewModel(EditorToolKind.Shape, Color.FromRgb(37, 99, 235), 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Lasso] = new EditorToolSettingsViewModel(EditorToolKind.Lasso, Colors.Black, 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Comment] = new EditorToolSettingsViewModel(EditorToolKind.Comment, Color.FromRgb(220, 38, 38), 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Signature] = new EditorToolSettingsViewModel(EditorToolKind.Signature, Colors.Black, 2.8, 1.0, true);

        foreach (var settings in _toolSettings.Values)
        {
            settings.PropertyChanged += (_, _) =>
            {
                if (ReferenceEquals(settings, ActiveToolSettings) || settings.Tool == SelectedTool)
                {
                    ApplyCurrentToolSettingsToWorkspace();
                }
                SaveToolSettings();
            };
        }

        ActiveToolSettings = ResolveToolSettings(SelectedTool);
    }

    private void SaveToolSettings()
    {
        try
        {
            var snapshot = new ToolSettingsSnapshot
            {
                SelectedTool = SelectedTool.ToString(),
            };

            foreach (var (kind, settings) in _toolSettings)
            {
                snapshot.ToolSettings[kind.ToString()] = new ToolSettingsEntry
                {
                    Red = settings.Red,
                    Green = settings.Green,
                    Blue = settings.Blue,
                    Thickness = settings.Thickness,
                    Opacity = settings.Opacity,
                    SmoothLines = settings.SmoothLines,
                };
            }

            foreach (var slot in ColorSlots)
            {
                snapshot.ColorSlots.Add(new ColorSlotEntry
                {
                    Id = slot.Id.ToString(),
                    Red = slot.Color.R,
                    Green = slot.Color.G,
                    Blue = slot.Color.B,
                    IsSelected = slot.IsSelected,
                });
            }

            _toolSettingsStore.Save(snapshot);
        }
        catch
        {
            // Best effort — tool settings persistence is non-critical.
        }
    }

    private void LoadToolSettings()
    {
        try
        {
            var snapshot = _toolSettingsStore.Load();
            if (snapshot is null)
            {
                return;
            }

            if (Enum.TryParse<EditorToolKind>(snapshot.SelectedTool, out var savedTool))
            {
                _selectedTool = savedTool;
            }

            foreach (var (toolName, entry) in snapshot.ToolSettings)
            {
                if (!Enum.TryParse<EditorToolKind>(toolName, out var kind) || !_toolSettings.TryGetValue(kind, out var settings))
                {
                    continue;
                }

                settings.Red = entry.Red;
                settings.Green = entry.Green;
                settings.Blue = entry.Blue;
                settings.Thickness = entry.Thickness;
                settings.Opacity = entry.Opacity;
                settings.SmoothLines = entry.SmoothLines;
            }

            if (snapshot.ColorSlots.Count > 0)
            {
                ColorSlots.Clear();
                foreach (var entry in snapshot.ColorSlots)
                {
                    var id = Guid.TryParse(entry.Id, out var parsed) ? parsed : Guid.NewGuid();
                    ColorSlots.Add(new ColorSlotViewModel(id, Color.FromRgb(entry.Red, entry.Green, entry.Blue), entry.IsSelected));
                }
            }

            ActiveToolSettings = ResolveToolSettings(_selectedTool);
            ApplyCurrentToolSettingsToWorkspace();
        }
        catch
        {
            // Best effort — corrupted settings file shouldn't prevent editor from loading.
        }
    }

    private EditorToolSettingsViewModel ResolveToolSettings(EditorToolKind tool)
    {
        if (_toolSettings.TryGetValue(tool, out var settings))
        {
            return settings;
        }

        var fallback = new EditorToolSettingsViewModel(tool, Colors.Black, 2.5, 1.0, true);
        _toolSettings[tool] = fallback;
        return fallback;
    }

    private void ApplyPresetColor(object? parameter)
    {
        if (parameter is Color color)
        {
            ActiveToolSettings?.ApplyPresetColor(color);
            ApplyCurrentToolSettingsToWorkspace();
        }
    }

    private void SelectColorSlot(object? parameter)
    {
        if (parameter is not ColorSlotViewModel slot || ActiveToolSettings is null)
        {
            return;
        }

        foreach (var colorSlot in ColorSlots)
        {
            colorSlot.IsSelected = ReferenceEquals(colorSlot, slot);
        }

        SelectedColorSlot = slot;
        ActiveToolSettings.ApplyPresetColor(slot.Color);
        ApplyCurrentToolSettingsToWorkspace();
        SaveToolSettings();
    }

    private void EditColorSlot(object? parameter)
    {
        if (parameter is not ColorSlotViewModel slot || ActiveToolSettings is null)
        {
            return;
        }

        foreach (var colorSlot in ColorSlots)
        {
            colorSlot.IsSelected = ReferenceEquals(colorSlot, slot);
        }

        SelectedColorSlot = slot;
        EditingColorSlot = slot;
        ActiveToolSettings.ApplyPresetColor(slot.Color);
        ActiveToolSettings.IsCustomColorPickerOpen = true;
    }

    private void AddColorSlot(object? _)
    {
        if (ActiveToolSettings is null || ColorSlots.Count >= 8)
        {
            return;
        }

        var slot = new ColorSlotViewModel(Guid.NewGuid(), Color.FromRgb(17, 24, 39));
        ColorSlots.Add(slot);
        SelectColorSlot(slot);
        EditingColorSlot = slot;
        ActiveToolSettings.ApplyPresetColor(slot.Color);
        ActiveToolSettings.IsCustomColorPickerOpen = true;
        AddColorSlotCommand.RaiseCanExecuteChanged();
        DeleteColorSlotCommand.RaiseCanExecuteChanged();
    }

    private void DeleteColorSlot(object? parameter)
    {
        if (parameter is not ColorSlotViewModel slot || ColorSlots.Count <= 1)
        {
            return;
        }

        var index = ColorSlots.IndexOf(slot);
        if (index < 0)
        {
            return;
        }

        ColorSlots.RemoveAt(index);
        var fallbackIndex = Math.Clamp(index - 1, 0, ColorSlots.Count - 1);
        var fallbackSlot = ColorSlots[fallbackIndex];
        SelectColorSlot(fallbackSlot);

        if (ReferenceEquals(EditingColorSlot, slot))
        {
            EditingColorSlot = null;
            ActiveToolSettings?.ApplyPresetColor(fallbackSlot.Color);
            if (ActiveToolSettings is not null)
            {
                ActiveToolSettings.IsCustomColorPickerOpen = false;
            }
        }

        AddColorSlotCommand.RaiseCanExecuteChanged();
        DeleteColorSlotCommand.RaiseCanExecuteChanged();
    }

    private void OpenCustomColorPicker()
    {
        if (ActiveToolSettings is not null)
        {
            EditingColorSlot ??= SelectedColorSlot;
            ActiveToolSettings.IsCustomColorPickerOpen = true;
        }
    }

    private void CloseCustomColorPicker()
    {
        if (ActiveToolSettings is not null)
        {
            ActiveToolSettings.IsCustomColorPickerOpen = false;
        }
    }

    private void ApplyCustomColor()
    {
        if (ActiveToolSettings is null)
        {
            return;
        }

        var selectedColor = Color.FromRgb(ActiveToolSettings.Red, ActiveToolSettings.Green, ActiveToolSettings.Blue);
        ActiveToolSettings.ApplyPresetColor(selectedColor);
        if (EditingColorSlot is not null)
        {
            EditingColorSlot.Color = selectedColor;
            SelectedColorSlot = EditingColorSlot;
        }

        ActiveToolSettings.IsCustomColorPickerOpen = false;
        ApplyCurrentToolSettingsToWorkspace();
        SaveToolSettings();
    }

    private void ApplyRgbColorText(object? parameter)
    {
        if (parameter is string rgbText)
        {
            ActiveToolSettings?.ApplyRgbText(rgbText);
            ApplyCurrentToolSettingsToWorkspace();
        }
    }

    public DrawingAttributes CurrentDrawingAttributes
    {
        get
        {
            var settings = ResolveToolSettings(SelectedTool);
            var attributes = new DrawingAttributes
            {
                Color = settings.Color,
                Width = Math.Max(0.5, settings.Thickness),
                Height = Math.Max(0.5, settings.Thickness),
                FitToCurve = settings.SmoothLines,
                IsHighlighter = SelectedTool == EditorToolKind.Highlighter,
                IgnorePressure = SelectedTool == EditorToolKind.Highlighter,
            };

            if (SelectedTool == EditorToolKind.Highlighter)
            {
                attributes.StylusTip = StylusTip.Rectangle;
                attributes.Width = Math.Max(4, settings.Thickness * 0.42);
                attributes.Height = Math.Max(14, settings.Thickness * 1.95);
                attributes.StylusTipTransform = new Matrix(1, -0.12, 0, 1, 0, 0);
                attributes.FitToCurve = true;
            }

            return attributes;
        }
    }

    private void ApplyCurrentToolSettingsToWorkspace()
    {
        RaisePropertyChanged(nameof(CurrentDrawingAttributes));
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

    private void ApplyDocument(PdfDocumentInfo document, bool skipEditableStateLoad = false, bool skipThumbnailRefresh = false)
    {
        _documentVersion++;
        _currentDocument = document;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _pageDocumentLayoutMetrics.Clear();
        _pageHasNativeText.Clear();
        _pageTextSelections.Clear();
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
        ClearSelectedTextStateForCurrentPage();
        CurrentPageLayoutWidth = 0;
        CurrentPageLayoutHeight = 0;
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        TotalPages = document.PageCount;
        CurrentPageNumber = 0;
        RebuildThumbnails();
        SeedPageLayoutMetrics(document);
        if (!skipEditableStateLoad)
        {
            LoadEditableStateIfAvailable(document.FilePath);
        }
        InitializeContinuousPages(document);
        SelectPage(1);
        if (!skipThumbnailRefresh)
        {
            StartThumbnailRefresh(document);
        }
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
        _pageImageAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _pageDocumentLayoutMetrics.Clear();
        _pageHasNativeText.Clear();
        _pageTextSelections.Clear();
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
        CurrentPageHasNativeText = false;
        Thumbnails.Clear();
        ContinuousPages.Clear();
        CancelContinuousPagesRefresh();
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        ClearSelectedTextStateForCurrentPage();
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
        _pageImageAnnotations.Clear();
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

        var imageStorageDir = GetImageStorageDirectory();
        foreach (var imageState in state.Images ?? Array.Empty<HandwritingImageState>())
        {
            if (imageState.PageNumber < 1)
            {
                continue;
            }

            var annotation = new ImageAnnotationViewModel(
                imageState.PageNumber,
                imageState.X,
                imageState.Y,
                imageState.Width,
                imageState.Height,
                imageState.ImageId);

            annotation.Rotation = imageState.Rotation;

            if (Directory.Exists(imageStorageDir))
            {
                var imageFile = Directory.GetFiles(imageStorageDir, imageState.ImageId + ".*").FirstOrDefault();
                if (imageFile != null)
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                    bitmap.UriSource = new Uri(imageFile);
                    bitmap.EndInit();
                    if (bitmap.CanFreeze) bitmap.Freeze();
                    annotation.SetImageForDisplaySize(bitmap,
                        imageState.Width * PageScale,
                        imageState.Height * PageScale);
                }
            }

            GetOrCreatePageImageAnnotations(imageState.PageNumber).Add(annotation);
        }

        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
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
                IgnorePressure = stroke.Tool == EditorToolKind.Highlighter,
            };

            if (stroke.Tool == EditorToolKind.Highlighter)
            {
                drawingAttributes.StylusTip = StylusTip.Rectangle;
                drawingAttributes.Width = Math.Max(4, stroke.Thickness * 0.42);
                drawingAttributes.Height = Math.Max(14, stroke.Thickness * 1.95);
                drawingAttributes.StylusTipTransform = new Matrix(1, -0.12, 0, 1, 0, 0);
            }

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
        RaisePropertyChanged(nameof(CanPanPageWithTouch));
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
        RaisePropertyChanged(nameof(CurrentPageHasNativeText));
    }

    private void RaisePageScalePropertiesChanged()
    {
        RaisePropertyChanged(nameof(PageScale));
        RaisePropertyChanged(nameof(CurrentPageDisplayWidth));
        RaisePropertyChanged(nameof(CurrentPageDisplayHeight));
        RefreshContinuousPageDisplayScale();
        RefreshCurrentPageForScaleChange();
    }

    private void RaisePageDisplaySizePropertiesChanged()
    {
        RaisePropertyChanged(nameof(CurrentPageDisplayWidth));
        RaisePropertyChanged(nameof(CurrentPageDisplayHeight));
        RefreshSelectedTextHighlights();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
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
        RefreshCurrentPageImagePositions();
        RefreshSelectedTextHighlights();
        DebounceScaledPageRefresh();
    }

    private void DebounceScaledPageRefresh()
    {
        try
        {
            _pageScaleRefreshDebounceCancellationSource?.Cancel();
        }
        catch
        {
        }
        finally
        {
            _pageScaleRefreshDebounceCancellationSource?.Dispose();
        }

        if (CurrentPageNumber <= 0 || !HasDocument)
        {
            _pageScaleRefreshDebounceCancellationSource = null;
            return;
        }

        var cancellationSource = new CancellationTokenSource();
        _pageScaleRefreshDebounceCancellationSource = cancellationSource;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(120, cancellationSource.Token).ConfigureAwait(false);
                if (cancellationSource.IsCancellationRequested)
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (!cancellationSource.IsCancellationRequested && CurrentPageNumber > 0 && HasDocument)
                    {
                        StartCurrentPageRefresh(CurrentPageNumber);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
        });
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

    private void RefreshCurrentPageImagePositions()
    {
        foreach (var image in CurrentPageImageAnnotations)
        {
            image.UpdateDisplayBounds(PageScale);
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
            await _thumbnailService.RenderThumbnailsIncrementalAsync(
                document,
                (pageNumber, image) =>
                {
                    if (cancellationToken.IsCancellationRequested || versionAtStart != _thumbnailGenerationVersion)
                    {
                        return;
                    }

                    RunOnUiThread(() =>
                    {
                        var thumbnail = Thumbnails.FirstOrDefault(item => item.PageNumber == pageNumber);
                        if (thumbnail is not null)
                        {
                            thumbnail.PreviewImage = image;
                        }
                    });
                },
                cancellationToken).ConfigureAwait(false);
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
                    UpdateContinuousPageImage(pageNumber, pageImage);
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
        if (CurrentPageNumber > 0 && TryGetPageLayoutMetrics(CurrentPageNumber, out var existingLayoutWidth, out var existingLayoutHeight) && existingLayoutWidth > 0 && existingLayoutHeight > 0)
        {
            return;
        }

        if (image is not BitmapSource bitmapSource || bitmapSource.PixelWidth <= 0 || bitmapSource.PixelHeight <= 0)
        {
            SetPageLayoutMetrics(CurrentPageNumber, 0, 0);
            return;
        }

        var scale = Math.Max(0.0001, PageScale);
        SetPageLayoutMetrics(CurrentPageNumber, bitmapSource.PixelWidth / scale, bitmapSource.PixelHeight / scale);
    }

    private void SeedPageLayoutMetrics(PdfDocumentInfo document)
    {
        if (document.PageLayouts is null)
        {
            return;
        }

        for (var index = 0; index < document.PageLayouts.Count; index++)
        {
            var layout = document.PageLayouts[index];
            _pageDocumentLayoutMetrics[index + 1] = (layout.Width, layout.Height);
            SetPageLayoutMetrics(index + 1, layout.Width, layout.Height);
            SetPageNativeTextState(index + 1, layout.HasNativeText);
        }
    }

    private void InitializeContinuousPages(PdfDocumentInfo document)
    {
        ContinuousPages.Clear();
        for (var pageNumber = 1; pageNumber <= document.PageCount; pageNumber++)
        {
            var inkStrokes = GetOrCreatePageInkStrokes(pageNumber);
            var shapeAnnotations = GetOrCreatePageShapeAnnotations(pageNumber);
            var commentAnnotations = GetOrCreatePageCommentAnnotations(pageNumber);
            var imageAnnotations = GetOrCreatePageImageAnnotations(pageNumber);

            // Track dirty state for all pages, not just the current one
            TrackInkCollection(inkStrokes);
            foreach (var comment in commentAnnotations)
            {
                TrackCommentAnnotation(comment);
            }

            var item = new ContinuousPageItemViewModel(pageNumber, inkStrokes, shapeAnnotations, commentAnnotations, imageAnnotations);
            if (_pageLayoutMetrics.TryGetValue(pageNumber, out var layout))
            {
                item.LayoutWidth = layout.LayoutWidth;
                item.LayoutHeight = layout.LayoutHeight;
            }

            if (_pageHasNativeText.TryGetValue(pageNumber, out var hasNativeText))
            {
                item.HasNativeText = hasNativeText;
            }

            item.DisplayScale = Math.Max(0.5, PageScale);

            ContinuousPages.Add(item);
        }

        if (PageDisplayMode == PageDisplayMode.Continuous)
        {
            StartContinuousPagesRefresh();
        }
    }

    private void ClearContinuousPageHighlights()
    {
        foreach (var page in ContinuousPages)
        {
            page.SelectionHighlights.Clear();
        }
    }

    private void UpdateContinuousPageImage(int pageNumber, ImageSource? pageImage)
    {
        var item = ContinuousPages.FirstOrDefault(candidate => candidate.PageNumber == pageNumber);
        if (item is null)
        {
            return;
        }

        item.PageImage = pageImage;
        if (_pageLayoutMetrics.TryGetValue(pageNumber, out var layout))
        {
            item.LayoutWidth = layout.LayoutWidth;
            item.LayoutHeight = layout.LayoutHeight;
        }

        if (_pageHasNativeText.TryGetValue(pageNumber, out var hasNativeText))
        {
            item.HasNativeText = hasNativeText;
        }

        item.DisplayScale = Math.Max(0.5, PageScale);
    }

    private void RefreshContinuousPageDisplayScale()
    {
        var effectiveScale = Math.Max(0.5, PageScale);
        foreach (var page in ContinuousPages)
        {
            page.DisplayScale = effectiveScale;
        }

        // In continuous mode, re-render visible pages at the new scale WITHOUT clearing existing images.
        // Old images stay visible as placeholders — no white flash.
        if (PageDisplayMode == PageDisplayMode.Continuous && _currentDocument is not null && ContinuousPages.Count > 0)
        {
            RefreshContinuousPagesAroundCurrent(forceRender: true);
        }
    }

    private void CancelContinuousPagesRefresh()
    {
        _continuousPagesRenderCancellationSource?.Cancel();
        _continuousPagesRenderCancellationSource?.Dispose();
        _continuousPagesRenderCancellationSource = null;
    }

    private void StartContinuousPagesRefresh()
    {
        CancelContinuousPagesRefresh();

        if (_currentDocument is null || ContinuousPages.Count == 0)
        {
            return;
        }

        var versionAtStart = ++_continuousPagesRenderVersion;
        var cancellationSource = new CancellationTokenSource();
        _continuousPagesRenderCancellationSource = cancellationSource;

        _continuousPagesRenderTask = RefreshContinuousPagesAroundAsync(_currentDocument, CurrentPageNumber, false, versionAtStart, cancellationSource.Token);
    }

    /// <summary>
    /// Called from scroll handler to render pages around the current viewport.
    /// Cancels any in-progress render and starts a new viewport-prioritized render.
    /// </summary>
    public void RefreshContinuousPagesAroundCurrent(bool forceRender = false)
    {
        if (PageDisplayMode != PageDisplayMode.Continuous || _currentDocument is null || ContinuousPages.Count == 0)
        {
            return;
        }

        CancelContinuousPagesRefresh();

        var versionAtStart = ++_continuousPagesRenderVersion;
        var cancellationSource = new CancellationTokenSource();
        _continuousPagesRenderCancellationSource = cancellationSource;

        _continuousPagesRenderTask = RefreshContinuousPagesAroundAsync(_currentDocument, CurrentPageNumber, forceRender, versionAtStart, cancellationSource.Token);
    }

    private async Task RefreshContinuousPagesAroundAsync(PdfDocumentInfo document, int centerPage, bool forceRender, int versionAtStart, CancellationToken cancellationToken)
    {
        const int bufferPages = 4;

        try
        {
            var totalPages = ContinuousPages.Count;
            if (totalPages == 0 || centerPage < 1)
            {
                return;
            }

            // Build render order: center page first, then expand outward in waves
            var renderOrder = new List<int> { centerPage };
            for (int offset = 1; offset <= bufferPages; offset++)
            {
                if (centerPage + offset <= totalPages)
                {
                    renderOrder.Add(centerPage + offset);
                }

                if (centerPage - offset >= 1)
                {
                    renderOrder.Add(centerPage - offset);
                }
            }

            var nearPageCount = renderOrder.Count;

            foreach (var pageNumber in renderOrder)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var item = ContinuousPages.FirstOrDefault(p => p.PageNumber == pageNumber);
                if (item is null)
                {
                    continue;
                }

                var isNearPage = renderOrder.IndexOf(pageNumber) < nearPageCount;
                if (!isNearPage && item.PageImage is not null)
                {
                    continue;
                }

                if (!forceRender && item.PageImage is not null)
                {
                    continue;
                }

                var image = await _pageImageService.RenderPageAsync(document, pageNumber, Math.Max(0.5, PageScale), cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || versionAtStart != _continuousPagesRenderVersion)
                {
                    return;
                }

                RunOnUiThread(() => UpdateContinuousPageImage(pageNumber, image));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private bool ApplyPageLayoutMetrics(int pageNumber)
    {
        if (TryGetPageLayoutMetrics(pageNumber, out var layoutWidth, out var layoutHeight))
        {
            CurrentPageLayoutWidth = layoutWidth;
            CurrentPageLayoutHeight = layoutHeight;
            ApplyPageNativeTextState(pageNumber);
            return true;
        }

        CurrentPageHasNativeText = false;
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

    private void SetPageNativeTextState(int pageNumber, bool hasNativeText)
    {
        if (pageNumber < 1)
        {
            return;
        }

        _pageHasNativeText[pageNumber] = hasNativeText;

        if (pageNumber == CurrentPageNumber)
        {
            CurrentPageHasNativeText = hasNativeText;
        }
    }

    private void ApplyPageNativeTextState(int pageNumber)
    {
        if (_pageHasNativeText.TryGetValue(pageNumber, out var hasNativeText))
        {
            CurrentPageHasNativeText = hasNativeText;
            return;
        }

        CurrentPageHasNativeText = false;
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

    private bool TryGetDocumentPageLayoutMetrics(int pageNumber, out double layoutWidth, out double layoutHeight)
    {
        if (_pageDocumentLayoutMetrics.TryGetValue(pageNumber, out var metrics))
        {
            layoutWidth = metrics.LayoutWidth;
            layoutHeight = metrics.LayoutHeight;
            return true;
        }

        layoutWidth = 0;
        layoutHeight = 0;
        return false;
    }

    private sealed record PdfTextSelectionState(string Text, IReadOnlyList<Rect> HighlightBounds, Size DisplaySize);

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

internal sealed class ImageAnnotationSnapshot
{
    public required string ImageId { get; init; }
    public required int PageNumber { get; init; }
    public required string ActionType { get; init; } // "Insert", "Delete", "Transform"
    public double BaseX { get; init; }
    public double BaseY { get; init; }
    public double BaseWidth { get; init; }
    public double BaseHeight { get; init; }
    public double Rotation { get; init; }
    public string? ImageExtension { get; init; }
}
