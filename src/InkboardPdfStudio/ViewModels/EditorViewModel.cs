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
    private const int MaxCachedPageImages = 8;
    private const int ContinuousPageBuffer = 2;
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
    private EditorToolKind _lastDrawingTool = EditorToolKind.Pen;
    private bool _isTemporaryEraserActive;
    private bool _isTemporarySelectionActive;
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
    private bool _isInteractiveZooming;
    private string _currentPageRenderErrorMessage = string.Empty;
    private bool _hasUnsavedChanges;
    private bool _hasEditableSelection;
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
    private CancellationTokenSource? _continuousScaleRefreshDebounceCancellationSource;
    private CancellationTokenSource? _whiteboardRecoverySaveDebounceCancellationSource;
    private readonly object _pageImageCacheLock = new();
    private readonly Dictionary<(int PageNumber, int ScaleBucket), ImageSource> _pageImageCache = new();
    private readonly Dictionary<(int PageNumber, int ScaleBucket), LinkedListNode<(int PageNumber, int ScaleBucket)>> _pageImageCacheNodes = new();
    private readonly LinkedList<(int PageNumber, int ScaleBucket)> _pageImageCacheRecency = new();
    private readonly Dictionary<int, StrokeCollection> _pageInkStrokes = new();
    private readonly HashSet<StrokeCollection> _trackedStrokeCollections = new();
    private readonly HashSet<CommentAnnotationViewModel> _trackedComments = new();
    private readonly HashSet<ShapeAnnotationViewModel> _trackedShapes = new();
    private IRecentDocumentsService _recentDocumentsService = new RecentDocumentsService();
    private EditorToolSettingsViewModel? _activeToolSettings;
    private ColorSlotViewModel? _selectedColorSlot;
    private ColorSlotViewModel? _editingColorSlot;
    private readonly IPageOperationService _pageOperationService;
    private readonly IWhiteboardDocumentService _whiteboardDocumentService;
    private readonly IWhiteboardRecoveryService _whiteboardRecoveryService;
    private DocumentKind _documentKind = DocumentKind.Pdf;
    private double _whiteboardCanvasWidth = WhiteboardDocument.DefaultCanvasWidth;
    private double _whiteboardCanvasHeight = WhiteboardDocument.DefaultCanvasHeight;
    private double _whiteboardOffsetX = WhiteboardDocument.DefaultCanvasWidth / 2;
    private double _whiteboardOffsetY = WhiteboardDocument.DefaultCanvasHeight / 2;
    private double _whiteboardZoom = 1;
    private int _whiteboardViewportCoordinateSpaceVersion = WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion;
    private WhiteboardAppearance _whiteboardAppearance = WhiteboardAppearance.Default;
    private WhiteboardExpansionRestrictions _whiteboardExpansionRestrictions = WhiteboardExpansionRestrictions.None;
    private bool _isAdjustingWhiteboardWorld;
    private bool _discardWhiteboardRecoveryOnClose;
    private bool _closePersistenceCompleted;
    private bool _isInitialWhiteboardViewportPending;
    private bool _isPageManagerOpen;
    private bool _isAddPageOpen;
    private bool _isWhiteMarginOpen;
    private bool _isWhiteboardAppearancePickerOpen;
    private bool _isPageOperationInProgress;
    private bool _isCommentActionOpen;
    private bool _isCommentEditorOpen;
    private bool _isDeleteConfirmationOpen;
    private bool _isLayerPanelOpen;
    private bool _isLayerNameOpen;
    private bool _isLayerEditorOpen;
    private CommentAnnotationViewModel? _pendingComment;
    private CommentAnnotationViewModel? _activeComment;
    private CommentAnnotationViewModel? _commentToDelete;
    private DocumentLayerViewModel? _layerToDelete;
    private DocumentLayerViewModel? _activeLayer;
    private string _layerNameDraft = string.Empty;
    private ImageSource?[]? _pendingThumbnailPreviews;
    private int _copiedPageNumber;
    private ObservableCollection<Views.Controls.PageManagerItemViewModel> _pageManagerItems = new();
    private ObservableCollection<DocumentLayerViewModel> _documentLayers = new();
    private readonly HashSet<DocumentLayerViewModel> _trackedLayers = new();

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

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService, IClipboardService clipboardService, IHandwritingPersistenceService handwritingPersistenceService, IPageOperationService? pageOperationService = null, IWhiteboardDocumentService? whiteboardDocumentService = null, IWhiteboardRecoveryService? whiteboardRecoveryService = null)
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
        _whiteboardDocumentService = whiteboardDocumentService ?? new WhiteboardDocumentService();
        _whiteboardRecoveryService = whiteboardRecoveryService ?? new WhiteboardRecoveryService(documentService: _whiteboardDocumentService);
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
        ToggleRecognitionModeCommand = new RelayCommand(ToggleRecognitionMode, () => IsPdfDocument);
        ToggleThumbnailSidebarCommand = new RelayCommand(ToggleThumbnailSidebar);
        SetPageDisplayModeCommand = new RelayCommand(parameter => SetPageDisplayMode(parameter), _ => IsPdfDocument && HasDocument);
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
        MergeDocumentCommand = new RelayCommand(_ => MergeDocument(), _ => IsPdfDocument && HasDocument);
        ApplyPresetColorCommand = new RelayCommand(ApplyPresetColor);
        ApplyRgbColorCommand = new RelayCommand(ApplyRgbColorText);
        OpenCustomColorPickerCommand = new RelayCommand(OpenCustomColorPicker);
        CloseCustomColorPickerCommand = new RelayCommand(CloseCustomColorPicker);
        ApplyCustomColorCommand = new RelayCommand(ApplyCustomColor);
        SelectColorSlotCommand = new RelayCommand(SelectColorSlot);
        EditColorSlotCommand = new RelayCommand(EditColorSlot);
        AddColorSlotCommand = new RelayCommand(AddColorSlot, _ => ColorSlots.Count < 8);
        DeleteColorSlotCommand = new RelayCommand(DeleteColorSlot, _ => ColorSlots.Count > 1);
        OpenPageManagerCommand = new RelayCommand(_ => OpenPageManager(), _ => IsPdfDocument && HasDocument);
        OpenAddPageCommand = new RelayCommand(_ => OpenAddPage(), _ => IsPdfDocument && HasDocument);
         OpenWhiteMarginCommand = new RelayCommand(_ => OpenWhiteMargin(), _ => IsPdfDocument && HasDocument);
         ClosePopupCommand = new RelayCommand(_ => CloseAllPopups());
         OpenCommentCommand = new RelayCommand(parameter => OpenComment(parameter as CommentAnnotationViewModel));
         CreateTextCommentCommand = new RelayCommand(_ => CreateTextComment());
         OpenLayerNameCommand = new RelayCommand(_ => BeginCreateLayer());
         CreateLayerCommand = new RelayCommand(_ => CreateLayer(LayerNameDraft));
         CloseCommentCommand = new RelayCommand(_ => CloseCommentEditor());
         RequestDeleteCommentCommand = new RelayCommand(parameter => RequestDeleteComment(parameter as CommentAnnotationViewModel));
         RequestDeleteLayerCommand = new RelayCommand(parameter => RequestDeleteLayer(parameter as DocumentLayerViewModel));
         ConfirmDeleteCommentCommand = new RelayCommand(_ => ConfirmDeleteComment());
         CancelDeleteCommentCommand = new RelayCommand(_ => CancelDeleteComment());
         ToggleLayerPanelCommand = new RelayCommand(_ => ToggleLayerPanel());
         CloseLayerPanelCommand = new RelayCommand(_ => IsLayerPanelOpen = false);
         OpenLayerCommand = new RelayCommand(parameter => OpenLayer(parameter as DocumentLayerViewModel));
         OpenMainDocumentCommand = new RelayCommand(_ => CloseLayerEditor());
         CloseLayerEditorCommand = new RelayCommand(_ => CloseLayerEditor());
         ToggleWhiteboardAppearancePickerCommand = new RelayCommand(_ => ToggleWhiteboardAppearancePicker(), _ => IsWhiteboardDocument);
        SetWhiteboardBackgroundColorCommand = new RelayCommand(SetWhiteboardBackgroundColor, _ => IsWhiteboardDocument);
        SetWhiteboardPatternCommand = new RelayCommand(SetWhiteboardPattern, _ => IsWhiteboardDocument);
        InsertImageCommand = new RelayCommand(_ => InsertImageFromFile());
        ExportDocumentCommand = new RelayCommand(_ => ExportDocument());
        RotateSelectedImagesCommand = new RelayCommand(_ => RotateSelectedImages());
        DeleteCurrentPageCommand = new AsyncRelayCommand(
            _ => DeletePageTransactionalAsync(CurrentPageNumber),
            () => IsPdfDocument && HasDocument && TotalPages > 1,
            exception => MessageBox.Show(
                $"删除当前页失败：{exception.Message}",
                "页面操作",
                MessageBoxButton.OK,
                MessageBoxImage.Error));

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

    public DocumentKind DocumentKind
    {
        get => _documentKind;
        private set
        {
            if (SetProperty(ref _documentKind, value))
            {
                RaisePropertyChanged(nameof(IsPdfDocument));
                RaisePropertyChanged(nameof(IsWhiteboardDocument));
                if (IsWhiteboardDocument)
                {
                    IsPageManagerOpen = false;
                    IsAddPageOpen = false;
                    IsWhiteMarginOpen = false;
                    IsRecognitionModeEnabled = false;
                    if (PageDisplayMode != PageDisplayMode.SinglePage)
                    {
                        PageDisplayMode = PageDisplayMode.SinglePage;
                        RaisePropertyChanged(nameof(IsSinglePageMode));
                        RaisePropertyChanged(nameof(IsContinuousPageMode));
                    }
                }
                else
                {
                    IsWhiteboardAppearancePickerOpen = false;
                }
                RaisePropertyChanged(nameof(IsAnyPopupOpen));
                DeleteCurrentPageCommand.RaiseCanExecuteChanged();
                RaiseDocumentKindCommandStatesChanged();
            }
        }
    }

    public bool IsPdfDocument => DocumentKind == DocumentKind.Pdf;
    public bool IsWhiteboardDocument => DocumentKind == DocumentKind.Whiteboard;
    public bool IsInitialWhiteboardViewportPending => _isInitialWhiteboardViewportPending;
    public double WhiteboardCanvasWidth => _whiteboardCanvasWidth;
    public double WhiteboardCanvasHeight => _whiteboardCanvasHeight;
    public double WhiteboardCenterX => _whiteboardOffsetX;
    public double WhiteboardCenterY => _whiteboardOffsetY;
    public int WhiteboardViewportCoordinateSpaceVersion => _whiteboardViewportCoordinateSpaceVersion;
    public double WhiteboardZoom
    {
        get => _whiteboardZoom;
        private set => SetProperty(ref _whiteboardZoom, value);
    }
    public double WhiteboardInverseZoom => 1.0 / Math.Max(0.1, WhiteboardZoom);
    public string WhiteboardZoomDisplay => $"{Math.Round(WhiteboardZoom * 100):0}%";
    public WhiteboardAppearance WhiteboardAppearance
    {
        get => _whiteboardAppearance;
        private set
        {
            if (SetProperty(ref _whiteboardAppearance, value))
            {
                RaisePropertyChanged(nameof(WhiteboardBackgroundColor));
                RaisePropertyChanged(nameof(WhiteboardPattern));
            }
        }
    }
    public string WhiteboardBackgroundColor => WhiteboardAppearance.BackgroundColor;
    public WhiteboardBackgroundPattern WhiteboardPattern => WhiteboardAppearance.Pattern;
    public bool IsWhiteboardTopExpansionBlocked
    {
        get => _whiteboardExpansionRestrictions.TopBlocked;
        set => UpdateWhiteboardExpansionRestrictions(topBlocked: value);
    }

    public ObservableCollection<DocumentLayerViewModel> DocumentLayers
    {
        get => _documentLayers;
        private set => SetProperty(ref _documentLayers, value);
    }
    public bool IsWhiteboardBottomExpansionBlocked
    {
        get => _whiteboardExpansionRestrictions.BottomBlocked;
        set => UpdateWhiteboardExpansionRestrictions(bottomBlocked: value);
    }
    public bool IsWhiteboardLeftExpansionBlocked
    {
        get => _whiteboardExpansionRestrictions.LeftBlocked;
        set => UpdateWhiteboardExpansionRestrictions(leftBlocked: value);
    }
    public bool IsWhiteboardRightExpansionBlocked
    {
        get => _whiteboardExpansionRestrictions.RightBlocked;
        set => UpdateWhiteboardExpansionRestrictions(rightBlocked: value);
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

    public bool IsInteractiveZooming
    {
        get => _isInteractiveZooming;
        private set
        {
            if (SetProperty(ref _isInteractiveZooming, value))
            {
                foreach (var page in ContinuousPages)
                {
                    page.IsInteractiveScaling = value;
                }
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
                DeleteCurrentPageCommand.RaiseCanExecuteChanged();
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
                DeleteCurrentPageCommand.RaiseCanExecuteChanged();
                RaiseDocumentKindCommandStatesChanged();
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

    private static Rect ScaleRectAroundPivot(Rect rect, Point pivotPoint, double scaleFactor)
        => ScaleRectAroundPivot(rect, pivotPoint, scaleFactor, scaleFactor);

    private static Rect ScaleRectAroundPivot(
        Rect rect,
        Point pivotPoint,
        double scaleX,
        double scaleY)
    {
        var left = pivotPoint.X + ((rect.Left - pivotPoint.X) * scaleX);
        var top = pivotPoint.Y + ((rect.Top - pivotPoint.Y) * scaleY);
        var right = pivotPoint.X + ((rect.Right - pivotPoint.X) * scaleX);
        var bottom = pivotPoint.Y + ((rect.Bottom - pivotPoint.Y) * scaleY);

        return new Rect(
            Math.Min(left, right),
            Math.Min(top, bottom),
            Math.Abs(right - left),
            Math.Abs(bottom - top));
    }

    public string CurrentPageStatus => TotalPages == 0
        ? "\u6682\u65E0\u9875\u9762"
        : FormattableString.Invariant($"\u7B2C {CurrentPageNumber} / \u5171 {TotalPages} \u9875");

    public bool CanGoToPreviousPage => CurrentPageNumber > 1;
    public bool CanGoToNextPage => CurrentPageNumber < TotalPages;
    public bool HasDocument => !string.IsNullOrWhiteSpace(DocumentPath) && TotalPages > 0;
    public bool CanPanPageWithTouch => HasDocument && InputTool == EditorToolKind.Select;
    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }
    public bool HasDocumentLoadError => !string.IsNullOrWhiteSpace(DocumentLoadErrorMessage);
    public bool HasCurrentPageRenderError => !string.IsNullOrWhiteSpace(CurrentPageRenderErrorMessage);
    public bool ShowWorkspacePlaceholder => !HasDocument || IsInitializingDocument || HasDocumentLoadError ||
                                            (IsPdfDocument && CurrentPageImage is null);
    public bool HasSelectedAnnotations => CurrentPageCommentAnnotations.Any(comment => comment.IsSelected) ||
                                          CurrentPageShapeAnnotations.Any(shape => shape.IsSelected) ||
                                          CurrentPageImageAnnotations.Any(img => img.IsSelected);
    public bool HasSelectedImageAnnotations => CurrentPageImageAnnotations.Any(image => image.IsSelected);

    public bool HasEditableSelection
    {
        get => _hasEditableSelection;
        private set => SetProperty(ref _hasEditableSelection, value);
    }

    public void SetEditableSelectionState(bool hasSelection)
    {
        HasEditableSelection = hasSelection || HasSelectedAnnotations;
        CommandManager.InvalidateRequerySuggested();
    }

    private Size GetCommentInteractionSize()
    {
        var zoom = IsWhiteboardDocument ? Math.Max(0.1, WhiteboardZoom) : 1.0;
        return new Size(28 / zoom, 28 / zoom);
    }

    private Rect GetCommentInteractionBounds(CommentAnnotationViewModel comment)
    {
        var size = GetCommentInteractionSize();
        return new Rect(comment.X, comment.Y, size.Width, size.Height);
    }

    public Rect GetSelectedAnnotationBounds()
    {
        Rect? bounds = null;

        foreach (var comment in CurrentPageCommentAnnotations.Where(comment => comment.IsSelected))
        {
            var commentBounds = GetCommentInteractionBounds(comment);
            bounds = bounds.HasValue ? Rect.Union(bounds.Value, commentBounds) : commentBounds;
        }

        foreach (var shape in CurrentPageShapeAnnotations.Where(shape => shape.IsSelected))
        {
            var shapeBounds = new Rect(shape.X, shape.Y, shape.Width, shape.Height);
            bounds = bounds.HasValue ? Rect.Union(bounds.Value, shapeBounds) : shapeBounds;
        }

        foreach (var image in CurrentPageImageAnnotations.Where(image => image.IsSelected))
        {
            var imageBounds = new Rect(image.X, image.Y, image.Width, image.Height);
            bounds = bounds.HasValue ? Rect.Union(bounds.Value, imageBounds) : imageBounds;
        }

        return bounds ?? Rect.Empty;
    }

    public HandwritingDocumentState CaptureCurrentHandwritingDocumentState()
        => BuildHandwritingDocumentState();

    public void RestoreHandwritingDocumentState(HandwritingDocumentState state)
    {
        if (!HasDocument || state is null)
        {
            return;
        }

        ApplyEditableState(state);
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
        TrackCurrentPageStateForDirtyTracking();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
        MarkDocumentDirty();
    }

    public int ScaleSelectedAnnotations(double scaleFactor, Point pivotPoint)
        => ScaleSelectedAnnotations(scaleFactor, scaleFactor, pivotPoint);

    public int ScaleSelectedAnnotations(double scaleX, double scaleY, Point pivotPoint)
    {
        if (CurrentPageNumber <= 0 || CurrentPageLayoutWidth <= 0 || CurrentPageLayoutHeight <= 0)
        {
            return 0;
        }

        if ((Math.Abs(scaleX - 1.0) < 0.001 && Math.Abs(scaleY - 1.0) < 0.001) ||
            double.IsNaN(scaleX) || double.IsInfinity(scaleX) ||
            double.IsNaN(scaleY) || double.IsInfinity(scaleY))
        {
            return 0;
        }

        var scaledCount = 0;
        var basePageSize = new Size(CurrentPageLayoutWidth, CurrentPageLayoutHeight);
        var interactionScale = IsWhiteboardDocument ? 1.0 : PageScale;

        foreach (var shape in CurrentPageShapeAnnotations.Where(shape => shape.IsSelected))
        {
            var scaledBounds = ScaleRectAroundPivot(
                new Rect(shape.X, shape.Y, shape.Width, shape.Height),
                pivotPoint,
                scaleX,
                scaleY);
            shape.ScaleFromDisplayBounds(scaledBounds, interactionScale, basePageSize);
            scaledCount++;
        }

        foreach (var comment in CurrentPageCommentAnnotations.Where(comment => comment.IsSelected))
        {
            comment.ScaleAroundDisplayPoint(
                scaleX,
                scaleY,
                pivotPoint,
                interactionScale,
                basePageSize,
                GetCommentInteractionSize());
            scaledCount++;
        }

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.ScaleAroundDisplayPoint(scaleX, scaleY, pivotPoint, interactionScale, basePageSize);
            scaledCount++;
        }

        if (scaledCount > 0)
        {
            MarkDocumentDirty();
        }

        return scaledCount;
    }
    public string WorkspaceStatusTitle => IsInitializingDocument
        ? "\u6B63\u5728\u6253\u5F00\u6587\u6863"
        : IsCurrentPageRendering
            ? "\u6B63\u5728\u6E32\u67D3\u5F53\u524D\u9875\u9762"
        : HasDocumentLoadError
            ? "\u793A\u4F8B PDF \u52A0\u8F7D\u5931\u8D25"
            : HasCurrentPageRenderError
                ? "\u5F53\u524D\u9875\u9762\u6E32\u67D3\u5931\u8D25"
            : "\u5C1A\u672A\u6253\u5F00 PDF";
    public string WorkspaceStatusDescription => IsInitializingDocument
        ? "\u754C\u9762\u5DF2\u5C31\u7EEA\uFF0C\u6587\u6863\u5185\u5BB9\u6B63\u5728\u540E\u53F0\u52A0\u8F7D\u3002"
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
                RaisePropertyChanged(nameof(InputTool));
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

    public bool IsCommentActionOpen
    {
        get => _isCommentActionOpen;
        private set => SetProperty(ref _isCommentActionOpen, value);
    }

    public bool IsCommentEditorOpen
    {
        get => _isCommentEditorOpen;
        private set => SetProperty(ref _isCommentEditorOpen, value);
    }

    public bool IsDeleteConfirmationOpen
    {
        get => _isDeleteConfirmationOpen;
        private set => SetProperty(ref _isDeleteConfirmationOpen, value);
    }

    public bool IsLayerPanelOpen
    {
        get => _isLayerPanelOpen;
        private set => SetProperty(ref _isLayerPanelOpen, value);
    }

    public bool IsLayerNameOpen
    {
        get => _isLayerNameOpen;
        private set => SetProperty(ref _isLayerNameOpen, value);
    }

    public bool IsLayerEditorOpen
    {
        get => _isLayerEditorOpen;
        private set => SetProperty(ref _isLayerEditorOpen, value);
    }

    public CommentAnnotationViewModel? PendingComment
    {
        get => _pendingComment;
        private set => SetProperty(ref _pendingComment, value);
    }

    public CommentAnnotationViewModel? ActiveComment
    {
        get => _activeComment;
        private set => SetProperty(ref _activeComment, value);
    }

    public DocumentLayerViewModel? ActiveLayer
    {
        get => _activeLayer;
        private set => SetProperty(ref _activeLayer, value);
    }

    public string LayerNameDraft
    {
        get => _layerNameDraft;
        set => SetProperty(ref _layerNameDraft, value);
    }

    public bool IsWhiteboardAppearancePickerOpen
    {
        get => _isWhiteboardAppearancePickerOpen;
        private set => SetProperty(ref _isWhiteboardAppearancePickerOpen, value);
    }

    public bool IsPageOperationInProgress
    {
        get => _isPageOperationInProgress;
        private set => SetProperty(ref _isPageOperationInProgress, value);
    }

    // The whiteboard appearance picker is an in-canvas, non-modal panel. It must not
    // participate in the editor-wide popup layer, which would place a click-blocking scrim over it.
    public bool IsAnyPopupOpen =>
        (IsPdfDocument && (IsPageManagerOpen || IsAddPageOpen || IsWhiteMarginOpen)) ||
        IsCommentActionOpen || IsDeleteConfirmationOpen || IsLayerNameOpen || IsLayerEditorOpen;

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
    public RelayCommand OpenCommentCommand { get; }
    public RelayCommand CreateTextCommentCommand { get; }
    public RelayCommand OpenLayerNameCommand { get; }
    public RelayCommand CreateLayerCommand { get; }
    public RelayCommand CloseCommentCommand { get; }
    public RelayCommand RequestDeleteCommentCommand { get; }
    public RelayCommand RequestDeleteLayerCommand { get; }
    public RelayCommand ConfirmDeleteCommentCommand { get; }
    public RelayCommand CancelDeleteCommentCommand { get; }
    public RelayCommand ToggleLayerPanelCommand { get; }
    public RelayCommand CloseLayerPanelCommand { get; }
    public RelayCommand OpenLayerCommand { get; }
    public RelayCommand OpenMainDocumentCommand { get; }
    public RelayCommand CloseLayerEditorCommand { get; }
    public RelayCommand ToggleWhiteboardAppearancePickerCommand { get; }
    public RelayCommand SetWhiteboardBackgroundColorCommand { get; }
    public RelayCommand SetWhiteboardPatternCommand { get; }
    public RelayCommand InsertImageCommand { get; }
    public RelayCommand ExportDocumentCommand { get; }
    public RelayCommand RotateSelectedImagesCommand { get; }
    public AsyncRelayCommand DeleteCurrentPageCommand { get; }
    public ICommand? GoHomeCommand { get; set; }
    public Func<WhiteboardViewportSnapshot?>? WhiteboardViewportSnapshotProvider { get; set; }
    public Func<bool>? PendingInkCommitProvider { get; set; }

    public void SelectTool(EditorToolKind tool)
    {
        if (tool is EditorToolKind.Pen or EditorToolKind.Highlighter)
        {
            _lastDrawingTool = tool;
        }
        SelectedTool = tool;
        ActiveToolSettings = ResolveToolSettings(tool);
        ApplyCurrentToolSettingsToWorkspace();
        SaveToolSettings();
    }

    public void BeginTemporaryEraser()
        => IsTemporaryEraserActive = true;

    public void EndTemporaryEraser()
        => IsTemporaryEraserActive = false;

    public void BeginTemporarySelection()
        => IsTemporarySelectionActive = true;

    public void EndTemporarySelection()
        => IsTemporarySelectionActive = false;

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

    public void SetPageDisplayMode(PageDisplayMode mode)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return;
        }

        if (PageDisplayMode == mode)
        {
            return;
        }

        PageDisplayMode = mode;
        RaisePropertyChanged(nameof(IsSinglePageMode));
        RaisePropertyChanged(nameof(IsContinuousPageMode));

        if (mode == PageDisplayMode.Continuous)
        {
            InitializeContinuousPages(_currentDocument!);
            StartContinuousPagesRefresh();
        }
        else
        {
            ClearContinuousPageHighlights();
        }
    }

    private void SetPageDisplayMode(object? parameter)
    {
        if (parameter is PageDisplayMode mode)
        {
            SetPageDisplayMode(mode);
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

        var commentSize = GetCommentInteractionSize();
        var center = displayPosition;
        if (CurrentPageCommentAnnotations.Any(comment =>
            IsPointWithinCommentForbiddenZone(comment, center)))
        {
            return null;
        }

        var clampedX = Math.Clamp(displayPosition.X - (commentSize.Width / 2), 0, Math.Max(0, CurrentPageDisplayWidth - commentSize.Width));
        var clampedY = Math.Clamp(displayPosition.Y - (commentSize.Height / 2), 0, Math.Max(0, CurrentPageDisplayHeight - commentSize.Height));
        var comment = CommentAnnotationViewModel.Create(CurrentPageNumber, new Point(clampedX, clampedY), PageScale, text);

        var comments = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        comments.Add(comment);
        CurrentPageCommentAnnotations = comments;
        TrackCommentAnnotation(comment);
        MarkDocumentDirty();
        RefreshCurrentPageCommentPositions();
        PendingComment = comment;
        IsCommentActionOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));

        return comment;
    }

    private bool IsPointWithinCommentForbiddenZone(CommentAnnotationViewModel comment, Point point)
    {
        var bounds = GetCommentInteractionBounds(comment);
        bounds.Inflate(22, 22);
        return bounds.Contains(point);
    }

    public void OpenComment(CommentAnnotationViewModel? comment)
    {
        if (comment is null)
        {
            return;
        }

        ActiveComment = comment;
        if (comment is not null && comment.IsLayerComment && !string.IsNullOrWhiteSpace(comment.LayerId))
        {
            var layer = DocumentLayers.FirstOrDefault(item => item.Id == comment.LayerId);
            if (layer is not null)
            {
                OpenLayer(layer);
            }

            return;
        }

        IsCommentEditorOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CreateTextComment()
    {
        if (PendingComment is null)
        {
            return;
        }

        PendingComment.Kind = CommentAnnotationKind.Text;
        ActiveComment = PendingComment;
        PendingComment = null;
        IsCommentActionOpen = false;
        IsCommentEditorOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void BeginCreateLayer()
    {
        if (PendingComment is null)
        {
            return;
        }

        LayerNameDraft = string.Empty;
        IsCommentActionOpen = false;
        IsLayerNameOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CreateLayer(string? name)
    {
        if (PendingComment is null)
        {
            return;
        }

        var normalizedName = string.IsNullOrWhiteSpace(name) ? "未命名图层" : name.Trim();
        var layerId = Guid.NewGuid().ToString("N");
        var content = new HandwritingDocumentState(
            $"{DocumentPath}#layer:{layerId}",
            new[]
            {
                new HandwritingPageState(
                    1,
                    Array.Empty<HandwritingStroke>(),
                    WhiteboardDocument.DefaultCanvasWidth,
                    WhiteboardDocument.DefaultCanvasHeight),
            });
        var layer = new DocumentLayerViewModel(new HandwritingLayerState(layerId, normalizedName, content));
        DocumentLayers.Add(layer);
        TrackDocumentLayer(layer);

        PendingComment.Kind = CommentAnnotationKind.Layer;
        PendingComment.LayerId = layerId;
        PendingComment.Text = normalizedName;
        ActiveComment = PendingComment;
        PendingComment = null;
        LayerNameDraft = string.Empty;
        ActiveLayer = layer;
        layer.IsActive = true;
        IsLayerNameOpen = false;
        IsLayerEditorOpen = true;
        MarkDocumentDirty();
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CompleteLayerEditing(string layerId, HandwritingDocumentState content, ImageSource? previewImage = null)
    {
        var layer = DocumentLayers.FirstOrDefault(item => item.Id == layerId);
        if (layer is null)
        {
            return;
        }

        layer.Content = content;
        layer.PreviewImage = previewImage ?? DocumentLayerViewModel.CreatePreviewImageForContent(content);
        layer.IsActive = false;
        ActiveLayer = null;
        IsLayerEditorOpen = false;
        MarkDocumentDirty();
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void OpenLayer(DocumentLayerViewModel? layer)
    {
        if (layer is null)
        {
            return;
        }

        foreach (var item in DocumentLayers)
        {
            item.IsActive = ReferenceEquals(item, layer);
        }

        ActiveLayer = layer;
        IsLayerPanelOpen = false;
        IsLayerEditorOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CloseLayerEditor()
    {
        CancelPendingComment();
        if (ActiveLayer is not null)
        {
            ActiveLayer.IsActive = false;
        }

        ActiveLayer = null;
        IsLayerNameOpen = false;
        IsLayerEditorOpen = false;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CloseCommentEditor()
    {
        IsCommentEditorOpen = false;
        ActiveComment = null;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void RequestDeleteComment(CommentAnnotationViewModel? comment)
    {
        _commentToDelete = comment ?? ActiveComment;
        _layerToDelete = null;
        if (_commentToDelete is null)
        {
            return;
        }

        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsDeleteConfirmationOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void RequestDeleteLayer(DocumentLayerViewModel? layer)
    {
        _layerToDelete = layer ?? ActiveLayer;
        _commentToDelete = null;
        if (_layerToDelete is null)
        {
            return;
        }

        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsLayerEditorOpen = false;
        IsDeleteConfirmationOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void ConfirmDeleteComment()
    {
        var comment = _commentToDelete;
        var layerToDelete = _layerToDelete;
        _commentToDelete = null;
        _layerToDelete = null;
        IsDeleteConfirmationOpen = false;
        if (comment is null && layerToDelete is null)
        {
            RaisePropertyChanged(nameof(IsAnyPopupOpen));
            return;
        }

        if (comment is not null && _pageCommentAnnotations.TryGetValue(comment.PageNumber, out var comments))
        {
            comments.Remove(comment);
        }

        if (comment is { IsLayerComment: true, LayerId: { } commentLayerId })
        {
            var layer = DocumentLayers.FirstOrDefault(item => item.Id == commentLayerId);
            if (layer is not null)
            {
                DocumentLayers.Remove(layer);
            }
        }

        if (layerToDelete is not null)
        {
            foreach (var pageComments in _pageCommentAnnotations.Values)
            {
                for (var index = pageComments.Count - 1; index >= 0; index--)
                {
                    if (pageComments[index].LayerId == layerToDelete.Id)
                    {
                        pageComments.RemoveAt(index);
                    }
                }
            }

            DocumentLayers.Remove(layerToDelete);
            if (ReferenceEquals(ActiveLayer, layerToDelete))
            {
                ActiveLayer = null;
            }
        }

        if (ReferenceEquals(ActiveComment, comment))
        {
            ActiveComment = null;
        }

        MarkDocumentDirty();
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CancelDeleteComment()
    {
        _commentToDelete = null;
        _layerToDelete = null;
        IsDeleteConfirmationOpen = false;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void ToggleLayerPanel()
        => IsLayerPanelOpen = !IsLayerPanelOpen;

    public ShapeAnnotationViewModel? AddShapeAnnotation(Rect displayBounds)
    {
        if (CurrentPageNumber <= 0)
        {
            return null;
        }

        if (displayBounds.Width < 2 || displayBounds.Height < 2)
        {
            return null;
        }

        var pageWidth = IsWhiteboardDocument ? WhiteboardCanvasWidth : CurrentPageDisplayWidth;
        var pageHeight = IsWhiteboardDocument ? WhiteboardCanvasHeight : CurrentPageDisplayHeight;
        if (pageWidth <= 0 || pageHeight <= 0)
        {
            return null;
        }

        var creationScale = IsWhiteboardDocument ? 1.0 : PageScale;
        var clampedLeft = Math.Clamp(displayBounds.Left, 0, Math.Max(0, pageWidth - 2));
        var clampedTop = Math.Clamp(displayBounds.Top, 0, Math.Max(0, pageHeight - 2));
        var clampedWidth = Math.Clamp(displayBounds.Width, 2, Math.Max(2, pageWidth - clampedLeft));
        var clampedHeight = Math.Clamp(displayBounds.Height, 2, Math.Max(2, pageHeight - clampedTop));

        var shape = ShapeAnnotationViewModel.Create(
            CurrentPageNumber,
            new Rect(clampedLeft, clampedTop, clampedWidth, clampedHeight),
            creationScale);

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
            var bounds = GetCommentInteractionBounds(comment);
            var center = new Point(
                bounds.Left + (bounds.Width / 2),
                bounds.Top + (bounds.Height / 2));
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

    public bool SelectAnnotationAt(Point displayPoint, bool toggleSelection = false)
    {
        object? target = CurrentPageCommentAnnotations
            .Reverse()
            .FirstOrDefault(comment => GetCommentInteractionBounds(comment).Contains(displayPoint));
        target ??= CurrentPageImageAnnotations
            .Reverse()
            .FirstOrDefault(image => new Rect(image.X, image.Y, image.Width, image.Height).Contains(displayPoint));
        target ??= CurrentPageShapeAnnotations
            .Reverse()
            .FirstOrDefault(shape => new Rect(shape.X, shape.Y, shape.Width, shape.Height).Contains(displayPoint));

        if (target is null)
        {
            if (!toggleSelection)
            {
                ClearAnnotationSelections();
            }
            return false;
        }

        var isSelected = target switch
        {
            CommentAnnotationViewModel comment => comment.IsSelected,
            ImageAnnotationViewModel image => image.IsSelected,
            ShapeAnnotationViewModel shape => shape.IsSelected,
            _ => false,
        };

        if (!toggleSelection && !isSelected)
        {
            ClearAnnotationSelections();
        }

        var nextSelection = toggleSelection ? !isSelected : true;
        switch (target)
        {
            case CommentAnnotationViewModel comment:
                comment.IsSelected = nextSelection;
                break;
            case ImageAnnotationViewModel image:
                image.IsSelected = nextSelection;
                break;
            case ShapeAnnotationViewModel shape:
                shape.IsSelected = nextSelection;
                break;
        }

        CommandManager.InvalidateRequerySuggested();
        return true;
    }

    public int SelectAllAnnotations()
    {
        var count = 0;
        foreach (var comment in CurrentPageCommentAnnotations)
        {
            comment.IsSelected = true;
            count++;
        }
        foreach (var shape in CurrentPageShapeAnnotations)
        {
            shape.IsSelected = true;
            count++;
        }
        foreach (var image in CurrentPageImageAnnotations)
        {
            image.IsSelected = true;
            count++;
        }

        CommandManager.InvalidateRequerySuggested();
        return count;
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

        HasEditableSelection = false;
    }

    public int ApplySelectedAnnotationStrokeColor(Color color)
    {
        var count = 0;
        foreach (var comment in CurrentPageCommentAnnotations.Where(item => item.IsSelected))
        {
            comment.BorderColor = color;
            count++;
        }
        foreach (var shape in CurrentPageShapeAnnotations.Where(item => item.IsSelected))
        {
            shape.StrokeColor = color;
            count++;
        }
        foreach (var image in CurrentPageImageAnnotations.Where(item => item.IsSelected))
        {
            image.BorderColor = color;
            count++;
        }
        if (count > 0) MarkDocumentDirty();
        return count;
    }

    public int ApplySelectedAnnotationFill(Color color)
    {
        var count = 0;
        foreach (var comment in CurrentPageCommentAnnotations.Where(item => item.IsSelected))
        {
            comment.FillColor = color;
            count++;
        }
        foreach (var shape in CurrentPageShapeAnnotations.Where(item => item.IsSelected))
        {
            shape.FillColor = color;
            count++;
        }
        if (count > 0) MarkDocumentDirty();
        return count;
    }

    public int ApplySelectedAnnotationThickness(double thickness)
    {
        var count = 0;
        foreach (var comment in CurrentPageCommentAnnotations.Where(item => item.IsSelected))
        {
            comment.BorderThickness = thickness;
            count++;
        }
        foreach (var shape in CurrentPageShapeAnnotations.Where(item => item.IsSelected))
        {
            shape.StrokeThickness = thickness;
            count++;
        }
        foreach (var image in CurrentPageImageAnnotations.Where(item => item.IsSelected))
        {
            image.BorderThickness = thickness;
            count++;
        }
        if (count > 0) MarkDocumentDirty();
        return count;
    }

    public int DeleteSelectedAnnotations()
    {
        var selectedComment = CurrentPageCommentAnnotations.FirstOrDefault(comment => comment.IsSelected);
        if (selectedComment is not null)
        {
            RequestDeleteComment(selectedComment);
            return 0;
        }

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
                GetCommentInteractionBounds(comment).Contains(displayPoint)) ||
            CurrentPageShapeAnnotations.Any(shape =>
                shape.IsSelected &&
                new Rect(shape.X, shape.Y, shape.Width, shape.Height).Contains(displayPoint)) ||
            CurrentPageImageAnnotations.Any(img =>
                img.IsSelected &&
                new Rect(img.X, img.Y, img.Width, img.Height).Contains(displayPoint));
    }

    public bool IsAnnotationAt(Point displayPoint)
        => CurrentPageCommentAnnotations.Any(comment =>
               GetCommentInteractionBounds(comment).Contains(displayPoint)) ||
           CurrentPageShapeAnnotations.Any(shape =>
               new Rect(shape.X, shape.Y, shape.Width, shape.Height).Contains(displayPoint)) ||
           CurrentPageImageAnnotations.Any(image =>
               new Rect(image.X, image.Y, image.Width, image.Height).Contains(displayPoint));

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
        var interactionScale = IsWhiteboardDocument ? 1.0 : PageScale;

        foreach (var comment in CurrentPageCommentAnnotations.Where(comment => comment.IsSelected))
        {
            comment.MoveByDisplayDelta(displayDelta, interactionScale, basePageSize, GetCommentInteractionSize());
            movedCount++;
        }

        foreach (var shape in CurrentPageShapeAnnotations.Where(shape => shape.IsSelected))
        {
            shape.MoveByDisplayDelta(displayDelta, interactionScale, basePageSize);
            movedCount++;
        }

        foreach (var image in CurrentPageImageAnnotations.Where(img => img.IsSelected))
        {
            image.MoveByDisplayDelta(displayDelta, interactionScale, basePageSize);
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
        if (!IsPdfDocument)
        {
            return;
        }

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
        if (!IsPdfDocument || !HasDocument)
        {
            return;
        }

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
        if (!IsPdfDocument || !HasDocument)
        {
            return;
        }

        IsAddPageOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void OpenWhiteMargin()
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return;
        }

        IsWhiteMarginOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public async Task AddWhiteMarginAsync(double marginSize, string direction, Color color, bool applyToAll)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            throw new InvalidOperationException("Add white margin is only available for PDF documents.");
        }

        if (!double.IsFinite(marginSize) || marginSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(marginSize), "白边大小必须大于 0。");
        }

        var normalizedDirection = direction?.Trim().ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            "top" => "top",
            "bottom" => "bottom",
            _ => throw new ArgumentException("Please choose a valid margin direction.", nameof(direction)),
        };
        var affectedPages = applyToAll
            ? Enumerable.Range(1, TotalPages).ToArray()
            : new[] { CurrentPageNumber };

        var documentPath = DocumentPath;
        var currentPage = CurrentPageNumber;
        CacheThumbnailPreviews();
        SaveDocument();
        var originalState = CaptureCurrentHandwritingDocumentState();
        var transformedState = WhiteMarginStateTransformer.Transform(
            BuildHandwritingDocumentState(),
            affectedPages,
            marginSize,
            normalizedDirection);
        var backupPath = Path.Combine(
            Path.GetDirectoryName(documentPath) ?? Path.GetTempPath(),
            $".{Path.GetFileName(documentPath)}.{Guid.NewGuid():N}.margin.backup");

        try
        {
            await Task.Run(() =>
            {
                File.Copy(documentPath, backupPath, overwrite: true);
                if (applyToAll)
                {
                    _pageOperationService.AddWhiteMarginToAll(documentPath, marginSize, normalizedDirection, color);
                }
                else
                {
                    _pageOperationService.AddWhiteMargin(documentPath, currentPage, marginSize, normalizedDirection, color);
                }

                _handwritingPersistenceService.SaveEditableState(documentPath, transformedState);
            });

            await ReloadAfterPageChange();
            IsWhiteMarginOpen = false;
            RaisePropertyChanged(nameof(IsAnyPopupOpen));
        }
        catch (Exception operationException)
        {
            if (File.Exists(backupPath))
            {
                try
                {
                    File.Copy(backupPath, documentPath, overwrite: true);
                    RestoreHandwritingDocumentState(originalState);
                    SaveDocument();
                    await ReloadAfterPageChange();
                }
                catch (Exception restoreException)
                {
                    throw new AggregateException(
                        "Adding white margin failed, and restoring the original file also failed.",
                        operationException,
                        restoreException);
                }
            }
            throw;
        }
        finally
        {
            try
            {
                if (File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }
    }

    public void ToggleWhiteboardAppearancePicker()
    {
        if (!IsWhiteboardDocument)
        {
            return;
        }

        IsWhiteboardAppearancePickerOpen = !IsWhiteboardAppearancePickerOpen;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    private void SetWhiteboardBackgroundColor(object? parameter)
    {
        if (parameter is string color && !string.IsNullOrWhiteSpace(color))
        {
            UpdateWhiteboardAppearance(backgroundColor: color);
        }
    }

    private void SetWhiteboardPattern(object? parameter)
    {
        if (parameter is WhiteboardBackgroundPattern pattern)
        {
            UpdateWhiteboardAppearance(pattern: pattern);
        }
    }

    private void UpdateWhiteboardAppearance(string? backgroundColor = null, WhiteboardBackgroundPattern? pattern = null)
    {
        if (!IsWhiteboardDocument)
        {
            return;
        }

        var updatedAppearance = new WhiteboardAppearance(
            backgroundColor ?? WhiteboardAppearance.BackgroundColor,
            pattern ?? WhiteboardAppearance.Pattern);

        if (updatedAppearance == WhiteboardAppearance)
        {
            return;
        }

        WhiteboardAppearance = updatedAppearance;
        MarkDocumentDirty();
        SaveDocument();
    }

    private void UpdateWhiteboardExpansionRestrictions(
        bool? topBlocked = null,
        bool? bottomBlocked = null,
        bool? leftBlocked = null,
        bool? rightBlocked = null)
    {
        if (!IsWhiteboardDocument)
        {
            return;
        }

        var updatedRestrictions = new WhiteboardExpansionRestrictions(
            topBlocked ?? _whiteboardExpansionRestrictions.TopBlocked,
            bottomBlocked ?? _whiteboardExpansionRestrictions.BottomBlocked,
            leftBlocked ?? _whiteboardExpansionRestrictions.LeftBlocked,
            rightBlocked ?? _whiteboardExpansionRestrictions.RightBlocked);
        if (updatedRestrictions == _whiteboardExpansionRestrictions)
        {
            return;
        }

        _whiteboardExpansionRestrictions = updatedRestrictions;
        RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
        MarkDocumentDirty();
        SaveDocument();
    }

    public void CloseAllPopups()
    {
        IsPageManagerOpen = false;
        IsAddPageOpen = false;
        IsWhiteMarginOpen = false;
        IsWhiteboardAppearancePickerOpen = false;
        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsDeleteConfirmationOpen = false;
        IsLayerNameOpen = false;
        IsLayerEditorOpen = false;
        CancelPendingComment();
        _commentToDelete = null;
        _layerToDelete = null;
        ActiveComment = null;
        if (ActiveLayer is not null)
        {
            ActiveLayer.IsActive = false;
        }
        ActiveLayer = null;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
        if (_currentDocument is not null)
        {
            StartThumbnailRefresh(_currentDocument);
        }
    }

    private void CancelPendingComment()
    {
        if (PendingComment is null)
        {
            return;
        }

        if (_pageCommentAnnotations.TryGetValue(PendingComment.PageNumber, out var comments))
        {
            comments.Remove(PendingComment);
        }

        PendingComment = null;
    }

    public void InsertImageFromFile()
    {
        if (!HasDocument)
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

    private void ExportDocument()
    {
        if (!HasDocument)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出文档",
            Filter = IsWhiteboardDocument
                ? "Inkboard 白板 (*.inkboard)|*.inkboard"
                : "PDF 文件 (*.pdf)|*.pdf",
            DefaultExt = IsWhiteboardDocument ? ".inkboard" : ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileName(DocumentPath),
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        SaveDocument();
        if (!string.Equals(
                Path.GetFullPath(DocumentPath),
                Path.GetFullPath(dialog.FileName),
                StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(DocumentPath, dialog.FileName, overwrite: true);
        }
    }

    private void RotateSelectedImages()
    {
        if (RotateSelectedImageAnnotations(90) == 0)
        {
            MessageBox.Show(
                "Please select an image object first.",
                "旋转图片",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private async Task DeleteCurrentPageAsync()
    {
        if (!IsPdfDocument || !HasDocument || TotalPages <= 1)
        {
            return;
        }

        var documentPath = DocumentPath;
        var deletedPage = CurrentPageNumber;
        CacheThumbnailPreviews();
        SaveDocument();
        var originalState = CaptureCurrentHandwritingDocumentState();
        var backupPath = Path.Combine(
            Path.GetDirectoryName(documentPath) ?? Path.GetTempPath(),
            $".{Path.GetFileName(documentPath)}.{Guid.NewGuid():N}.delete-page.backup");

        try
        {
            File.Copy(documentPath, backupPath, overwrite: false);
            RemapPageData(page => page > deletedPage ? page - 1 : (page == deletedPage ? -1 : page));
            SaveDocument();
            await Task.Run(() => _pageOperationService.DeletePage(documentPath, deletedPage));
            SelectPage(Math.Min(deletedPage, TotalPages - 1));
            await ReloadAfterPageChange();
        }
        catch (Exception operationException)
        {
            try
            {
                if (File.Exists(backupPath))
                {
                    File.Copy(backupPath, documentPath, overwrite: true);
                }

                RestoreHandwritingDocumentState(originalState);
                SaveDocument();
                await ReloadAfterPageChange();
            }
            catch (Exception restoreException)
            {
                throw new AggregateException(
                    "Delete page failed, and restoring the original PDF or editable annotation state also failed.",
                    operationException,
                    restoreException);
            }

            throw;
        }
        finally
        {
            try
            {
                if (File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
            catch (Exception cleanupException)
            {
                DebugLog.WriteException("Delete page backup cleanup failed", cleanupException);
            }
        }
    }

    public Task MovePageTransactionalAsync(int fromPage, int toPage)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return Task.CompletedTask;
        }

        if (fromPage < 1 || fromPage > TotalPages || toPage < 1 || toPage > TotalPages || fromPage == toPage)
        {
            return Task.CompletedTask;
        }

        return ExecutePageTransactionAsync(
            "move-page",
            page =>
            {
                if (fromPage < toPage)
                {
                    if (page > fromPage && page <= toPage) return page - 1;
                    if (page == fromPage) return toPage;
                }
                else if (fromPage > toPage)
                {
                    if (page >= toPage && page < fromPage) return page + 1;
                    if (page == fromPage) return toPage;
                }

                return page;
            },
            documentPath => _pageOperationService.MovePage(documentPath, fromPage, toPage),
            toPage);
    }

    public bool IsPenTipHighlightEnabled
        => ResolveToolSettings(EditorToolKind.Pen).PenTipHighlightEnabled;

    public Brush PenToolIconBrush
        => CreateToolIconBrush(EditorToolKind.Pen);

    public Brush HighlighterToolIconBrush
        => CreateToolIconBrush(EditorToolKind.Highlighter);

    public bool IsTemporaryEraserTipSizeSyncEnabled
        => true;

    public double? GetTemporaryEraserHitDiameter()
        => EraserHitDiameter;

    public double EraserHitDiameter
    {
        get
        {
            var tool = SelectedTool is EditorToolKind.Pen or EditorToolKind.Highlighter
                ? SelectedTool
                : _lastDrawingTool;
            var attributes = CreateDrawingAttributes(tool);
            return Math.Max(0.5, Math.Max(attributes.Width, attributes.Height));
        }
    }

    public Task CopyPageTransactionalAsync(int copiedPage, int afterPage)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return Task.CompletedTask;
        }

        if (copiedPage < 1 || copiedPage > TotalPages || afterPage < 1 || afterPage > TotalPages)
        {
            return Task.CompletedTask;
        }

        return ExecutePageTransactionAsync(
            "copy-page",
            page => page > afterPage ? page + 1 : page,
            documentPath => _pageOperationService.CopyPage(documentPath, copiedPage, afterPage),
            Math.Min(afterPage + 1, TotalPages + 1));
    }

    public Task InsertImagePageTransactionalAsync(int afterPage, string imagePath)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return Task.CompletedTask;
        }

        if (afterPage < 1 || afterPage > TotalPages || string.IsNullOrWhiteSpace(imagePath))
        {
            return Task.CompletedTask;
        }

        return ExecutePageTransactionAsync(
            "insert-image-page",
            page => page > afterPage ? page + 1 : page,
            documentPath => _pageOperationService.InsertPageFromImage(documentPath, afterPage, imagePath),
            Math.Min(afterPage + 1, TotalPages + 1));
    }

    public Task DeletePageTransactionalAsync(int deletedPage)
    {
        if (!IsPdfDocument || !HasDocument || TotalPages <= 1)
        {
            return Task.CompletedTask;
        }

        if (deletedPage < 1 || deletedPage > TotalPages)
        {
            return Task.CompletedTask;
        }

        return ExecutePageTransactionAsync(
            "delete-page",
            page => page > deletedPage ? page - 1 : (page == deletedPage ? -1 : page),
            documentPath => _pageOperationService.DeletePage(documentPath, deletedPage),
            Math.Min(deletedPage, TotalPages - 1));
    }

    private async Task ExecutePageTransactionAsync(
        string operationName,
        Func<int, int> remapPageData,
        Action<string> mutatePdf,
        int? selectPageAfterReload = null)
    {
        if (!IsPdfDocument || !HasDocument || IsPageOperationInProgress)
        {
            return;
        }

        var documentPath = DocumentPath;
        CacheThumbnailPreviews();
        SaveDocument();
        var originalState = CaptureCurrentHandwritingDocumentState();
        var backupPath = CreatePageOperationBackupPath(documentPath, operationName);

        IsPageOperationInProgress = true;
        try
        {
            File.Copy(documentPath, backupPath, overwrite: false);
            RemapPageData(remapPageData);
            SaveDocument();
            await Task.Run(() => mutatePdf(documentPath));
            if (selectPageAfterReload is int targetPage)
            {
                CurrentPageNumber = Math.Max(1, Math.Min(targetPage, Math.Max(1, TotalPages)));
            }

            await ReloadAfterPageChange();
            if (selectPageAfterReload is int pageAfterReload && TotalPages > 0)
            {
                SelectPage(Math.Max(1, Math.Min(pageAfterReload, TotalPages)));
            }
        }
        catch (Exception operationException)
        {
            try
            {
                if (File.Exists(backupPath))
                {
                    File.Copy(backupPath, documentPath, overwrite: true);
                }

                RestoreHandwritingDocumentState(originalState);
                SaveDocument();
                await ReloadAfterPageChange();
            }
            catch (Exception restoreException)
            {
                throw new AggregateException(
                    $"{operationName} failed, and restoring the original PDF or editable annotation state also failed.",
                    operationException,
                    restoreException);
            }

            throw;
        }
        finally
        {
            IsPageOperationInProgress = false;
            DeletePageOperationBackupFile(backupPath, operationName);
        }
    }

    // A pen barrel button is a momentary input. Keep it separate from the
    // user's selected tool so a missed button-up event can never leave the
    // editor permanently in eraser mode.
    public bool IsTemporaryEraserActive
    {
        get => _isTemporaryEraserActive;
        private set
        {
            if (SetProperty(ref _isTemporaryEraserActive, value))
            {
                RaisePropertyChanged(nameof(InputTool));
                RaisePropertyChanged(nameof(CanPanPageWithTouch));
                RaisePropertyChanged(nameof(DisplayedTool));
                RebuildToolbarEntries();
            }
        }
    }

    public bool IsTemporarySelectionActive
    {
        get => _isTemporarySelectionActive;
        private set
        {
            if (SetProperty(ref _isTemporarySelectionActive, value))
            {
                RaisePropertyChanged(nameof(InputTool));
                RaisePropertyChanged(nameof(CanPanPageWithTouch));
                RaisePropertyChanged(nameof(DisplayedTool));
                RebuildToolbarEntries();
            }
        }
    }

    public EditorToolKind InputTool => IsTemporaryEraserActive
        ? EditorToolKind.Eraser
        : IsTemporarySelectionActive
            ? EditorToolKind.Select
            : SelectedTool;

    public EditorToolKind DisplayedTool => IsTemporaryEraserActive
        ? EditorToolKind.Eraser
        : IsTemporarySelectionActive
            ? EditorToolKind.Select
            : SelectedTool;

    private static string CreatePageOperationBackupPath(string documentPath, string operationName)
    {
        var fullPath = Path.GetFullPath(documentPath);
        return Path.Combine(
            Path.GetDirectoryName(fullPath) ?? Path.GetTempPath(),
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.{operationName}.backup");
    }

    private static void DeletePageOperationBackupFile(string backupPath, string operationName)
    {
        try
        {
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
        }
        catch (Exception cleanupException)
        {
            DebugLog.WriteException($"{operationName} page-operation backup cleanup failed", cleanupException);
        }
    }

    public async void InsertImageFromClipboard()
    {
        if (!HasDocument)
        {
            return;
        }

        try
        {
            var clipboardImage = GetClipboardImage();
            if (clipboardImage is null)
            {
                MessageBox.Show("No image was found on the clipboard.", "Paste image",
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
        if (!HasDocument)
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
        if (IsWhiteboardAppearancePickerOpen)
        {
            IsWhiteboardAppearancePickerOpen = false;
            return;
        }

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

    public void ZoomIn()
    {
        if (IsWhiteboardDocument) SetWhiteboardZoom(WhiteboardZoom * 1.15);
        else SetPageZoom(PageZoom * 1.15);
    }

    public void ZoomOut()
    {
        if (IsWhiteboardDocument) SetWhiteboardZoom(WhiteboardZoom / 1.15);
        else SetPageZoom(PageZoom / 1.15);
    }

    public void ResetZoom()
    {
        if (IsWhiteboardDocument) SetWhiteboardViewport(1, WhiteboardCanvasWidth / 2, WhiteboardCanvasHeight / 2);
        else SetPageZoom(1.0);
    }

    public void SetWhiteboardViewport(
        double zoom,
        double centerX,
        double centerY,
        bool markDirty = true,
        bool notifyViewportPosition = true)
    {
        if (!IsWhiteboardDocument) return;
        var clampedZoom = Math.Clamp(zoom, 0.1, 8.0);
        var zoomChanged = Math.Abs(_whiteboardZoom - clampedZoom) > 0.0001;
        var centerXChanged = Math.Abs(_whiteboardOffsetX - centerX) > 0.01;
        var centerYChanged = Math.Abs(_whiteboardOffsetY - centerY) > 0.01;
        var changed = zoomChanged || centerXChanged || centerYChanged;
        _whiteboardZoom = clampedZoom;
        _whiteboardOffsetX = centerX;
        _whiteboardOffsetY = centerY;
        if (zoomChanged)
        {
            RaisePropertyChanged(nameof(WhiteboardZoom));
            RaisePropertyChanged(nameof(WhiteboardInverseZoom));
            RaisePropertyChanged(nameof(WhiteboardZoomDisplay));
            RefreshCurrentPageCommentPositions();
        }
        if (notifyViewportPosition && centerXChanged) RaisePropertyChanged(nameof(WhiteboardCenterX));
        if (notifyViewportPosition && centerYChanged) RaisePropertyChanged(nameof(WhiteboardCenterY));
        if (changed && markDirty && HasUnsavedChanges)
        {
            _whiteboardViewportCoordinateSpaceVersion = WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion;
            ScheduleWhiteboardRecoverySave();
        }
    }

    public void InitializeWhiteboardCanvasForViewport(Size viewportWorldSize)
    {
        if (!IsWhiteboardDocument || !_isInitialWhiteboardViewportPending ||
            viewportWorldSize.Width <= 0 || viewportWorldSize.Height <= 0)
        {
            return;
        }

        var width = Math.Max(
            WhiteboardDocument.MinimumCanvasWidth,
            Math.Ceiling(viewportWorldSize.Width));
        var height = Math.Max(
            WhiteboardDocument.MinimumCanvasHeight,
            Math.Ceiling(viewportWorldSize.Height));
        _isInitialWhiteboardViewportPending = false;
        _whiteboardCanvasWidth = width;
        _whiteboardCanvasHeight = height;
        _whiteboardZoom = 1.0;
        _whiteboardOffsetX = width / 2;
        _whiteboardOffsetY = height / 2;
        SetPageLayoutMetrics(1, width, height);
        _pageDocumentLayoutMetrics[1] = (width, height);
        RaisePropertyChanged(nameof(IsInitialWhiteboardViewportPending));
        RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
        RaisePropertyChanged(nameof(WhiteboardZoom));
        RaisePropertyChanged(nameof(WhiteboardInverseZoom));
        RaisePropertyChanged(nameof(WhiteboardZoomDisplay));
        RefreshCurrentPageCommentPositions();
        RaisePropertyChanged(nameof(WhiteboardCenterX));
        RaisePropertyChanged(nameof(WhiteboardCenterY));

        try
        {
            _whiteboardDocumentService.Save(DocumentPath, BuildWhiteboardDocument());
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Initial whiteboard viewport save failed: {DocumentPath}", exception);
        }
    }

    public Point ConstrainWhiteboardViewportCenter(Point center, Size viewportWorldSize)
    {
        if (!IsWhiteboardDocument)
        {
            return center;
        }

        var halfWidth = Math.Min(WhiteboardCanvasWidth / 2, Math.Max(0, viewportWorldSize.Width / 2));
        var halfHeight = Math.Min(WhiteboardCanvasHeight / 2, Math.Max(0, viewportWorldSize.Height / 2));
        return new Point(
            Math.Clamp(center.X, halfWidth, Math.Max(halfWidth, WhiteboardCanvasWidth - halfWidth)),
            Math.Clamp(center.Y, halfHeight, Math.Max(halfHeight, WhiteboardCanvasHeight - halfHeight)));
    }

    public bool GrowWhiteboardToContentIfNeeded()
    {
        return GrowWhiteboardToBoundsIfNeeded(GetWhiteboardContentBounds());
    }

    public bool GrowWhiteboardToBoundsIfNeeded(Rect contentBounds)
    {
        if (!IsWhiteboardDocument)
        {
            return false;
        }

        if (contentBounds.IsEmpty)
        {
            return false;
        }

        var growLeft = !_whiteboardExpansionRestrictions.LeftBlocked &&
            contentBounds.Left <= WhiteboardDocument.EdgeGrowthThreshold;
        var growTop = !_whiteboardExpansionRestrictions.TopBlocked &&
            contentBounds.Top <= WhiteboardDocument.EdgeGrowthThreshold;
        var shift = new Vector(
            growLeft ? WhiteboardDocument.ExtensionChunk : 0,
            growTop ? WhiteboardDocument.ExtensionChunk : 0);
        if (growLeft || growTop)
        {
            _isAdjustingWhiteboardWorld = true;
            try
            {
                TranslateWhiteboardContent(shift);
            }
            finally
            {
                _isAdjustingWhiteboardWorld = false;
            }

            contentBounds.Offset(shift.X, shift.Y);
            _whiteboardCanvasWidth += shift.X;
            _whiteboardCanvasHeight += shift.Y;
            _whiteboardOffsetX += shift.X;
            _whiteboardOffsetY += shift.Y;
            RaisePropertyChanged(nameof(WhiteboardCenterX));
            RaisePropertyChanged(nameof(WhiteboardCenterY));
        }

        var widthTouchesGrowthEdge = !_whiteboardExpansionRestrictions.RightBlocked &&
            contentBounds.Right >= _whiteboardCanvasWidth - WhiteboardDocument.EdgeGrowthThreshold;
        var heightTouchesGrowthEdge = !_whiteboardExpansionRestrictions.BottomBlocked &&
            contentBounds.Bottom >= _whiteboardCanvasHeight - WhiteboardDocument.EdgeGrowthThreshold;
        var requiredWidth = _whiteboardCanvasWidth;
        var requiredHeight = _whiteboardCanvasHeight;
        if (widthTouchesGrowthEdge)
        {
            requiredWidth = Math.Max(
                WhiteboardDocument.MinimumCanvasWidth,
                Math.Ceiling((contentBounds.Right + WhiteboardDocument.ContentMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk);
            requiredWidth = Math.Max(requiredWidth, _whiteboardCanvasWidth + WhiteboardDocument.ExtensionChunk);
        }
        if (heightTouchesGrowthEdge)
        {
            requiredHeight = Math.Max(
                WhiteboardDocument.MinimumCanvasHeight,
                Math.Ceiling((contentBounds.Bottom + WhiteboardDocument.ContentMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk);
            requiredHeight = Math.Max(requiredHeight, _whiteboardCanvasHeight + WhiteboardDocument.ExtensionChunk);
        }

        var widthChanged = growLeft || requiredWidth > _whiteboardCanvasWidth + 1;
        var heightChanged = growTop || requiredHeight > _whiteboardCanvasHeight + 1;
        if (!widthChanged && !heightChanged)
        {
            return false;
        }

        _whiteboardCanvasWidth = widthChanged ? Math.Max(_whiteboardCanvasWidth, requiredWidth) : _whiteboardCanvasWidth;
        _whiteboardCanvasHeight = heightChanged ? Math.Max(_whiteboardCanvasHeight, requiredHeight) : _whiteboardCanvasHeight;
        SetPageLayoutMetrics(1, _whiteboardCanvasWidth, _whiteboardCanvasHeight);
        _pageDocumentLayoutMetrics[1] = (_whiteboardCanvasWidth, _whiteboardCanvasHeight);
        if (widthChanged) RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        if (heightChanged) RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
        ScheduleWhiteboardRecoverySave();
        return true;
    }

    public Rect GetWhiteboardContentBounds()
    {
        if (!IsWhiteboardDocument)
        {
            return Rect.Empty;
        }

        var bounds = Rect.Empty;

        void Include(Rect candidate)
        {
            if (candidate.IsEmpty ||
                !double.IsFinite(candidate.Left) || !double.IsFinite(candidate.Top) ||
                !double.IsFinite(candidate.Right) || !double.IsFinite(candidate.Bottom))
            {
                return;
            }

            bounds = bounds.IsEmpty ? candidate : Rect.Union(bounds, candidate);
        }

        foreach (var stroke in _pageInkStrokes.Values.SelectMany(strokes => strokes))
        {
            if (stroke.StylusPoints.Count == 0)
            {
                continue;
            }

            var strokeBounds = stroke.GetBounds();
            if (strokeBounds.IsEmpty)
            {
                var point = stroke.StylusPoints[0];
                strokeBounds = new Rect(point.X - 1, point.Y - 1, 2, 2);
            }
            Include(strokeBounds);
        }

        foreach (var comment in _pageCommentAnnotations.Values.SelectMany(items => items))
        {
            var size = GetCommentInteractionSize();
            Include(new Rect(comment.BaseX, comment.BaseY, size.Width, size.Height));
        }

        foreach (var shape in _pageShapeAnnotations.Values.SelectMany(items => items))
        {
            Include(new Rect(shape.BaseX, shape.BaseY, shape.BaseWidth, shape.BaseHeight));
        }

        foreach (var image in _pageImageAnnotations.Values.SelectMany(items => items))
        {
            Include(new Rect(image.BaseX, image.BaseY, image.BaseWidth, image.BaseHeight));
        }

        return bounds;
    }

    public Point NormalizeWhiteboardViewportCenter(Point savedCenter, Size viewportWorldSize)
    {
        if (!IsWhiteboardDocument)
        {
            return savedCenter;
        }

        var center = new Point(
            Math.Clamp(savedCenter.X, 0, WhiteboardCanvasWidth),
            Math.Clamp(savedCenter.Y, 0, WhiteboardCanvasHeight));
        var contentBounds = GetWhiteboardContentBounds();
        if (contentBounds.IsEmpty)
        {
            return center;
        }

        // Treat the union of every written/placed item as one large focus region.
        // Empty space between separate content blocks is intentionally part of it,
        // so reopening there preserves the exact saved center and zoom.
        const double focusRegionPadding = 768;
        contentBounds.Inflate(focusRegionPadding, focusRegionPadding);
        contentBounds.Intersect(new Rect(0, 0, WhiteboardCanvasWidth, WhiteboardCanvasHeight));
        if (contentBounds.Contains(center))
        {
            return center;
        }

        // Outside the content envelope: move only as far as the nearest edge.
        return new Point(
            Math.Clamp(center.X, contentBounds.Left, contentBounds.Right),
            Math.Clamp(center.Y, contentBounds.Top, contentBounds.Bottom));
    }

    private void ScheduleWhiteboardRecoverySave()
    {
        if (!IsWhiteboardDocument || string.IsNullOrWhiteSpace(DocumentPath))
        {
            return;
        }

        CancelWhiteboardRecoverySave();
        var cancellationSource = new CancellationTokenSource();
        _whiteboardRecoverySaveDebounceCancellationSource = cancellationSource;
        var documentVersion = _documentVersion;
        var documentPath = DocumentPath;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(550, cancellationSource.Token).ConfigureAwait(false);
                if (cancellationSource.IsCancellationRequested)
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    try
                    {
                        if (cancellationSource.IsCancellationRequested ||
                            !ReferenceEquals(_whiteboardRecoverySaveDebounceCancellationSource, cancellationSource) ||
                            !IsWhiteboardDocument ||
                            _documentVersion != documentVersion ||
                            !string.Equals(DocumentPath, documentPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        SaveRecoverySnapshot();
                    }
                    catch (Exception exception)
                    {
                        DebugLog.WriteException($"Whiteboard recovery save failed: {documentPath}", exception);
                    }
                    finally
                    {
                        if (ReferenceEquals(_whiteboardRecoverySaveDebounceCancellationSource, cancellationSource))
                        {
                            _whiteboardRecoverySaveDebounceCancellationSource = null;
                        }
                        cancellationSource.Dispose();
                    }
                });
            }
            catch (OperationCanceledException)
            {
                cancellationSource.Dispose();
            }
        });
    }

    private void CancelWhiteboardRecoverySave()
    {
        var cancellationSource = _whiteboardRecoverySaveDebounceCancellationSource;
        _whiteboardRecoverySaveDebounceCancellationSource = null;
        if (cancellationSource is null)
        {
            return;
        }

        cancellationSource.Cancel();
    }

    private void CompactWhiteboardWorldIfNeeded()
    {
        if (!IsWhiteboardDocument)
        {
            return;
        }

        var contentBounds = GetWhiteboardContentBounds();
        if (contentBounds.IsEmpty)
        {
            return;
        }

        var retainedMargin = WhiteboardDocument.ContentMargin;
        var shiftX = contentBounds.Left > retainedMargin
            ? -Math.Floor((contentBounds.Left - retainedMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk
            : 0;
        var shiftY = contentBounds.Top > retainedMargin
            ? -Math.Floor((contentBounds.Top - retainedMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk
            : 0;

        if (Math.Abs(shiftX) > 0.01 || Math.Abs(shiftY) > 0.01)
        {
            var shift = new Vector(shiftX, shiftY);
            _isAdjustingWhiteboardWorld = true;
            try
            {
                TranslateWhiteboardContent(shift);
            }
            finally
            {
                _isAdjustingWhiteboardWorld = false;
            }
            contentBounds.Offset(shift.X, shift.Y);
            _whiteboardOffsetX += shift.X;
            _whiteboardOffsetY += shift.Y;
            RaisePropertyChanged(nameof(WhiteboardCenterX));
            RaisePropertyChanged(nameof(WhiteboardCenterY));
        }

        var requiredWidth = Math.Max(
            WhiteboardDocument.MinimumCanvasWidth,
            Math.Ceiling((contentBounds.Right + retainedMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk);
        var requiredHeight = Math.Max(
            WhiteboardDocument.MinimumCanvasHeight,
            Math.Ceiling((contentBounds.Bottom + retainedMargin) / WhiteboardDocument.ExtensionChunk) * WhiteboardDocument.ExtensionChunk);

        var widthChanged = requiredWidth < _whiteboardCanvasWidth - 1;
        var heightChanged = requiredHeight < _whiteboardCanvasHeight - 1;
        if (!widthChanged && !heightChanged)
        {
            return;
        }

        _whiteboardCanvasWidth = widthChanged ? requiredWidth : _whiteboardCanvasWidth;
        _whiteboardCanvasHeight = heightChanged ? requiredHeight : _whiteboardCanvasHeight;
        SetPageLayoutMetrics(1, _whiteboardCanvasWidth, _whiteboardCanvasHeight);
        _pageDocumentLayoutMetrics[1] = (_whiteboardCanvasWidth, _whiteboardCanvasHeight);
        if (widthChanged) RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        if (heightChanged) RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
    }

    public Point ExtendWhiteboardWorldIfNeeded(Point center, Size viewportWorldSize)
    {
        return ConstrainWhiteboardViewportCenter(center, viewportWorldSize);
    }

    private void TranslateWhiteboardContent(Vector shift)
    {
        var matrix = System.Windows.Media.Matrix.Identity;
        matrix.Translate(shift.X, shift.Y);
        foreach (var strokes in _pageInkStrokes.Values)
        {
            strokes.Transform(matrix, false);
        }

        foreach (var comment in _pageCommentAnnotations.Values.SelectMany(items => items))
        {
            comment.TranslateInWorld(shift);
        }

        foreach (var shape in _pageShapeAnnotations.Values.SelectMany(items => items))
        {
            shape.TranslateInWorld(shift);
        }

        foreach (var image in _pageImageAnnotations.Values.SelectMany(items => items))
        {
            image.TranslateInWorld(shift);
        }
    }

    private void SetWhiteboardZoom(double zoom)
        => SetWhiteboardViewport(zoom, WhiteboardCenterX, WhiteboardCenterY);

    public void SetViewportFitScale(double fitScale)
    {
        var clamped = Math.Clamp(fitScale, 0.25, 15.0);
        if (Math.Abs(clamped - PageFitScale) < 0.0001)
        {
            return;
        }

        PageFitScale = clamped;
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

        foreach (var layer in DocumentLayers)
        {
            TrackDocumentLayer(layer);
        }

        foreach (var comment in CurrentPageCommentAnnotations)
        {
            TrackCommentAnnotation(comment);
        }

        foreach (var shape in CurrentPageShapeAnnotations)
        {
            TrackShapeAnnotation(shape);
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

    private void TrackDocumentLayer(DocumentLayerViewModel layer)
    {
        if (!_trackedLayers.Add(layer))
        {
            return;
        }

        layer.PropertyChanged += DocumentLayer_PropertyChanged;
    }

    private void TrackShapeAnnotation(ShapeAnnotationViewModel shape)
    {
        if (!_trackedShapes.Add(shape))
        {
            return;
        }

        shape.PropertyChanged += ShapeAnnotation_PropertyChanged;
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
        if (e.PropertyName is nameof(CommentAnnotationViewModel.Text)
            or nameof(CommentAnnotationViewModel.BorderColor)
            or nameof(CommentAnnotationViewModel.FillColor)
            or nameof(CommentAnnotationViewModel.BorderThickness))
        {
            MarkDocumentDirty();
        }
    }

    private void DocumentLayer_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentLayerViewModel.Name)
            or nameof(DocumentLayerViewModel.Content)
            or nameof(DocumentLayerViewModel.ViewportZoom)
            or nameof(DocumentLayerViewModel.ViewportOffsetX)
            or nameof(DocumentLayerViewModel.ViewportOffsetY)
            or nameof(DocumentLayerViewModel.CurrentPageNumber))
        {
            MarkDocumentDirty();
        }
    }

    private void ShapeAnnotation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShapeAnnotationViewModel.X)
            or nameof(ShapeAnnotationViewModel.Y)
            or nameof(ShapeAnnotationViewModel.Width)
            or nameof(ShapeAnnotationViewModel.Height)
            or nameof(ShapeAnnotationViewModel.IsSelected)
            or nameof(ShapeAnnotationViewModel.StrokeColor)
            or nameof(ShapeAnnotationViewModel.FillColor)
            or nameof(ShapeAnnotationViewModel.StrokeThickness))
        {
            MarkDocumentDirty();
        }
    }

    private void MarkDocumentDirty()
    {
        if (HasDocument)
        {
            _closePersistenceCompleted = false;
            _discardWhiteboardRecoveryOnClose = false;
            HasUnsavedChanges = true;
            if (IsWhiteboardDocument && !_isAdjustingWhiteboardWorld)
            {
                ScheduleWhiteboardRecoverySave();
            }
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
        if (HasDocument || IsInitializingDocument || _initialDocumentLoadRequested)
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

    public void PrepareDocumentOpen(string path)
    {
        var fullPath = Path.GetFullPath(path);
        ResetDocumentState(Path.GetFileName(fullPath));
        DocumentPath = fullPath;
        _initialDocumentLoadRequested = true;
        _initialDocumentLoadTask = Task.CompletedTask;
        IsInitializingDocument = true;
        DocumentLoadErrorMessage = string.Empty;
        RaiseWorkspaceStatePropertiesChanged();
    }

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
        _initialDocumentLoadRequested = true;
        if (IsWhiteboardPath(path))
        {
            ApplyWhiteboardDocument(path, _whiteboardDocumentService.Load(path));
            return;
        }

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
        if (nextPage != CurrentPageNumber)
        {
            CurrentPageImage = null;
        }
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

        try
        {
            var committedPendingInk = PendingInkCommitProvider?.Invoke() == true;
            DebugLog.Write($"Saving document: {DocumentPath}; kind={DocumentKind}; pendingInkCommitted={committedPendingInk}");

            if (IsWhiteboardDocument)
            {
                CaptureLiveWhiteboardViewport();
                CompactWhiteboardWorldIfNeeded();
                CancelWhiteboardRecoverySave();
                var whiteboard = BuildWhiteboardDocument();
                DebugLog.Write($"Whiteboard save begin: {DescribeWhiteboardDocument(whiteboard)}");
                _whiteboardDocumentService.Save(DocumentPath, whiteboard);
                var verified = _whiteboardDocumentService.Load(DocumentPath);
                EnsureWhiteboardSaveMatches(whiteboard, verified);
                _whiteboardRecoveryService.Delete(DocumentPath);
                var fileInfo = new FileInfo(DocumentPath);
                DebugLog.Write(
                    $"Whiteboard save verified: {DescribeWhiteboardDocument(verified)}; " +
                    $"bytes={fileInfo.Length}; writeUtc={fileInfo.LastWriteTimeUtc:O}; recoveryDeleted=True");
                _recentDocumentsService.RecordOpened(DocumentPath, DocumentTitle);
            }
            else
            {
                _handwritingPersistenceService.SaveEditableState(DocumentPath, BuildHandwritingDocumentState());
            }
            if (IsPdfDocument && _currentDocument is not null)
            {
                _recentDocumentsService.RecordOpened(_currentDocument);
            }
            ClearUnsavedChanges();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Document save failed: {DocumentPath}", exception);
            throw;
        }
    }

    public void SaveRecoverySnapshotNow()
    {
        if (!IsWhiteboardDocument || !HasDocument)
        {
            return;
        }

        try
        {
            if (PendingInkCommitProvider?.Invoke() == true)
            {
                MarkDocumentDirty();
            }
            if (!HasUnsavedChanges)
            {
                return;
            }
            CaptureLiveWhiteboardViewport();
            SaveRecoverySnapshot();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Whiteboard recovery save failed: {DocumentPath}", exception);
        }
    }

    private void SaveRecoverySnapshot()
    {
        if (!IsWhiteboardDocument || !HasDocument || !HasUnsavedChanges)
        {
            return;
        }

        _whiteboardRecoveryService.Save(DocumentPath, BuildWhiteboardDocument());
        DebugLog.Write($"Whiteboard recovery snapshot saved: {DocumentPath}");
    }

    private WhiteboardDocument BuildWhiteboardDocument()
        => new(
            WhiteboardDocument.CurrentFormatVersion,
            DocumentTitle,
            WhiteboardCanvasWidth,
            WhiteboardCanvasHeight,
            new WhiteboardViewportSnapshot(
                WhiteboardZoom,
                WhiteboardCenterX,
                WhiteboardCenterY,
                WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion),
            BuildHandwritingDocumentState(),
            CollectWhiteboardResources(),
            WhiteboardAppearance,
            _whiteboardExpansionRestrictions,
            InitialViewportPending: false);

    private static string DescribeWhiteboardDocument(WhiteboardDocument document)
    {
        var pageStrokeCounts = string.Join(
            ",",
            document.Content.Pages
                .OrderBy(page => page.PageNumber)
                .Select(page => $"{page.PageNumber}:{page.Strokes.Count}/{page.Strokes.Sum(stroke => stroke.Points.Count)}"));
        return FormattableString.Invariant(
            $"canvas={document.CanvasWidth}x{document.CanvasHeight}; viewport={document.Viewport.Zoom}@({document.Viewport.OffsetX},{document.Viewport.OffsetY}); pages=[{pageStrokeCounts}]; comments={document.Content.Comments?.Count ?? 0}; shapes={document.Content.Shapes?.Count ?? 0}; images={document.Content.Images?.Count ?? 0}; resources={document.Resources?.Count ?? 0}");
    }

    private static void EnsureWhiteboardSaveMatches(
        WhiteboardDocument expected,
        WhiteboardDocument actual)
    {
        static void Require(bool condition, string field)
        {
            if (!condition)
            {
                throw new IOException($"Whiteboard save verification failed: {field} does not match memory state.");
            }
        }

        static bool SameDouble(double left, double right)
            => Math.Abs(left - right) <= 0.000001;

        Require(expected.FormatVersion == actual.FormatVersion, "文件版本");
        Require(string.Equals(expected.Title, actual.Title, StringComparison.Ordinal), "标题");
        Require(SameDouble(expected.CanvasWidth, actual.CanvasWidth), "画布宽度");
        Require(SameDouble(expected.CanvasHeight, actual.CanvasHeight), "画布高度");
        Require(SameDouble(expected.Viewport.Zoom, actual.Viewport.Zoom), "Viewport zoom");
        Require(SameDouble(expected.Viewport.OffsetX, actual.Viewport.OffsetX), "视图中心 X");
        Require(SameDouble(expected.Viewport.OffsetY, actual.Viewport.OffsetY), "视图中心 Y");
        Require(expected.Viewport.CoordinateSpaceVersion == actual.Viewport.CoordinateSpaceVersion, "视图坐标版本");
        Require(expected.InitialViewportPending == actual.InitialViewportPending, "Initial viewport state");

        var expectedPages = expected.Content.Pages.OrderBy(page => page.PageNumber).ToArray();
        var actualPages = actual.Content.Pages.OrderBy(page => page.PageNumber).ToArray();
        Require(expectedPages.Length == actualPages.Length, "页数");
        for (var pageIndex = 0; pageIndex < expectedPages.Length; pageIndex++)
        {
            var expectedPage = expectedPages[pageIndex];
            var actualPage = actualPages[pageIndex];
            Require(expectedPage.PageNumber == actualPage.PageNumber, $"Page {pageIndex + 1} number");
            Require(SameDouble(expectedPage.LayoutWidth, actualPage.LayoutWidth), $"Page {expectedPage.PageNumber} width");
            Require(SameDouble(expectedPage.LayoutHeight, actualPage.LayoutHeight), $"Page {expectedPage.PageNumber} height");
            Require(expectedPage.Strokes.Count == actualPage.Strokes.Count, $"第 {expectedPage.PageNumber} 页笔画数");

            for (var strokeIndex = 0; strokeIndex < expectedPage.Strokes.Count; strokeIndex++)
            {
                var expectedStroke = expectedPage.Strokes[strokeIndex];
                var actualStroke = actualPage.Strokes[strokeIndex];
                var fieldPrefix = $"Page {expectedPage.PageNumber} stroke {strokeIndex + 1} ";
                Require(expectedStroke.Tool == actualStroke.Tool, $"{fieldPrefix}工具");
                Require(expectedStroke.Color == actualStroke.Color, $"{fieldPrefix}颜色");
                Require(SameDouble(expectedStroke.Thickness, actualStroke.Thickness), $"{fieldPrefix}粗细");
                Require(SameDouble(expectedStroke.Opacity, actualStroke.Opacity), $"{fieldPrefix}opacity");
                Require(expectedStroke.SmoothLines == actualStroke.SmoothLines, $"{fieldPrefix}平滑设置");
                Require(expectedStroke.Points.Count == actualStroke.Points.Count, $"{fieldPrefix}点数");
                for (var pointIndex = 0; pointIndex < expectedStroke.Points.Count; pointIndex++)
                {
                    var expectedPoint = expectedStroke.Points[pointIndex];
                    var actualPoint = actualStroke.Points[pointIndex];
                    Require(
                        SameDouble(expectedPoint.X, actualPoint.X) &&
                        SameDouble(expectedPoint.Y, actualPoint.Y) &&
                        SameDouble(expectedPoint.Pressure, actualPoint.Pressure) &&
                        SameDouble(expectedPoint.TimestampMs, actualPoint.TimestampMs),
                        $"{fieldPrefix}第 {pointIndex + 1} 个点");
                }
            }
        }

        Require(SequenceEqual(expected.Content.Comments, actual.Content.Comments), "便签");
        Require(SequenceEqual(expected.Content.Shapes, actual.Content.Shapes), "图形");
        Require(SequenceEqual(expected.Content.Images, actual.Content.Images), "图片");
        Require(SequenceEqual(expected.Resources, actual.Resources), "图片资源");
        Require(Equals(expected.Appearance, actual.Appearance), "白板背景");
        Require(Equals(expected.ExpansionRestrictions, actual.ExpansionRestrictions), "推展边限制");
    }

    private static bool SequenceEqual<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right)
        => (left ?? Array.Empty<T>()).SequenceEqual(right ?? Array.Empty<T>());

    public async Task OpenDocumentDeferredAsync(string path, bool deferEditableState = true, bool deferThumbnailRefresh = true)
    {
        var fullPath = Path.GetFullPath(path);
        RunOnUiThread(() =>
        {
            if (!HasDocument && !IsInitializingDocument)
            {
                PrepareDocumentOpen(fullPath);
            }
            else
            {
                _initialDocumentLoadRequested = true;
                DocumentLoadErrorMessage = string.Empty;
            }
        });

        try
        {
            if (IsWhiteboardPath(fullPath))
            {
                var whiteboard = await Task.Run(() => _whiteboardDocumentService.Load(fullPath)).ConfigureAwait(false);
                RunOnUiThread(() => ApplyWhiteboardDocument(fullPath, whiteboard));
                return;
            }

            _documentVersion++;
            var openVersion = ++_deferredOpenVersion;

            var document = await Task.Run(() => _documentService.LoadDocument(fullPath)).ConfigureAwait(false);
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
                if (_currentDocument is not null && PageDisplayMode == PageDisplayMode.Continuous)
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
        catch (Exception exception)
        {
            RunOnUiThread(() =>
            {
                IsInitializingDocument = false;
                DocumentLoadErrorMessage = exception.Message;
            });
            throw;
        }
    }

    public void MergeDocument()
    {
        if (!HasDocument || !IsPdfDocument)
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
            _handwritingPersistenceService,
            whiteboardDocumentService: _whiteboardDocumentService,
            whiteboardRecoveryService: _whiteboardRecoveryService);

        copy.SetRecentDocumentsService(_recentDocumentsService);
        copy.GoHomeCommand = GoHomeCommand;
        return copy;
    }

    public void RecordCurrentDocumentClosed()
    {
        if (IsWhiteboardDocument && HasDocument)
        {
            if (_discardWhiteboardRecoveryOnClose)
            {
                _whiteboardRecoveryService.Delete(DocumentPath);
                _discardWhiteboardRecoveryOnClose = false;
            }
            _recentDocumentsService.RecordClosed(DocumentPath, DocumentTitle);
            return;
        }

        if (_currentDocument is null)
        {
            return;
        }

        _recentDocumentsService.RecordClosed(_currentDocument);
    }

    public void CancelClosePreparation()
    {
        _closePersistenceCompleted = false;
        _discardWhiteboardRecoveryOnClose = false;
        if (IsWhiteboardDocument && HasUnsavedChanges)
        {
            ScheduleWhiteboardRecoverySave();
        }
    }

    public bool TryCloseDocument(IUnsavedChangesPromptService promptService)
    {
        if (!HasDocument)
        {
            return true;
        }

        if (_closePersistenceCompleted)
        {
            DebugLog.Write($"TryCloseDocument already prepared: {DocumentPath}");
            return true;
        }

        var committedPendingInk = PendingInkCommitProvider?.Invoke() == true;
        if (committedPendingInk)
        {
            MarkDocumentDirty();
        }
        DebugLog.Write(
            $"TryCloseDocument: {DocumentPath}; dirty={HasUnsavedChanges}; " +
            $"pendingInkCommitted={committedPendingInk}");

        if (!HasUnsavedChanges)
        {
            if (IsWhiteboardDocument)
            {
                try
                {
                    CancelWhiteboardRecoverySave();
                    SaveWhiteboardViewportOnly();
                    _discardWhiteboardRecoveryOnClose = true;
                }
                catch (Exception exception)
                {
                    ShowSaveFailure(exception);
                    return false;
                }
            }
            _closePersistenceCompleted = true;
            return true;
        }

        var decision = promptService.ConfirmClose(DocumentTitle);
        DebugLog.Write($"TryCloseDocument decision: {DocumentPath}; decision={decision}");
        if (decision == UnsavedChangesDecision.Cancel)
        {
            _closePersistenceCompleted = false;
            _discardWhiteboardRecoveryOnClose = false;
            return false;
        }

        if (decision == UnsavedChangesDecision.DontSave)
        {
            if (IsWhiteboardDocument)
            {
                try
                {
                    CancelWhiteboardRecoverySave();
                    SaveWhiteboardViewportOnly();
                    _discardWhiteboardRecoveryOnClose = true;
                }
                catch (Exception exception)
                {
                    ShowSaveFailure(exception);
                    return false;
                }
            }
            _closePersistenceCompleted = true;
            return true;
        }

        try
        {
            _discardWhiteboardRecoveryOnClose = false;
            SaveDocument();
            _closePersistenceCompleted = true;
            DebugLog.Write($"TryCloseDocument save completed: {DocumentPath}");
            return true;
        }
        catch (Exception exception)
        {
            ShowSaveFailure(exception);
            return false;
        }
    }

    private static void ShowSaveFailure(Exception exception)
    {
        MessageBox.Show(
            FormattableString.Invariant($"无法保存当前文件。\n\n{exception.Message}"),
            "保存失败",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void SaveWhiteboardViewportOnly()
    {
        if (!IsWhiteboardDocument || string.IsNullOrWhiteSpace(DocumentPath))
        {
            return;
        }

        CaptureLiveWhiteboardViewport();
        var persisted = _whiteboardDocumentService.Load(DocumentPath);
        var viewport = new WhiteboardViewportSnapshot(
            WhiteboardZoom,
            WhiteboardCenterX,
            WhiteboardCenterY,
            WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion);
        _whiteboardDocumentService.Save(DocumentPath, persisted with
        {
            Viewport = viewport,
            InitialViewportPending = false,
        });
        var verified = _whiteboardDocumentService.Load(DocumentPath);
        if (!Equals(verified.Viewport, viewport))
        {
            throw new IOException("Saving the whiteboard viewport on close failed verification.");
        }
        DebugLog.Write($"Whiteboard viewport saved: {DocumentPath}; zoom={WhiteboardZoom}; center=({WhiteboardCenterX}, {WhiteboardCenterY})");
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
                var serializedInk = _pageInkStrokes.TryGetValue(pageNumber, out var rawPageStrokes)
                    ? HandwritingInkCodec.Encode(rawPageStrokes)
                    : null;
                return new HandwritingPageState(pageNumber, strokes, layoutWidth, layoutHeight, serializedInk);
            })
            .ToArray();

        var comments = _pageCommentAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(comment => new HandwritingCommentState(
                item.Key,
                comment.BaseX,
                comment.BaseY,
                comment.Text ?? string.Empty,
                comment.BorderColor,
                comment.FillColor,
                comment.BorderThickness,
                comment.Id,
                comment.Kind,
                comment.LayerId)))
            .ToArray();

        var layers = DocumentLayers.Select(layer => layer.ToState()).ToArray();

        var shapes = _pageShapeAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(shape => new HandwritingShapeState(
                item.Key,
                shape.BaseX,
                shape.BaseY,
                shape.BaseWidth,
                shape.BaseHeight,
                shape.StrokeColor,
                shape.FillColor,
                shape.StrokeThickness)))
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
                img.Rotation,
                img.BorderColor,
                img.BorderThickness)))
            .ToArray();

        return new HandwritingDocumentState(DocumentPath, pages, comments, shapes, images, layers);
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
            var thickness = GetPersistedStrokeThickness(stroke.DrawingAttributes);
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

    private static double GetPersistedStrokeThickness(DrawingAttributes attributes)
    {
        if (!attributes.IsHighlighter)
        {
            return Math.Max(0.5, Math.Max(attributes.Width, attributes.Height));
        }

        var width = Math.Max(0.5, attributes.Width);
        var height = Math.Max(0.5, attributes.Height);
        if (Math.Abs(width - height) < 0.01)
        {
            return width;
        }

        return Math.Max(0.5, Math.Min(width / 0.42, height / 1.95));
    }

    private void RebuildToolbarEntries()
    {
        ToolbarEntries.Clear();

        var displayedTool = DisplayedTool;

        foreach (var tool in Enum.GetValues<EditorToolKind>())
        {
            ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, false, tool == displayedTool)
            {
                ToolIconBrush = tool is EditorToolKind.Pen or EditorToolKind.Highlighter
                    ? CreateToolIconBrush(tool)
                    : null,
            });
            if (tool == displayedTool)
            {
                ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, true, false)
                {
                    ToolIconBrush = tool is EditorToolKind.Pen or EditorToolKind.Highlighter
                        ? CreateToolIconBrush(tool)
                        : null,
                });
            }
        }
    }

    private void InitializeToolSettings()
    {
        _toolSettings[EditorToolKind.Select] = new EditorToolSettingsViewModel(EditorToolKind.Select, Colors.Black, 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Pen] = new EditorToolSettingsViewModel(EditorToolKind.Pen, Color.FromRgb(17, 24, 39), 2.5, 1.0, false, false);
        _toolSettings[EditorToolKind.Highlighter] = new EditorToolSettingsViewModel(EditorToolKind.Highlighter, Color.FromRgb(250, 204, 21), 12, 0.26, true, false);
        _toolSettings[EditorToolKind.Eraser] = new EditorToolSettingsViewModel(EditorToolKind.Eraser, Colors.White, 12, 1.0, false);
        _toolSettings[EditorToolKind.Shape] = new EditorToolSettingsViewModel(EditorToolKind.Shape, Color.FromRgb(37, 99, 235), 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Lasso] = new EditorToolSettingsViewModel(EditorToolKind.Lasso, Colors.Black, 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Comment] = new EditorToolSettingsViewModel(EditorToolKind.Comment, Color.FromRgb(220, 38, 38), 2.5, 1.0, true);
        foreach (var settings in _toolSettings.Values)
        {
            settings.PropertyChanged += (_, _) =>
            {
                if (ReferenceEquals(settings, ActiveToolSettings) || settings.Tool == SelectedTool)
                {
                    ApplyCurrentToolSettingsToWorkspace();
                }
                if (settings.Tool == EditorToolKind.Pen)
                {
                    RaisePropertyChanged(nameof(IsPenTipHighlightEnabled));
                    RaisePropertyChanged(nameof(IsTemporaryEraserTipSizeSyncEnabled));
                }
                if (settings.Tool is EditorToolKind.Pen or EditorToolKind.Highlighter)
                {
                    RaisePropertyChanged(nameof(EraserHitDiameter));
                    RaisePropertyChanged(nameof(PenToolIconBrush));
                    RaisePropertyChanged(nameof(HighlighterToolIconBrush));
                    RebuildToolbarEntries();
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
                    LinePredictionEnabled = settings.LinePredictionEnabled,
                    PenTipHighlightEnabled = settings.PenTipHighlightEnabled,
                    TemporaryEraserSyncsTipSize = settings.TemporaryEraserSyncsTipSize,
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
            // Best effort: tool settings persistence is non-critical.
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
                _selectedTool = Enum.IsDefined(typeof(EditorToolKind), savedTool) ? savedTool : EditorToolKind.Select;
                if (_selectedTool is EditorToolKind.Pen or EditorToolKind.Highlighter)
                {
                    _lastDrawingTool = _selectedTool;
                }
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
                settings.LinePredictionEnabled = entry.LinePredictionEnabled;
                settings.PenTipHighlightEnabled = entry.PenTipHighlightEnabled;
                settings.TemporaryEraserSyncsTipSize = entry.TemporaryEraserSyncsTipSize;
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
            // Best effort: a corrupted settings file should not prevent editor from loading.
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
        => CreateDrawingAttributes(SelectedTool);

    private DrawingAttributes CreateDrawingAttributes(EditorToolKind tool)
    {
        var settings = ResolveToolSettings(tool);
        var attributes = new DrawingAttributes
        {
            Color = settings.Color,
            Width = Math.Max(0.5, settings.Thickness),
            Height = Math.Max(0.5, settings.Thickness),
            FitToCurve = settings.SmoothLines,
            IsHighlighter = tool == EditorToolKind.Highlighter,
            IgnorePressure = false,
        };

        if (tool == EditorToolKind.Highlighter)
        {
            attributes.StylusTip = StylusTip.Ellipse;
            attributes.Width = Math.Max(0.5, settings.Thickness);
            attributes.Height = Math.Max(0.5, settings.Thickness);
            attributes.FitToCurve = true;
        }

        return attributes;
    }

    private void ApplyCurrentToolSettingsToWorkspace()
    {
        RaisePropertyChanged(nameof(CurrentDrawingAttributes));
        RaisePropertyChanged(nameof(EraserHitDiameter));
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
        ClearPageImageCache();
        _currentDocument = document;
        DocumentKind = DocumentKind.Pdf;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        DocumentLayers.Clear();
        _trackedLayers.Clear();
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
        ContinuousPages.Clear();
        if (PageDisplayMode == PageDisplayMode.Continuous)
        {
            InitializeContinuousPages(document);
        }
        SelectPage(1);
        if (!skipThumbnailRefresh)
        {
            StartThumbnailRefresh(document);
        }
        ClearUnsavedChanges();
        _recentDocumentsService.RecordOpened(document);
        RaiseWorkspaceStatePropertiesChanged();
    }

    private void CaptureLiveWhiteboardViewport()
    {
        if (!IsWhiteboardDocument)
        {
            return;
        }

        var snapshot = WhiteboardViewportSnapshotProvider?.Invoke();
        if (snapshot is null)
        {
            return;
        }

        SetWhiteboardViewport(
            snapshot.Zoom,
            snapshot.OffsetX,
            snapshot.OffsetY,
            markDirty: false,
            notifyViewportPosition: false);
        _whiteboardViewportCoordinateSpaceVersion = WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion;
    }

    private void ApplyWhiteboardDocument(string path, WhiteboardDocument document)
    {
        var sourcePath = Path.GetFullPath(path);
        _closePersistenceCompleted = false;
        var recoveryDocument = _whiteboardRecoveryService.LoadNewerThanSource(sourcePath);
        var restoredFromRecovery = recoveryDocument is not null;
        _discardWhiteboardRecoveryOnClose = false;
        if (recoveryDocument is not null)
        {
            document = recoveryDocument with
            {
                Title = string.IsNullOrWhiteSpace(recoveryDocument.Title) ? document.Title : recoveryDocument.Title,
                Content = recoveryDocument.Content with { SourcePath = sourcePath },
            };
            DebugLog.Write($"Restored whiteboard recovery snapshot: {sourcePath}");
        }

        _documentVersion++;
        _deferredOpenVersion++;
        CancelThumbnailRefresh();
        CancelCurrentPageRefresh();
        CancelContinuousPagesRefresh();
        ClearPageImageCache();
        _currentDocument = null;
        DocumentKind = DocumentKind.Whiteboard;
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
        _trackedShapes.Clear();
        ClearAnnotationSelections();

        var fullPath = sourcePath;
        DocumentTitle = string.IsNullOrWhiteSpace(document.Title) ? Path.GetFileNameWithoutExtension(fullPath) : document.Title;
        DocumentPath = fullPath;
        // The same file can be reopened in the same editor instance. Notify the
        // workspace explicitly so it performs one fresh content-aware restore.
        RaisePropertyChanged(nameof(DocumentPath));
        IsSampleDocument = false;
        IsInitializingDocument = false;
        DocumentLoadErrorMessage = string.Empty;
        CurrentPageRenderErrorMessage = string.Empty;
        CurrentPageImage = null;
        Thumbnails.Clear();
        ContinuousPages.Clear();
        TotalPages = 1;
        CurrentPageNumber = 1;
        _whiteboardCanvasWidth = Math.Max(WhiteboardDocument.MinimumCanvasWidth, document.CanvasWidth);
        _whiteboardCanvasHeight = Math.Max(WhiteboardDocument.MinimumCanvasHeight, document.CanvasHeight);
        _whiteboardOffsetX = document.Viewport.OffsetX;
        _whiteboardOffsetY = document.Viewport.OffsetY;
        _whiteboardViewportCoordinateSpaceVersion = Math.Max(1, document.Viewport.CoordinateSpaceVersion);
        _isInitialWhiteboardViewportPending = document.InitialViewportPending;
        WhiteboardAppearance = document.Appearance ?? WhiteboardAppearance.Default;
        _whiteboardExpansionRestrictions = document.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None;
        PageFitScale = 1;
        PageZoom = 1;
        CurrentPageLayoutWidth = _whiteboardCanvasWidth;
        CurrentPageLayoutHeight = _whiteboardCanvasHeight;
        CurrentPageHasNativeText = false;

        RestoreWhiteboardResources(document.Resources);
        ApplyEditableState(document.Content);
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(1);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(1);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(1);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(1);
        TrackCurrentPageStateForDirtyTracking();
        SetWhiteboardViewport(document.Viewport.Zoom, _whiteboardOffsetX, _whiteboardOffsetY, markDirty: false);
        ClearSelectedTextStateForCurrentPage();
        if (restoredFromRecovery)
        {
            HasUnsavedChanges = true;
        }
        else
        {
            ClearUnsavedChanges();
        }
        _recentDocumentsService.RecordOpened(DocumentPath, DocumentTitle);
        RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
        RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
        RaisePropertyChanged(nameof(IsInitialWhiteboardViewportPending));
        RaiseWorkspaceStatePropertiesChanged();
    }

    private IReadOnlyList<WhiteboardResource> CollectWhiteboardResources()
    {
        var storageDirectory = GetImageStorageDirectory();
        if (!Directory.Exists(storageDirectory)) return Array.Empty<WhiteboardResource>();

        return _pageImageAnnotations.Values
            .SelectMany(collection => collection)
            .Select(image => Directory.GetFiles(storageDirectory, image.ImageId + ".*").FirstOrDefault())
            .Where(file => !string.IsNullOrWhiteSpace(file) && File.Exists(file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(file => new WhiteboardResource(
                Path.GetFileNameWithoutExtension(file!),
                Path.GetExtension(file!),
                Convert.ToBase64String(File.ReadAllBytes(file!))))
            .ToArray();
    }

    private void RestoreWhiteboardResources(IReadOnlyList<WhiteboardResource>? resources)
    {
        if (resources is null || resources.Count == 0) return;
        var storageDirectory = GetImageStorageDirectory();
        Directory.CreateDirectory(storageDirectory);
        foreach (var resource in resources)
        {
            if (string.IsNullOrWhiteSpace(resource.DataBase64) ||
                !TryGetSafeWhiteboardResourcePath(storageDirectory, resource, out var resourcePath))
            {
                continue;
            }

            File.WriteAllBytes(resourcePath, Convert.FromBase64String(resource.DataBase64));
        }
    }

    private Brush CreateToolIconBrush(EditorToolKind tool)
    {
        var color = ResolveToolSettings(tool).Color;
        return new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
    }

    private static bool TryGetSafeWhiteboardResourcePath(
        string storageDirectory,
        WhiteboardResource resource,
        out string resourcePath)
    {
        resourcePath = string.Empty;
        if (string.IsNullOrWhiteSpace(resource.Id) ||
            resource.Id.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')))
        {
            return false;
        }

        var extension = string.IsNullOrWhiteSpace(resource.Extension) ? ".png" : resource.Extension.Trim();
        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        if (extension.Length > 8 ||
            extension.Skip(1).Any(ch => !char.IsLetterOrDigit(ch)))
        {
            return false;
        }

        var root = Path.GetFullPath(storageDirectory);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }

        var candidate = Path.GetFullPath(Path.Combine(root, resource.Id + extension.ToLowerInvariant()));
        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        resourcePath = candidate;
        return true;
    }

    private static bool IsWhiteboardPath(string path)
        => string.Equals(Path.GetExtension(path), WhiteboardDocumentService.FileExtension, StringComparison.OrdinalIgnoreCase);

    private void ResetDocumentState(string title)
    {
        CancelThumbnailRefresh();
        CancelCurrentPageRefresh();
        ClearPageImageCache();
        _currentDocument = null;
        DocumentKind = DocumentKind.Pdf;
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
        DocumentLayers.Clear();
        _trackedLayers.Clear();
        ClearAnnotationSelections();

        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1)
            {
                continue;
            }

            SetPageLayoutMetrics(pageState.PageNumber, pageState.LayoutWidth, pageState.LayoutHeight);
            _pageInkStrokes[pageState.PageNumber] = CreateStrokeCollection(pageState);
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
                commentState.Text ?? string.Empty,
                commentState.Id,
                commentState.Kind,
                commentState.LayerId)
            {
                BorderColor = commentState.BorderColor ?? Color.FromRgb(229, 209, 139),
                FillColor = commentState.FillColor ?? Color.FromRgb(255, 253, 244),
                BorderThickness = commentState.BorderThickness > 0 ? commentState.BorderThickness : 3,
            });
        }

        foreach (var layerState in state.Layers ?? Array.Empty<HandwritingLayerState>())
        {
            if (string.IsNullOrWhiteSpace(layerState.Id))
            {
                continue;
            }

            var layer = new DocumentLayerViewModel(layerState);
            DocumentLayers.Add(layer);
            TrackDocumentLayer(layer);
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
                shapeState.Height)
            {
                StrokeColor = shapeState.StrokeColor ?? Color.FromRgb(201, 74, 74),
                FillColor = shapeState.FillColor ?? Color.FromArgb(0x11, 0xC9, 0x4A, 0x4A),
                StrokeThickness = shapeState.StrokeThickness > 0 ? shapeState.StrokeThickness : 2,
            });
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
            annotation.BorderColor = imageState.BorderColor ?? Color.FromRgb(74, 144, 217);
            annotation.BorderThickness = imageState.BorderThickness > 0 ? imageState.BorderThickness : 2;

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

    private static StrokeCollection CreateStrokeCollection(HandwritingPageState pageState)
    {
        if (HandwritingInkCodec.TryDecode(pageState.SerializedInk, out var serializedStrokes) &&
            serializedStrokes.Count == pageState.Strokes.Count)
        {
            NormalizeHighlighterDrawingAttributes(serializedStrokes);
            return serializedStrokes;
        }

        return CreateStrokeCollection(pageState.Strokes);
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
                IgnorePressure = false,
            };

            if (stroke.Tool == EditorToolKind.Highlighter)
            {
                drawingAttributes.StylusTip = StylusTip.Ellipse;
                drawingAttributes.Width = Math.Max(0.5, stroke.Thickness);
                drawingAttributes.Height = Math.Max(0.5, stroke.Thickness);
            }

            var restoredStroke = new Stroke(stylusPoints)
            {
                DrawingAttributes = drawingAttributes,
            };

            restoredStrokes.Add(restoredStroke);
        }

        return new StrokeCollection(restoredStrokes);
    }

    private static void NormalizeHighlighterDrawingAttributes(StrokeCollection strokes)
    {
        foreach (var stroke in strokes)
        {
            if (!stroke.DrawingAttributes.IsHighlighter)
            {
                continue;
            }

            var attributes = stroke.DrawingAttributes.Clone();
            var diameter = GetPersistedStrokeThickness(attributes);
            attributes.StylusTip = StylusTip.Ellipse;
            attributes.Width = diameter;
            attributes.Height = diameter;
            attributes.StylusTipTransform = Matrix.Identity;
            attributes.IsHighlighter = true;
            stroke.DrawingAttributes = attributes;
        }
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
        RaiseDocumentKindCommandStatesChanged();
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

    private void RaiseDocumentKindCommandStatesChanged()
    {
        ToggleRecognitionModeCommand.RaiseCanExecuteChanged();
        SetPageDisplayModeCommand.RaiseCanExecuteChanged();
        MergeDocumentCommand.RaiseCanExecuteChanged();
        OpenPageManagerCommand.RaiseCanExecuteChanged();
        OpenAddPageCommand.RaiseCanExecuteChanged();
        OpenWhiteMarginCommand.RaiseCanExecuteChanged();
        ToggleWhiteboardAppearancePickerCommand.RaiseCanExecuteChanged();
        SetWhiteboardBackgroundColorCommand.RaiseCanExecuteChanged();
        SetWhiteboardPatternCommand.RaiseCanExecuteChanged();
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
        var clamped = Math.Clamp(zoom, 0.25, 15.0);
        if (Math.Abs(clamped - PageZoom) < 0.0001)
        {
            return;
        }

        PageZoom = clamped;
    }

    private void RefreshCurrentPageForScaleChange()
    {
        BeginInteractiveZoom();
        RefreshCurrentPageCommentPositions();
        RefreshCurrentPageShapePositions();
        RefreshCurrentPageImagePositions();
        RefreshSelectedTextHighlights();
        DebounceScaledPageRefresh();
    }

    private void DebounceScaledPageRefresh()
    {
        CancelPageScaleRefreshDebounce();

        if (CurrentPageNumber <= 0 || !HasDocument)
        {
            EndInteractiveZoom();
            return;
        }

        var cancellationSource = new CancellationTokenSource();
        _pageScaleRefreshDebounceCancellationSource = cancellationSource;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(140, cancellationSource.Token).ConfigureAwait(false);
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

    private void CancelPageScaleRefreshDebounce()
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
            _pageScaleRefreshDebounceCancellationSource = null;
        }
    }

    private void BeginInteractiveZoom()
    {
        IsInteractiveZooming = true;
    }

    private void EndInteractiveZoom()
    {
        IsInteractiveZooming = false;
    }

    private void RefreshCurrentPageCommentPositions()
    {
        var positionScale = IsWhiteboardDocument ? 1.0 : PageScale;
        var viewportZoom = IsWhiteboardDocument ? WhiteboardZoom : 1.0;
        foreach (var comment in CurrentPageCommentAnnotations)
        {
            comment.UpdateDisplayPosition(positionScale);
            comment.UpdateViewportCompensationScale(viewportZoom);
        }
    }

    private void RefreshCurrentPageShapePositions()
    {
        var scale = IsWhiteboardDocument ? 1.0 : PageScale;
        foreach (var shape in CurrentPageShapeAnnotations)
        {
            shape.UpdateDisplayBounds(scale);
        }
    }

    private void RefreshCurrentPageImagePositions()
    {
        var scale = IsWhiteboardDocument ? 1.0 : PageScale;
        foreach (var image in CurrentPageImageAnnotations)
        {
            image.UpdateDisplayBounds(scale);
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
        CancelPageScaleRefreshDebounce();
        CancelCurrentPageRefresh();

        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            EndInteractiveZoom();
            return;
        }

        if (TryGetCachedPageImage(pageNumber, PageScale, out var cachedImage))
        {
            CurrentPageRenderErrorMessage = string.Empty;
            CurrentPageImage = cachedImage;
            UpdateContinuousPageImage(pageNumber, cachedImage);
            IsCurrentPageRendering = false;
            EndInteractiveZoom();
            _currentPageRenderTask = Task.CompletedTask;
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
                    CachePageImage(pageNumber, scale, pageImage);
                    CurrentPageImage = pageImage;
                    UpdateContinuousPageImage(pageNumber, pageImage);
                    EndInteractiveZoom();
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
                    EndInteractiveZoom();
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
            item.IsInteractiveScaling = IsInteractiveZooming;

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
            page.IsInteractiveScaling = IsInteractiveZooming;
        }

        if (PageDisplayMode == PageDisplayMode.Continuous && _currentDocument is not null && ContinuousPages.Count > 0)
        {
            DebounceContinuousScaleRefresh();
        }
    }

    private void CancelContinuousScaleRefreshDebounce()
    {
        try
        {
            _continuousScaleRefreshDebounceCancellationSource?.Cancel();
        }
        catch
        {
        }
        finally
        {
            _continuousScaleRefreshDebounceCancellationSource?.Dispose();
            _continuousScaleRefreshDebounceCancellationSource = null;
        }
    }

    private void DebounceContinuousScaleRefresh()
    {
        CancelContinuousScaleRefreshDebounce();

        var cancellationSource = new CancellationTokenSource();
        _continuousScaleRefreshDebounceCancellationSource = cancellationSource;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(180, cancellationSource.Token).ConfigureAwait(false);
                if (cancellationSource.IsCancellationRequested)
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (!cancellationSource.IsCancellationRequested &&
                        PageDisplayMode == PageDisplayMode.Continuous &&
                        _currentDocument is not null &&
                        ContinuousPages.Count > 0)
                    {
                        RefreshContinuousPagesAroundCurrent(forceRender: true);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
        });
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
        try
        {
            var totalPages = ContinuousPages.Count;
            if (totalPages == 0 || centerPage < 1)
            {
                return;
            }

            // Build render order: center page first, then expand outward in waves
            var renderOrder = new List<int> { centerPage };
            for (int offset = 1; offset <= ContinuousPageBuffer; offset++)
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

            RunOnUiThread(() => ReleaseDistantContinuousPageImages(centerPage));

            foreach (var pageNumber in renderOrder)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var item = ContinuousPages.FirstOrDefault(p => p.PageNumber == pageNumber);
                if (item is null)
                {
                    continue;
                }

                if (!forceRender && item.PageImage is not null)
                {
                    continue;
                }

                var renderScale = Math.Max(0.5, PageScale);
                if (TryGetCachedPageImage(pageNumber, renderScale, out var cachedImage))
                {
                    RunOnUiThread(() => UpdateContinuousPageImage(pageNumber, cachedImage));
                    continue;
                }

                var image = await _pageImageService.RenderPageAsync(document, pageNumber, renderScale, cancellationToken).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested || versionAtStart != _continuousPagesRenderVersion)
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    CachePageImage(pageNumber, renderScale, image);
                    UpdateContinuousPageImage(pageNumber, image);
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    private void ReleaseDistantContinuousPageImages(int centerPage)
    {
        foreach (var page in ContinuousPages)
        {
            if (Math.Abs(page.PageNumber - centerPage) > ContinuousPageBuffer)
            {
                page.PageImage = null;
            }
        }
    }

    private static (int PageNumber, int ScaleBucket) CreatePageImageCacheKey(int pageNumber, double scale)
        => (pageNumber, (int)Math.Round(Math.Log(Math.Max(0.25, scale), 1.15), MidpointRounding.AwayFromZero));

    private bool TryGetCachedPageImage(int pageNumber, double scale, out ImageSource image)
    {
        var key = CreatePageImageCacheKey(pageNumber, scale);
        lock (_pageImageCacheLock)
        {
            if (!_pageImageCache.TryGetValue(key, out image!))
            {
                return false;
            }

            if (_pageImageCacheNodes.TryGetValue(key, out var node))
            {
                _pageImageCacheRecency.Remove(node);
                _pageImageCacheRecency.AddFirst(node);
            }
            return true;
        }
    }

    private void CachePageImage(int pageNumber, double scale, ImageSource image)
    {
        var key = CreatePageImageCacheKey(pageNumber, scale);
        lock (_pageImageCacheLock)
        {
            if (_pageImageCacheNodes.Remove(key, out var existingNode))
            {
                _pageImageCacheRecency.Remove(existingNode);
            }

            _pageImageCache[key] = image;
            var node = _pageImageCacheRecency.AddFirst(key);
            _pageImageCacheNodes[key] = node;

            while (_pageImageCache.Count > MaxCachedPageImages && _pageImageCacheRecency.Last is { } last)
            {
                _pageImageCacheRecency.RemoveLast();
                _pageImageCacheNodes.Remove(last.Value);
                _pageImageCache.Remove(last.Value);
            }
        }
    }

    private void ClearPageImageCache()
    {
        lock (_pageImageCacheLock)
        {
            _pageImageCache.Clear();
            _pageImageCacheNodes.Clear();
            _pageImageCacheRecency.Clear();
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
    public Brush? ToolIconBrush { get; init; }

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
