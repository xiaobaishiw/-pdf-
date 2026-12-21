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
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel : ObservableObject
{
    private const int MaxInsertedImagePixelDimension = 4096;
    private const long MaxInsertedImagePixelCount = 16_777_216;
    private const double InitialImageMaxPageFraction = 0.72;
    private const double InitialImageMinimumDisplaySize = 72;
    private readonly IPdfDocumentService _documentService;
    private readonly IPdfFileDialogService _fileDialogService;
    private readonly IPdfThumbnailService _thumbnailService;
    private readonly IPdfPageImageService _pageImageService;
    private readonly IPdfTextSelectionService _textSelectionService;
    private readonly IPdfOfflineOcrService _offlineOcrService;
    private readonly IClipboardService _clipboardService;
    private readonly IHandwritingPersistenceService _handwritingPersistenceService;
    private readonly IToolSettingsStore _toolSettingsStore;
    private bool _loadingToolSettings;
    private bool _thicknessChanged;
    private EditorToolKind _toolBeforeEraser = EditorToolKind.Pen;
    private readonly Dictionary<EditorToolKind, EditorToolSettingsViewModel> _toolSettings = new();
    private EditorToolKind _selectedTool = EditorToolKind.Select;
    private EditorToolKind _lastDrawingTool = EditorToolKind.Pen;
    private EditorToolKind _toolBeforeSelection = EditorToolKind.Pen;
    private bool _selectionFromSpace;
    private Point? _settingsInputAnchorPoint;
    private bool _isTemporaryEraserActive;
    private bool _isTemporarySelectionActive;
    private bool _isTemporaryLassoActive;
    private EditorRibbonTab _selectedRibbonTab = EditorRibbonTab.Start;
    private bool _isFullscreenFocusMode;
    private bool _isChromeCollapsed;
    private bool _isSettingsOpen;
    private bool _isCommentSettingsOpen;
    private bool _isPenSettingsOpen;
    private bool _holdToShapeEnabled;
    private int _holdToShapeDwellMilliseconds = 450;
    private bool _isFullscreenToolbarExpanded;
    private bool _isRecognitionModeEnabled;
    private enum Sidebar { None, Pages, Layers }
    private Sidebar _sidebar = Sidebar.Pages;
    // PDF 默认以连续页打开；白板仍由 DocumentKind 切换强制为单页。
    private PageDisplayMode _pageDisplayMode = PageDisplayMode.Continuous;
    private PageDisplayMode? _pdfPageDisplayModeBeforeWhiteboard;
    private ToolbarDockState _toolbarDockState = new(ToolbarDockEdge.Right, 96);
    private double _pageFitScale = 1.0;
    private double _pageZoom = 1.0;
    private double _currentPageImageRenderScale = 1.0;
    private double _currentPageLayoutWidth;
    private double _currentPageLayoutHeight;
    private readonly Dictionary<int, (double LayoutWidth, double LayoutHeight)> _pageLayoutMetrics = new();
    private readonly Dictionary<int, (double LayoutWidth, double LayoutHeight)> _pageDocumentLayoutMetrics = new();
    private readonly Dictionary<int, bool> _pageHasNativeText = new();
    private readonly Dictionary<int, PdfTextSelectionState> _pageTextSelections = new();
    private bool _currentPageHasNativeText;
    private string _selectedText = string.Empty;
    private int _textSelectionVersion;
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
    private bool _isSaving;
    private DocumentSaveProgress? _saveProgress;
    internal (DocumentSaveStep Step, TimeSpan Duration) SaveProgress =>
        IsSaving && _saveProgress is { } live ? (live.Step, live.Duration) : default;
    private bool _hasEditableSelection;
    private int _documentVersion;
    private int _documentChangeVersion;
    // ChangeVersion is monotonic for in-flight saves. A PDF content revision
    // follows undo/redo so revisiting the exact saved state clears the dirty flag.
    private int _contentRevision;
    private int? _savedContentRevision;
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
    private (int PageNumber, int ScaleBucket, int First, int Last)? _continuousRenderTarget;
    private (int First, int Last) _continuousViewport;
    private int _continuousPagesRenderVersion;
    private CancellationTokenSource? _pageScaleRefreshDebounceCancellationSource;
    private CancellationTokenSource? _continuousScaleRefreshDebounceCancellationSource;
    private CancellationTokenSource? _whiteboardRecoverySaveDebounceCancellationSource;
    private readonly SemaphoreSlim _whiteboardRecoverySaveGate = new(1, 1);
    private readonly PageImageCache _pageImageCache = new();
    private readonly HashSet<int> _renderedContinuousPages = [];
    private readonly Dictionary<int, StrokeCollection> _pageInkStrokes = new();
    private readonly HashSet<StrokeCollection> _trackedStrokeCollections = new();
    private readonly HashSet<CommentAnnotationViewModel> _trackedComments = new();
    private readonly HashSet<ShapeAnnotationViewModel> _trackedShapes = new();
    private readonly HashSet<ImageAnnotationViewModel> _trackedImages = new();
    private IRecentDocumentsService _recentDocumentsService = new RecentDocumentsService();
    private EditorToolSettingsViewModel? _activeToolSettings;
    private ColorSlotViewModel? _selectedColorSlot;
    private ColorSlotViewModel? _editingColorSlot;
    private readonly IPageOperationService _pageOperationService;
    private readonly IWhiteboardDocumentService _whiteboardDocumentService;
    private readonly IWhiteboardRecoveryService _whiteboardRecoveryService;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private DocumentKind _documentKind = DocumentKind.Pdf;
    private double _whiteboardCanvasWidth = WhiteboardDocument.DefaultCanvasWidth;
    private double _whiteboardCanvasHeight = WhiteboardDocument.DefaultCanvasHeight;
    private double _whiteboardOffsetX = WhiteboardDocument.DefaultCanvasWidth / 2;
    private double _whiteboardOffsetY = WhiteboardDocument.DefaultCanvasHeight / 2;
    private double _whiteboardBackgroundOriginX;
    private double _whiteboardBackgroundOriginY;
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
    private bool _isInlineCommentSettingsOpen;
    private bool _isCommentEditorOpen;
    private bool _isDeleteConfirmationOpen;
    private bool _isLayerNameOpen;
    private bool _isLayerEditorOpen;
    private string _layerCreationBackgroundColor = WhiteboardAppearance.Default.BackgroundColor;
    private WhiteboardBackgroundPattern _layerCreationPattern = WhiteboardAppearance.Default.Pattern;
    private double _layerCreationCanvasWidth = WhiteboardDocument.DefaultCanvasWidth;
    private double _layerCreationCanvasHeight = WhiteboardDocument.DefaultCanvasHeight;
    private CommentAnnotationViewModel? _pendingComment;
    private CommentAnnotationViewModel? _activeComment;
    private CommentAnnotationViewModel? _commentToDelete;
    private DocumentLayerViewModel? _layerToDelete;
    private DocumentLayerViewModel? _activeLayer;
    private EmbeddedWhiteboardSnapshot? _embeddedWhiteboardSnapshot;
    private bool _isEmbeddedWhiteboardDocument;
    private string _layerNameDraft = string.Empty;
    private ImageSource?[]? _pendingThumbnailPreviews;
    private int _copiedPageNumber;
    private ObservableCollection<Views.Controls.PageManagerItemViewModel> _pageManagerItems = new();
    private ObservableCollection<DocumentLayerViewModel> _documentLayers = new();
    private readonly HashSet<DocumentLayerViewModel> _trackedLayers = new();

    private sealed record EmbeddedWhiteboardSnapshot(
        HandwritingDocumentState Content,
        int CurrentPageNumber,
        PageDisplayMode PageDisplayMode,
        EditorRibbonTab SelectedRibbonTab,
        EditorToolKind SelectedTool,
        bool IsRecognitionModeEnabled,
        DocumentKind ParentDocumentKind,
        double CanvasWidth,
        double CanvasHeight,
        WhiteboardViewportSnapshot Viewport,
        WhiteboardAppearance Appearance,
        WhiteboardExpansionRestrictions ExpansionRestrictions,
        IReadOnlyList<WhiteboardResource> Resources,
        double BackgroundOriginX,
        double BackgroundOriginY,
        bool InitialViewportPending);

    private sealed record PreparedDocumentSave(
        string Path,
        int DocumentVersion,
        int ChangeVersion,
        WhiteboardDocument? Whiteboard,
        HandwritingDocumentState? Handwriting,
        bool DeleteWhiteboardRecovery,
        bool RecordWhiteboardRecent,
        PdfDocumentInfo? RecentPdfDocument,
        OcrResultCache.PendingSave? Recognition = null,
        int? ContentRevision = null,
        LocalVersionSession? Versions = null,
        int VersionPage = 1,
        int VersionPages = 0);

    private sealed record SaveWriteOutcome(PreparedDocumentSave Prepared, string? RelocatedFromPath);

    private Stack<EditorHistoryEntry> _editorUndoStack = new();
    private Stack<EditorHistoryEntry> _editorRedoStack = new();
    private EditorHistorySnapshot? _editorHistoryBaseline;
    private System.Windows.Threading.DispatcherTimer? _historyMutationTimer;
    private const int HistoryMutationDelayMilliseconds = 650;
    private int _historyTransactionDepth;
    private bool _historyTransactionChanged;
    private EditorHistorySnapshot? _historyTransactionBefore;
    private bool _inlineCommentHistoryActive;
    private int _interactiveEditDepth;
    private bool _interactiveEditChanged;
    private bool _isRestoringHistory;

    private sealed record EditorHistoryEntry(EditorHistorySnapshot Before, EditorHistorySnapshot After,
        RecognitionCorrection? Correction=null, DraftStep? Draft=null, string? Action=null)
    {
        public DateTime At { get; } = DateTime.Now;
    }

    private sealed record EditorHistorySnapshot(
        int PageNumber,
        InkHistorySnapshot Ink,
        int InkStrokeCount,
        double LayoutWidth,
        double LayoutHeight,
        IReadOnlyList<HandwritingCommentState> Comments,
        IReadOnlyList<HandwritingShapeState> Shapes,
        IReadOnlyList<HandwritingImageState> Images,
        IReadOnlyDictionary<string, ImageSource?> ImageSources,
        IReadOnlyList<HandwritingLayerState> Layers,
        double CanvasWidth,
        double CanvasHeight,
        double BackgroundOriginX,
        double BackgroundOriginY,
        WhiteboardViewportSnapshot Viewport,
        WhiteboardAppearance Appearance,
        WhiteboardExpansionRestrictions ExpansionRestrictions,
        IReadOnlyList<WhiteboardResource> Resources,
        bool InitialViewportPending,
        string Signature,
        int ContentRevision,
        PdfStudioState Studio,
        IReadOnlyDictionary<int, HandwritingCommentState[]>? RelatedComments = null);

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

    public EditorViewModel(IPdfDocumentService documentService, IPdfFileDialogService fileDialogService, IPdfThumbnailService thumbnailService, IPdfPageImageService pageImageService, IPdfTextSelectionService textSelectionService, IPdfOfflineOcrService offlineOcrService, IClipboardService clipboardService, IHandwritingPersistenceService handwritingPersistenceService, IPageOperationService? pageOperationService = null, IWhiteboardDocumentService? whiteboardDocumentService = null, IWhiteboardRecoveryService? whiteboardRecoveryService = null, IToolSettingsStore? toolSettingsStore = null)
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
        _toolSettingsStore = toolSettingsStore ?? new ToolSettingsStore();
        PenSettings = new PenInputSettingsViewModel(SaveToolSettings);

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
        CopyCommentTextCommand = new RelayCommand(parameter => CopyCommentText(parameter as CommentAnnotationViewModel));
        ToggleFullscreenCommand = new RelayCommand(ToggleFullscreen);
        ToggleFullscreenToolbarCommand = new RelayCommand(ToggleFullscreenToolbar, CanToggleFullscreenToolbar);
        ToggleRecognitionModeCommand = new RelayCommand(ToggleRecognitionMode, () => IsPdfDocument);
        ToggleThumbnailSidebarCommand = new RelayCommand(ToggleThumbnailSidebar);
        SetPageDisplayModeCommand = new RelayCommand(parameter => SetPageDisplayMode(parameter), _ => IsPdfDocument && HasDocument);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        OpenCommentSettingsCommand = new RelayCommand(_ => OpenCommentSettings());
        OpenPenSettingsCommand = new RelayCommand(_ => OpenPenSettings());
        OpenInlineCommentSettingsCommand = new RelayCommand(parameter => OpenInlineCommentSettings(parameter as CommentAnnotationViewModel));
        CloseInlineCommentSettingsCommand = new RelayCommand(_ => CloseInlineCommentSettings());
        ResetCommentSettingsCommand = new RelayCommand(_ => ResetCommentSettings());
        CloseSettingsCommand = new RelayCommand(CloseSettings);
        ToggleTipEraserCommand = new RelayCommand(() =>
        {
            if (!IsSettingsOpen || !IsTipToolSettings || IsPenSettingsOpen || !HasDocument) return;
            FinalizeActiveInkGesture("tip eraser");
            ToggleTipEraser();
        });
        ClosePenSettingsCommand = new RelayCommand(_ => ClosePenSettings());
        ResetPenButtonBindingsCommand = new RelayCommand(_ => PenSettings.ResetToDefaults());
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
        CancelCommentActionCommand = new RelayCommand(_ => CancelCommentAction());
         OpenCommentCommand = new RelayCommand(parameter => OpenComment(parameter as CommentAnnotationViewModel));
         CreateTextCommentCommand = new RelayCommand(_ => CreateTextComment());
         OpenLayerNameCommand = new RelayCommand(_ => BeginCreateLayer());
         CreateLayerCommand = new RelayCommand(_ => CreateLayer(LayerNameDraft));
         SetLayerCreationBackgroundColorCommand = new RelayCommand(parameter =>
         {
             if (parameter is string color && !string.IsNullOrWhiteSpace(color))
             {
                 LayerCreationBackgroundColor = color;
             }
         });
         SetLayerCreationPatternCommand = new RelayCommand(parameter =>
         {
             if (parameter is WhiteboardBackgroundPattern pattern)
             {
                 LayerCreationPattern = pattern;
             }
         });
         CloseCommentCommand = new RelayCommand(_ => CloseCommentEditor());
         RequestDeleteCommentCommand = new RelayCommand(parameter => RequestDeleteComment(parameter as CommentAnnotationViewModel));
         RequestDeleteLayerCommand = new RelayCommand(parameter => RequestDeleteLayer(parameter as DocumentLayerViewModel));
         ConfirmDeleteCommentCommand = new RelayCommand(_ => ConfirmDeleteComment());
         CancelDeleteCommentCommand = new RelayCommand(_ => CancelDeleteComment());
         ToggleLayerPanelCommand = new RelayCommand(_ => ToggleLayerPanel());
          CloseLayerPanelCommand = new RelayCommand(_ => CloseLayerPanel());
          OpenLayerCommand = new RelayCommand(parameter => OpenLayer(parameter as DocumentLayerViewModel));
          BeginRenameLayerCommand = new RelayCommand(parameter => BeginRenameLayer(parameter as DocumentLayerViewModel));
          CommitRenameLayerCommand = new RelayCommand(parameter => CommitRenameLayer(parameter as DocumentLayerViewModel));
          OpenMainDocumentCommand = new RelayCommand(_ => CloseLayerEditor());
         CloseLayerEditorCommand = new RelayCommand(_ => CloseLayerEditor());
         ToggleWhiteboardAppearancePickerCommand = new RelayCommand(_ => ToggleWhiteboardAppearancePicker(), _ => IsWhiteboardDocument);
        SetWhiteboardBackgroundColorCommand = new RelayCommand(SetWhiteboardBackgroundColor, _ => IsWhiteboardDocument);
        SetWhiteboardPatternCommand = new RelayCommand(SetWhiteboardPattern, _ => IsWhiteboardDocument);
        InsertImageCommand = new RelayCommand(_ => InsertImageFromFile());
        SaveCommentPresetCommand = new RelayCommand(_ => SaveCommentPreset());
        ApplyCommentPresetCommand = new RelayCommand(_ => ApplyCommentPreset());
        DeleteCommentPresetCommand = new RelayCommand(_ => DeleteCommentPreset());
        ExportDocumentCommand = new RelayCommand(ExportDocument, () => !IsExporting && !IsOcrBusy && !IsSaving);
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
        _loadingToolSettings = true;
        try
        {
            LoadToolSettings();
        }
        finally
        {
            _loadingToolSettings = false;
        }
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
                CloseInlineCommentSettings();
                RaisePropertyChanged(nameof(IsPdfDocument));
                RaisePropertyChanged(nameof(IsWhiteboardDocument));
                RaisePropertyChanged(nameof(IsThumbnailSidebarVisible));
                RaisePropertyChanged(nameof(EffectiveWhiteboardBackgroundColor));
                RaisePropertyChanged(nameof(IsWhiteboardDarkSurface));
                if (IsWhiteboardDocument)
                {
                    IsPageManagerOpen = false;
                    IsAddPageOpen = false;
                    IsWhiteMarginOpen = false;
                    IsRecognitionModeEnabled = false;
                    if (PageDisplayMode != PageDisplayMode.SinglePage)
                    {
                        // 白板只能单页；记住原 PDF 的显示模式，回到 PDF 文档时还原，
                        // 避免一次白板会话把之后的 PDF 永久留在单页。
                        _pdfPageDisplayModeBeforeWhiteboard = PageDisplayMode;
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
    public bool IsEmbeddedWhiteboardDocument => _isEmbeddedWhiteboardDocument;

    /// <summary>
    /// Whiteboard (layer) comments cannot be nested: while a child layer is open, new
    /// comments can only be plain text comments.
    /// </summary>
    public bool CanCreateCommentLayer => !_isEmbeddedWhiteboardDocument;
    public bool IsInitialWhiteboardViewportPending => _isInitialWhiteboardViewportPending;
    public double WhiteboardCanvasWidth => _whiteboardCanvasWidth;
    public double WhiteboardCanvasHeight => _whiteboardCanvasHeight;
    public double WhiteboardCenterX => _whiteboardOffsetX;
    public double WhiteboardCenterY => _whiteboardOffsetY;
    public double WhiteboardBackgroundOriginX => _whiteboardBackgroundOriginX;
    public double WhiteboardBackgroundOriginY => _whiteboardBackgroundOriginY;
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
                RaisePropertyChanged(nameof(EffectiveWhiteboardBackgroundColor));
                RaisePropertyChanged(nameof(IsWhiteboardDarkSurface));
            }
        }
    }
    public string WhiteboardBackgroundColor => WhiteboardAppearance.BackgroundColor;
    public WhiteboardBackgroundPattern WhiteboardPattern => WhiteboardAppearance.Pattern;

    /// <summary>
    /// ?װ???ʾ????????ɫ?°?/ǳɫ?????????ڣ???ʾ?㣬?????洢?? Appearance????
    /// ??ɫ/??ɫ???????????????л?ʱ?? RefreshThemeVisuals ?????ض???
    /// ???װ??ĵ????룻PDF ??????ע????Ƕ?װ屣???ĵ???ɫ??
    /// </summary>
    public string EffectiveWhiteboardBackgroundColor
    {
        get
        {
            var authored = ParseWhiteboardBackgroundColor();
            var mapped = IsColorInversionDocument
                ? ThemeDisplayColor.MapSurface(authored)
                : authored;
            return $"#{mapped.A:X2}{mapped.R:X2}{mapped.G:X2}{mapped.B:X2}";
        }
    }

    /// <summary>??ǰ?װ???ʾ?????Ƿ?Ϊ??ɫ????ɫ?????Ϻ?ɫ?ּ??ŷ??ס?</summary>
    public bool IsWhiteboardDarkSurface
        => IsColorInversionDocument &&
           ThemeDisplayColor.Luminance(ThemeDisplayColor.MapSurface(ParseWhiteboardBackgroundColor())) < 0.5;

    /// <summary>
    /// ?Ƿ??????ɫģʽ?ġ???ɫ??ת???????????ڡ???ɫ?ּ????ף?????ƷԼ??????ת
    /// ֻ?????ڰװ??ĵ???PDF ?ĵ?????????ע?????Ƕ?װ壩??Զ?????ĵ???ɫ????
    /// PDF ҳ?ǰ?ֽ???ּ????׻?ֱ?ӡ???ʧ??????Ƕ?װ??ڼ? DocumentKind ????Ϊ
    /// Whiteboard????˱?????ݸ??ĵ??????ж???
    /// </summary>
    private bool IsColorInversionDocument
        => _isEmbeddedWhiteboardDocument
            ? _embeddedWhiteboardSnapshot?.ParentDocumentKind == DocumentKind.Whiteboard
            : IsWhiteboardDocument;

    private Color ParseWhiteboardBackgroundColor()
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(WhiteboardAppearance.BackgroundColor);
        }
        catch (FormatException)
        {
            return Color.FromRgb(0xF9, 0xFA, 0xFC);
        }
    }

    /// <summary>?????л???ˢ??ȫ????????????ۣ??װ屳??????ע??ˢ??????ͼ??ȣ???</summary>
    public void RefreshThemeVisuals()
    {
        RaisePropertyChanged(nameof(EffectiveWhiteboardBackgroundColor));
        RaisePropertyChanged(nameof(IsWhiteboardDarkSurface));
        RaisePropertyChanged(nameof(PenToolIconBrush));
        RaisePropertyChanged(nameof(HighlighterToolIconBrush));
        RebuildToolbarEntries();

        foreach (var comments in _pageCommentAnnotations.Values)
        {
            foreach (var comment in comments)
            {
                comment.IsOnDarkDocumentSurface = IsWhiteboardDarkSurface;
                comment.RefreshThemeBrushes();
            }
        }
    }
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
                if (!value)
                {
                    // ?ĵ?????ʱ???????͹???״̬????д??ȿؼ????ĵ??????ڼ???ܽ???
                    // ?˰󶨻???Ĭ?? DP ֵ??????ǿ???????չ???ֵ???룬?ž?
                    // ????ʾ?Ĺ??ߡ??͡?ʵ????Ч?Ĺ??ߡ????ڲ?һ?¡?
                    RaisePropertyChanged(nameof(SelectedTool));
                    RaisePropertyChanged(nameof(InputTool));
                    RaisePropertyChanged(nameof(DisplayedTool));
                }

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
                RaisePropertyChanged(nameof(ShowWorkspacePlaceholder));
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
                RaisePropertyChanged(nameof(WorkspaceStatusTitle));
                RaisePropertyChanged(nameof(WorkspaceStatusDescription));
            }
        }
    }

    public bool IsInteractiveZooming
    {
        get => _isInteractiveZooming;
        private set => SetProperty(ref _isInteractiveZooming, value);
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
                RaisePropertyChanged(nameof(HasCurrentPageRenderError));
                RaisePropertyChanged(nameof(WorkspaceStatusTitle));
                RaisePropertyChanged(nameof(WorkspaceStatusDescription));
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

    public ThumbnailItem? CurrentPageThumbnail =>
        IsPdfDocument && CurrentPageNumber >= 1 && CurrentPageNumber <= Thumbnails.Count
            ? Thumbnails[CurrentPageNumber - 1]
            : null;

    public int CurrentPageNumber
    {
        get => _currentPageNumber;
        private set
        {
            if (SetProperty(ref _currentPageNumber, value))
            {
                if (IsPdfEditing) RequestEditBlocks();
                _textSelectionVersion++;
                if (HasActiveMark || _activeRange is { } selected && selected.PageNumber != value) ClearTextRange();
                RaisePropertyChanged(nameof(CurrentPageHasSelectableText));
                RaisePropertyChanged(nameof(CurrentPageThumbnail));
                CloseInlineCommentSettings();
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
                RaisePropertyChanged(nameof(PageZoomDisplay));
                RaisePageScalePropertiesChanged();
            }
        }
    }

    public double PageScale => PageFitScale * PageZoom;

    public string PageZoomDisplay => $"{Math.Round(PageZoom * 100):0}%";

    // WPF/MIL ??Ⱦ???갲ȫ???ޣ??豸????Լ ??2^15????ҳ??/ī???????ʾ?ߴ糬??
    // ?÷?Χ????Ⱦ???߻????鶪?????λ???????Ŵ?һ????ֵ????д??????ʧ/??λ???ĸ???
    private const double MaxRenderableDeviceExtent = 30000;
    private const double MaxPageScaleLimit = 30.0;

    /// <summary>
    /// ҳλͼ????Ⱦ?ֱ??ʣ???????ʱֻ????λͼ?????ȣ???ʾ????ʼ?հ? PageScale??
    /// </summary>
    private double GetPageRenderScale() => Math.Max(0.5, PageScale);

    /// <summary>??֤???ҳ????ʾ?ߴ??Դ?????Ⱦ??ȫ??Χ?ڵ? PageScale ???ޡ?</summary>
    private double MaxSafePageScale
    {
        get
        {
            var maxExtent = Math.Max(CurrentPageLayoutWidth, CurrentPageLayoutHeight);
            foreach (var layout in _pageLayoutMetrics.Values)
            {
                maxExtent = Math.Max(maxExtent, Math.Max(layout.LayoutWidth, layout.LayoutHeight));
            }

            if (maxExtent <= 1)
            {
                return MaxPageScaleLimit;
            }

            return Math.Clamp(MaxRenderableDeviceExtent / maxExtent, 4.0, MaxPageScaleLimit);
        }
    }

    public double CurrentPageLayoutWidth => _currentPageLayoutWidth;
    public double CurrentPageLayoutHeight => _currentPageLayoutHeight;

    // Listeners use both dimensions to fit a page. Publishing one axis first
    // can fit a new portrait page to the previous landscape height, and the
    // pending zoom anchor then prevents a correction on the second event.
    private void SetCurrentPageSize(double width, double height)
    {
        var widthChanged = !_currentPageLayoutWidth.Equals(width);
        var heightChanged = !_currentPageLayoutHeight.Equals(height);
        if (!widthChanged && !heightChanged) return;
        _currentPageLayoutWidth = width;
        _currentPageLayoutHeight = height;
        if (widthChanged) RaisePropertyChanged(nameof(CurrentPageLayoutWidth));
        if (heightChanged) RaisePropertyChanged(nameof(CurrentPageLayoutHeight));
        RaisePageDisplaySizePropertiesChanged();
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
                RaisePropertyChanged(nameof(CurrentPageHasSelectableText));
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
        get => _hasUnsavedChanges || HasDraftChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }
    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (_isSaving != value) _saveProgress = value ? new() : null;
            if (!SetProperty(ref _isSaving, value)) return;
            ExportDocumentCommand?.RaiseCanExecuteChanged();
            if (_versions?.Enabled == true) RaiseHistoryStateChanged();
        }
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

    private bool CanChangeHistory => !IsApplyingEdit && !IsVersionBusy && !IsPageOperationInProgress && _transformStart == null;
    public bool CanUndo => CanChangeHistory && (_editorUndoStack.Count > 0 ||
        _editorHistoryBaseline != null && _historyMutationTimer?.IsEnabled == true || HistoryVersion(true) != null);

    public bool CanRedo => CanChangeHistory && _historyMutationTimer?.IsEnabled != true &&
        (_editorRedoStack.Count > 0 || HistoryVersion(false) != null);

    public void BeginHistoryTransaction()
    {
        if (!HasDocument)
        {
            return;
        }

        if (_historyTransactionDepth == 0)
        {
            // Commit pending input before capturing the next complete gesture.
            FlushPendingHistoryMutation();
            _historyTransactionBefore = CaptureEditorHistorySnapshot();
            _historyTransactionChanged = false;
        }

        _historyTransactionDepth++;
    }

    public void EndHistoryTransaction(bool commitIfChanged = true) =>
        FinishHistoryTransaction(commitIfChanged, null);

    private void FinishHistoryTransaction(bool commitIfChanged, string? action)
    {
        if (_historyTransactionDepth <= 0)
        {
            return;
        }

        _historyTransactionDepth--;
        if (_historyTransactionDepth > 0)
        {
            return;
        }

        var before = _historyTransactionBefore;
        var changed = commitIfChanged && _historyTransactionChanged;
        _historyTransactionBefore = null;
        _historyTransactionChanged = false;
        if (changed && before is not null)
        {
            var after = CaptureEditorHistorySnapshot();
            if (before.RelatedComments != null)
                after = after with { RelatedComments = CaptureRelatedComments(before.RelatedComments.Keys) };
            CommitHistoryEntry(before, after, action);
        }
    }

    public bool Undo()
    {
        if (!CanChangeHistory) return false;
        FlushPendingHistoryMutation();
        if (_editorUndoStack.Count == 0)
        {
            return NavigateVersion(true);
        }

        var entry = _editorUndoStack.Pop();
        _editorRedoStack.Push(entry);
        if (entry.Draft is { } draft)
        {
            RestoreDraft(draft.Before);
            RaiseHistoryStateChanged();
            return true;
        }
        if (entry.Correction is { } correction)
        {
            RestoreCorrection(correction.Page,correction.Before);
            return true;
        }
        RestoreEditorHistorySnapshot(entry.Before);
        _editorHistoryBaseline = entry.Before;
        RaiseHistoryStateChanged();
        return true;
    }

    public bool Redo()
    {
        if (!CanChangeHistory) return false;
        FlushPendingHistoryMutation();
        if (_editorRedoStack.Count == 0)
        {
            return NavigateVersion(false);
        }

        var entry = _editorRedoStack.Pop();
        _editorUndoStack.Push(entry);
        if (entry.Draft is { } draft)
        {
            RestoreDraft(draft.After);
            RaiseHistoryStateChanged();
            return true;
        }
        if (entry.Correction is { } correction)
        {
            RestoreCorrection(correction.Page,correction.After);
            return true;
        }
        RestoreEditorHistorySnapshot(entry.After);
        _editorHistoryBaseline = entry.After;
        RaiseHistoryStateChanged();
        return true;
    }

    public void BeginInteractiveEdit()
    {
        if (HasDocument)
        {
            if (_interactiveEditDepth == 0)
            {
                _interactiveEditChanged = false;
                BeginHistoryTransaction();
            }

            _interactiveEditDepth++;
        }
    }

    public void EndInteractiveEdit()
    {
        if (_interactiveEditDepth <= 0)
        {
            return;
        }

        _interactiveEditDepth--;
        if (_interactiveEditDepth > 0 || !HasDocument)
        {
            return;
        }

        var changed = _interactiveEditChanged;
        _interactiveEditChanged = false;
        EndHistoryTransaction(changed);
        if (!changed)
        {
            return;
        }

        UpdateActiveLayerPreview();
        if (IsWhiteboardDocument && !_isEmbeddedWhiteboardDocument && !_isAdjustingWhiteboardWorld)
        {
            ScheduleWhiteboardRecoverySave();
        }

        CommandManager.InvalidateRequerySuggested();
    }

    private EditorHistorySnapshot CaptureEditorHistorySnapshot()
    {
        var pageNumber = Math.Max(1, CurrentPageNumber);
        var strokes = _pageInkStrokes.TryGetValue(pageNumber, out var pageStrokes)
            ? pageStrokes
            : new StrokeCollection();
        var previous = _editorHistoryBaseline;
        var ink = InkHistorySnapshot.Capture(strokes, previous?.PageNumber == pageNumber ? previous.Ink : null);
        var comments = (_pageCommentAnnotations.TryGetValue(pageNumber, out var pageComments)
                ? pageComments.AsEnumerable()
                : Enumerable.Empty<CommentAnnotationViewModel>())
            .Select(ToCommentState)
            .ToArray();
        var shapes = (_pageShapeAnnotations.TryGetValue(pageNumber, out var pageShapes)
                ? pageShapes.AsEnumerable()
                : Enumerable.Empty<ShapeAnnotationViewModel>())
            .Select(shape => new HandwritingShapeState(
                pageNumber,
                shape.BaseX,
                shape.BaseY,
                shape.BaseWidth,
                shape.BaseHeight,
                shape.StrokeColor,
                shape.FillColor,
                shape.StrokeThickness))
            .ToArray();
        var images = (_pageImageAnnotations.TryGetValue(pageNumber, out var pageImages)
                ? pageImages.AsEnumerable()
                : Enumerable.Empty<ImageAnnotationViewModel>())
            .Select(image => new HandwritingImageState(
                pageNumber,
                image.BaseX,
                image.BaseY,
                image.BaseWidth,
                image.BaseHeight,
                image.ImageId,
                image.Rotation,
                image.BorderColor,
                image.BorderThickness))
            .ToArray();
        var imageSources = (_pageImageAnnotations.TryGetValue(pageNumber, out pageImages)
                ? pageImages.AsEnumerable()
                : Enumerable.Empty<ImageAnnotationViewModel>())
            .GroupBy(image => image.ImageId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Image as ImageSource, StringComparer.Ordinal);
        var layers = DocumentLayers.Select(layer => layer.ToState()).ToArray();
        var layout = TryGetPageLayoutMetrics(pageNumber, out var layoutWidth, out var layoutHeight)
            ? (layoutWidth, layoutHeight)
            : (CurrentPageLayoutWidth, CurrentPageLayoutHeight);
        var viewport = new WhiteboardViewportSnapshot(
            _whiteboardZoom,
            _whiteboardOffsetX,
            _whiteboardOffsetY,
            _whiteboardViewportCoordinateSpaceVersion);
        var resources = Array.Empty<WhiteboardResource>();
        // 历史是否变化只看变更版本（MarkDocumentDirty 递增），不再对整页
        // base64 墨迹和全部标注做一次全量哈希——大图层下这本身就要几十毫秒。
        var signature = FormattableString.Invariant(
            $"{pageNumber}|{_documentChangeVersion}|{_whiteboardCanvasWidth:R}|{_whiteboardCanvasHeight:R}|{WhiteboardAppearance.BackgroundColor}|{WhiteboardAppearance.Pattern}|{_whiteboardBackgroundOriginX:R}|{_whiteboardBackgroundOriginY:R}|{_isInitialWhiteboardViewportPending}");

        return new EditorHistorySnapshot(
            pageNumber,
            ink,
            strokes.Count,
            layout.Item1,
            layout.Item2,
            comments,
            shapes,
            images,
            imageSources,
            layers,
            _whiteboardCanvasWidth,
            _whiteboardCanvasHeight,
            _whiteboardBackgroundOriginX,
            _whiteboardBackgroundOriginY,
            viewport,
            WhiteboardAppearance,
            _whiteboardExpansionRestrictions,
            resources,
            _isInitialWhiteboardViewportPending,
            signature,
            _contentRevision,
            _studio);
    }

    private void CommitHistoryEntry(EditorHistorySnapshot before, EditorHistorySnapshot after, string? action = null)
    {
        if (before.Signature == after.Signature)
        {
            _editorHistoryBaseline = after;
            return;
        }

        if (_viewing == null) _manualPoint = null;
        _editorUndoStack.Push(new EditorHistoryEntry(before, after, Action: action));
        _editorRedoStack.Clear();
        _editorHistoryBaseline = after;
        RaiseHistoryStateChanged();
    }

    private void RecordHistoryMutation()
    {
        var current = CaptureEditorHistorySnapshot();
        if (_editorHistoryBaseline is null)
        {
            _editorHistoryBaseline = current;
            RaiseHistoryStateChanged();
            return;
        }

        CommitHistoryEntry(_editorHistoryBaseline, current);
        // 即使签名相同（没有实际变化），也要刷新 CanUndo：它包含
        // “有待提交历史”的临时状态，计时器停下后需要回到真实值。
        RaiseHistoryStateChanged();
    }

    // Group consecutive pen events on the dispatcher. History reuses
    // unchanged stroke blocks and only encodes the affected runs.
    private void ScheduleHistoryMutation()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            RecordHistoryMutation();
            return;
        }

        if (_historyMutationTimer is null)
        {
            _historyMutationTimer = new System.Windows.Threading.DispatcherTimer(
                System.Windows.Threading.DispatcherPriority.Background,
                dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(HistoryMutationDelayMilliseconds),
            };
            _historyMutationTimer.Tick += (_, _) =>
            {
                // A background-priority timer still runs on the UI thread. Let the
                // next tick take the snapshot if another stroke is already in flight.
                if (Stylus.Captured is System.Windows.Controls.InkCanvas ||
                    Mouse.Captured is System.Windows.Controls.InkCanvas)
                {
                    return;
                }

                _historyMutationTimer!.Stop();
                if (_isRestoringHistory || _historyTransactionDepth > 0 || !HasDocument)
                {
                    return;
                }

                RecordHistoryMutation();
            };
        }

        // 连续书写期间不断重置计时器：只在停笔后做一次全页 ISF 快照，
        // 不再让每一笔的间隙都承担 O(笔迹总量) 的编码。
        _historyMutationTimer.Stop();
        _historyMutationTimer.Start();
    }

    /// <summary>撤销/重做/事务开始前，把合并中的历史变更同步拍完。</summary>
    private void FlushPendingHistoryMutation()
    {
        if (_historyMutationTimer is null || !_historyMutationTimer.IsEnabled)
        {
            return;
        }

        _historyMutationTimer.Stop();
        if (!_isRestoringHistory && _historyTransactionDepth == 0 && HasDocument)
        {
            RecordHistoryMutation();
        }
    }

    private void CancelPendingHistoryMutation()
    {
        _historyMutationTimer?.Stop();
    }

    private void ResetEditorHistory(bool enteringLayer = false)
    {
        if (!enteringLayer) _parentHistory = null;
        CancelPendingHistoryMutation();
        _editorUndoStack.Clear();
        _editorRedoStack.Clear();
        _draftStepCount = 0;
        _transformStart = null;
        _historyTransactionDepth = 0;
        _historyTransactionChanged = false;
        _historyTransactionBefore = null;
        _contentRevision = _documentChangeVersion;
        _savedContentRevision = HasDocument && !_isEmbeddedWhiteboardDocument && !_hasUnsavedChanges ? _contentRevision : null;
        _editorHistoryBaseline = HasDocument ? CaptureEditorHistorySnapshot() : null;
        RaiseHistoryStateChanged();
    }

    private void RefreshEditorHistoryBaseline()
    {
        if (!_isRestoringHistory && HasDocument && _historyTransactionDepth == 0)
        {
            CancelPendingHistoryMutation();
            _editorHistoryBaseline = CaptureEditorHistorySnapshot();
        }
    }

    private void RaiseHistoryStateChanged()
    {
        _openHistory = null;
        if (_seekingHistory) return;
        RaisePropertyChanged(nameof(CanUndo));
        RaisePropertyChanged(nameof(CanRedo));
        CommandManager.InvalidateRequerySuggested();
    }

    private void RestoreEditorHistorySnapshot(EditorHistorySnapshot snapshot)
    {
        if (!HasDocument)
        {
            return;
        }

        _isRestoringHistory = true;
        try
        {
            var pageNumber = Math.Max(1, snapshot.PageNumber);
            var pageChanged = CurrentPageNumber != pageNumber;
            var current = _editorHistoryBaseline;
            if (!ReferenceEquals(_studio,snapshot.Studio))
            {
                ClearTextRange();
                RestoreStudio(snapshot.Studio);
            }
            var restoreInk = pageChanged || current is null || !ReferenceEquals(current.Ink, snapshot.Ink);
            var restoreComments = pageChanged || current is null || !current.Comments.SequenceEqual(snapshot.Comments);
            var restoreShapes = pageChanged || current is null || !current.Shapes.SequenceEqual(snapshot.Shapes);
            var restoreImages = pageChanged || current is null || !current.Images.SequenceEqual(snapshot.Images);
            var restoreLayers = current is null || !current.Layers.SequenceEqual(snapshot.Layers);
            var restoreLayout = pageChanged || current is null ||
                                current.LayoutWidth != snapshot.LayoutWidth ||
                                current.LayoutHeight != snapshot.LayoutHeight;
            var restoreWhiteboardState = current is null ||
                                         current.CanvasWidth != snapshot.CanvasWidth ||
                                         current.CanvasHeight != snapshot.CanvasHeight ||
                                         current.BackgroundOriginX != snapshot.BackgroundOriginX ||
                                         current.BackgroundOriginY != snapshot.BackgroundOriginY ||
                                         current.ExpansionRestrictions != snapshot.ExpansionRestrictions ||
                                         current.InitialViewportPending != snapshot.InitialViewportPending ||
                                         current.Viewport != snapshot.Viewport ||
                                         current.Appearance != snapshot.Appearance ||
                                         !current.Resources.SequenceEqual(snapshot.Resources);
            if (pageChanged)
            {
                SelectPage(pageNumber);
            }
            else
            {
                CurrentPageNumber = pageNumber;
            }
            if (restoreInk)
            {
                RestoreStrokeCollection(pageNumber, snapshot.Ink.Decode());
            }

            if (snapshot.RelatedComments != null)
                foreach (var (page, values) in snapshot.RelatedComments)
                    RestoreComments(page, values);
            if (restoreComments) RestoreComments(pageNumber, snapshot.Comments);

            if (restoreShapes)
            {
                var shapes = GetOrCreatePageShapeAnnotations(pageNumber);
                shapes.Clear();
                foreach (var shapeState in snapshot.Shapes)
                {
                    shapes.Add(CreateShapeAnnotation(shapeState));
                }
                _pageShapeAnnotations[pageNumber] = shapes;
            }

            if (restoreImages)
            {
                var images = GetOrCreatePageImageAnnotations(pageNumber);
                images.Clear();
                foreach (var imageState in snapshot.Images)
                {
                    images.Add(CreateImageAnnotation(imageState, snapshot.ImageSources));
                }
                _pageImageAnnotations[pageNumber] = images;
                InvalidateTextIndex(pageNumber);
            }

            if (restoreLayout)
            {
                SetPageLayoutMetrics(pageNumber, snapshot.LayoutWidth, snapshot.LayoutHeight);
                SetCurrentPageSize(snapshot.LayoutWidth, snapshot.LayoutHeight);
            }
            CurrentPageInkStrokes = _pageInkStrokes[pageNumber];
            CurrentPageCommentAnnotations = _pageCommentAnnotations[pageNumber];
            CurrentPageShapeAnnotations = _pageShapeAnnotations[pageNumber];
            CurrentPageImageAnnotations = _pageImageAnnotations[pageNumber];
            if (restoreLayers)
            {
                RestoreDocumentLayers(snapshot.Layers);
            }

            if (restoreWhiteboardState)
            {
                _whiteboardCanvasWidth = snapshot.CanvasWidth;
                _whiteboardCanvasHeight = snapshot.CanvasHeight;
                _whiteboardBackgroundOriginX = snapshot.BackgroundOriginX;
                _whiteboardBackgroundOriginY = snapshot.BackgroundOriginY;
                _whiteboardExpansionRestrictions = snapshot.ExpansionRestrictions;
                _isInitialWhiteboardViewportPending = snapshot.InitialViewportPending;
                _whiteboardViewportCoordinateSpaceVersion = snapshot.Viewport.CoordinateSpaceVersion;
                WhiteboardAppearance = snapshot.Appearance;
                RestoreWhiteboardResources(snapshot.Resources);
                SetWhiteboardViewport(snapshot.Viewport.Zoom, snapshot.Viewport.OffsetX, snapshot.Viewport.OffsetY, markDirty: false);
                RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
                RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
                RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
                RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));
                RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
                RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
                RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
                RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
            }
            if (restoreComments || restoreShapes || restoreImages || restoreLayers)
            {
                ClearAnnotationSelections();
            }
            TrackCurrentPageStateForDirtyTracking();
            if (restoreComments || snapshot.RelatedComments != null)
            {
                RefreshCommentAnnotationDisplays();
            }
            if (restoreShapes)
            {
                RefreshShapeAnnotationDisplays();
            }
            if (restoreImages)
            {
                RefreshImageAnnotationDisplays();
            }
            ApplySelectedTextStateForCurrentPage();
            if (pageChanged)
            {
                UpdateThumbnailSelection();
            }
            if (IsContinuousPageMode && ContinuousPages.FirstOrDefault(item => item.PageNumber == pageNumber) is { } continuousPage)
            {
                continuousPage.LayoutWidth = snapshot.LayoutWidth;
                continuousPage.LayoutHeight = snapshot.LayoutHeight;
                continuousPage.DisplayScale = PageScale;
            }
            if (pageChanged)
            {
                StartCurrentPageRefresh(pageNumber);
            }
            RaiseWorkspaceStatePropertiesChanged();
            _documentChangeVersion++;
            ReviewContentChanged?.Invoke(this, EventArgs.Empty);
            _contentRevision = snapshot.ContentRevision;
            HasUnsavedChanges = _isEmbeddedWhiteboardDocument || _contentRevision != _savedContentRevision;
            SchedulePdfRecovery();
            if (!_seekingHistory) RefreshWhiteboardHistoryRecovery();
            _closePersistenceCompleted = false;
        }
        finally
        {
            _isRestoringHistory = false;
        }
    }

    private StrokeCollection RestoreStrokeCollection(int pageNumber, StrokeCollection restoredStrokes)
    {
        if (IsWhiteboardDocument)
        {
            restoredStrokes = new StrokeCollection(restoredStrokes.Select(WhiteboardStroke.Prepare));
        }
        if (!_pageInkStrokes.TryGetValue(pageNumber, out var currentStrokes))
        {
            _pageInkStrokes[pageNumber] = restoredStrokes;
            TrackInkCollection(restoredStrokes);
            return restoredStrokes;
        }

        using (HandwritingStrokeHistorySuppression.Begin(currentStrokes))
        {
            currentStrokes.Clear();
            foreach (var stroke in restoredStrokes)
            {
                currentStrokes.Add(stroke);
            }
        }

        return currentStrokes;
    }

    private Dictionary<int, HandwritingCommentState[]> CaptureRelatedComments(IEnumerable<int> pages) =>
        pages.ToDictionary(page => page, page => GetOrCreatePageCommentAnnotations(page).Select(ToCommentState).ToArray());

    private void RestoreComments(int page, IReadOnlyList<HandwritingCommentState> values)
    {
        var comments = GetOrCreatePageCommentAnnotations(page);
        foreach (var old in comments)
            if (_trackedComments.Remove(old)) old.PropertyChanged -= CommentAnnotation_PropertyChanged;
        comments.Clear();
        foreach (var state in values)
        {
            var comment = CreateCommentAnnotation(state);
            TrackCommentAnnotation(comment);
            comments.Add(comment);
        }
        if (ActiveComment?.PageNumber == page)
        {
            var id = ActiveComment.Id;
            ActiveComment = comments.FirstOrDefault(c => c.Id == id);
            if (ActiveComment == null) IsCommentEditorOpen = false;
        }
    }

    private CommentAnnotationViewModel CreateCommentAnnotation(HandwritingCommentState state)
    {
        var comment = new CommentAnnotationViewModel(
            state.PageNumber,
            state.X,
            state.Y,
            state.Text ?? string.Empty,
            state.Id,
            state.Kind,
            state.LayerId,
            state.MarkerColor,
            state.CardBorderColor,
            state.CardFillColor,
            state.TextColor,
            state.CardWidth,
            state.CardMinHeight,
            state.CardPadding,
            state.CardCornerRadius,
            state.FontSize,
            state.ShowHoverPreview,
            state.MarkerSize,
            state.MarkerCornerRadius,
            state.MarkerPadding,
            state.BoundaryRadius)
        {
            BorderColor = state.BorderColor ?? Color.FromRgb(229, 209, 139),
            FillColor = state.FillColor ?? Color.FromRgb(255, 253, 244),
            BorderThickness = state.BorderThickness > 0 ? state.BorderThickness : 3,
        };
        return comment;
    }

    private static ShapeAnnotationViewModel CreateShapeAnnotation(HandwritingShapeState state)
        => new(state.PageNumber, state.X, state.Y, state.Width, state.Height)
        {
            StrokeColor = state.StrokeColor ?? Color.FromRgb(201, 74, 74),
            FillColor = state.FillColor ?? Color.FromArgb(0x11, 0xC9, 0x4A, 0x4A),
            StrokeThickness = state.StrokeThickness > 0 ? state.StrokeThickness : 2,
        };

    private static ImageAnnotationViewModel CreateImageAnnotation(
        HandwritingImageState state,
        IReadOnlyDictionary<string, ImageSource?> imageSources)
    {
        var image = new ImageAnnotationViewModel(
            state.PageNumber,
            state.X,
            state.Y,
            state.Width,
            state.Height,
            state.ImageId)
        {
            Rotation = state.Rotation,
            BorderColor = state.BorderColor ?? Color.FromRgb(74, 144, 217),
            BorderThickness = state.BorderThickness > 0 ? state.BorderThickness : 2,
        };
        if (imageSources.TryGetValue(state.ImageId, out var source) && source is BitmapSource bitmap)
        {
            image.SetImageForDisplaySize(bitmap, state.Width * 1.0, state.Height * 1.0);
        }
        else if (source is not null)
        {
            image.Image = source;
        }
        return image;
    }

    private void RestoreDocumentLayers(IReadOnlyList<HandwritingLayerState> states)
    {
        var desired = states.ToDictionary(state => state.Id, StringComparer.Ordinal);
        for (var index = DocumentLayers.Count - 1; index >= 0; index--)
        {
            if (!desired.ContainsKey(DocumentLayers[index].Id))
            {
                DocumentLayers.RemoveAt(index);
            }
        }

        foreach (var state in states)
        {
            var layer = DocumentLayers.FirstOrDefault(item => item.Id == state.Id);
            if (layer is null)
            {
                layer = new DocumentLayerViewModel(state);
                DocumentLayers.Add(layer);
                TrackDocumentLayer(layer);
                continue;
            }

            var contentChanged = !Equals(layer.Content, state.Content);
            layer.Name = state.Name;
            layer.Content = state.Content;
            layer.ViewportZoom = state.ViewportZoom;
            layer.ViewportOffsetX = state.ViewportOffsetX;
            layer.ViewportOffsetY = state.ViewportOffsetY;
            layer.CurrentPageNumber = state.CurrentPageNumber;
            layer.CanvasWidth = state.CanvasWidth;
            layer.CanvasHeight = state.CanvasHeight;
            layer.Appearance = state.Appearance ?? WhiteboardAppearance.Default;
            layer.ExpansionRestrictions = state.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None;
            layer.Resources = state.Resources ?? Array.Empty<WhiteboardResource>();
            layer.SelectedRibbonTab = state.SelectedRibbonTab;
            layer.SelectedTool = state.SelectedTool;
            layer.BackgroundOriginX = state.BackgroundOriginX;
            layer.BackgroundOriginY = state.BackgroundOriginY;
            if (contentChanged)
            {
                layer.RefreshPreviewImage();
            }
        }
    }

    private Size GetCommentInteractionSize()
    {
        // Bubbles are document sized, so a new bubble spans DefaultMarkerSize document units
        // (page units for PDFs, world units for whiteboards).
        var markerSize = CommentAnnotationViewModel.DefaultMarkerSize * (IsWhiteboardDocument ? 1.0 : PageScale);
        return new Size(markerSize, markerSize);
    }

    private Rect GetCommentInteractionBounds(CommentAnnotationViewModel comment)
    {
        // Use the marker size the bubble is actually rendered with (annotations can carry
        // a custom size), so hit testing, lasso selection and dragging match the visual.
        var size = GetCommentInteractionSize(comment);
        if (IsWhiteboardDocument)
        {
            // The whiteboard bubble is anchored by its center in world coordinates and its
            // size is derived from the live zoom, so compute the box the same way.
            return new Rect(
                comment.BaseX - (size.Width / 2),
                comment.BaseY - (size.Height / 2),
                size.Width,
                size.Height);
        }

        return new Rect(comment.X, comment.Y, size.Width, size.Height);
    }

    private Size GetCommentInteractionSize(CommentAnnotationViewModel comment)
    {
        // The bubble is document sized: its box follows the page/whiteboard scale exactly like
        // its rendered size, so hit testing, lasso and dragging stay aligned with the visual.
        var scale = IsWhiteboardDocument ? 1.0 : PageScale;
        var markerSize = Math.Max(1, comment.MarkerSize) * scale;
        return new Size(markerSize, markerSize);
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

        _isRestoringHistory = true;
        try
        {
            ApplyEditableState(state);
        }
        finally
        {
            _isRestoringHistory = false;
        }
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
        if (IsPdfDocument && IsContinuousPageMode && _currentDocument is not null)
            InitializeContinuousPages(_currentDocument);
        TrackCurrentPageStateForDirtyTracking();
        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
        MarkDocumentDirty(recordHistory: false);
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
            // ע???Ƿ???ͼ?꣺??/???ֱ?ͳһ?? ??(sx??sy) ?ȱȸ?ͼ???С??ê???? pivot λ?ƣ?
            // ??Ƭ?ߴ?/?ֺŲ??????ֱ????ţ????????????/Ԥ????ơ?
            var markerFactor = Math.Sqrt(Math.Max(0.0001, scaleX) * Math.Max(0.0001, scaleY));
            comment.ResizeMarker(markerFactor, pivotPoint, interactionScale, basePageSize);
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
                // DisplayedTool ?? SelectedTool ??????ֵ??Ribbon ?? DataTrigger ?븡??
                // ????????????????֪ͨ?ͻ?ͣ?ھ?ֵ????????Ϊ??ʵ??????ѡȡ?????Ը???????
                RaisePropertyChanged(nameof(DisplayedTool));
                RaisePropertyChanged(nameof(CanPanPageWithTouch));
                UpdateToolbarSelection();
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

    public bool IsThumbnailSidebarVisible => IsPdfDocument && _sidebar == Sidebar.Pages;
    public bool IsLayerPanelOpen => _sidebar == Sidebar.Layers;

    private void ShowSidebar(Sidebar sidebar)
    {
        if (_sidebar == sidebar)
        {
            return;
        }

        _sidebar = sidebar;
        RaisePropertyChanged(nameof(IsThumbnailSidebarVisible));
        RaisePropertyChanged(nameof(IsLayerPanelOpen));
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (SetProperty(ref _isSettingsOpen, value) && !value)
            {
                SettingsInputAnchorPoint = null;
                IsTipToolSettings = false;
            }
        }
    }

    public Point? SettingsInputAnchorPoint
    {
        get => _settingsInputAnchorPoint;
        private set
        {
            if (SetProperty(ref _settingsInputAnchorPoint, value))
            {
                RaisePropertyChanged(nameof(HasSettingsInputAnchor));
            }
        }
    }

    public bool HasSettingsInputAnchor => SettingsInputAnchorPoint is not null;

    public void SetSettingsInputAnchor(Point? point) => SettingsInputAnchorPoint = point;

    private bool _isTipToolSettings;
    public bool IsTipToolSettings
    {
        get => _isTipToolSettings;
        private set => SetProperty(ref _isTipToolSettings, value);
    }

    public void OpenTipToolSettings(Point? screenPosition)
    {
        SetSettingsInputAnchor(screenPosition);
        OpenToolPanel(quick: true);
    }

    public bool IsCommentSettingsOpen
    {
        get => _isCommentSettingsOpen;
        private set => SetProperty(ref _isCommentSettingsOpen, value);
    }

    /// <summary>????λ?ʰ??????á?????Ƿ?򿪡?</summary>
    public bool IsPenSettingsOpen
    {
        get => _isPenSettingsOpen;
        private set => SetProperty(ref _isPenSettingsOpen, value);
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

    public bool IsInlineCommentSettingsOpen
    {
        get => _isInlineCommentSettingsOpen;
        private set => SetProperty(ref _isInlineCommentSettingsOpen, value);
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

    public string LayerCreationBackgroundColor
    {
        get => _layerCreationBackgroundColor;
        set => SetProperty(ref _layerCreationBackgroundColor, value);
    }

    public WhiteboardBackgroundPattern LayerCreationPattern
    {
        get => _layerCreationPattern;
        set => SetProperty(ref _layerCreationPattern, value);
    }

    public double LayerCreationCanvasWidth
    {
        get => _layerCreationCanvasWidth;
        set => SetProperty(ref _layerCreationCanvasWidth, Math.Clamp(value, WhiteboardDocument.MinimumCanvasWidth, 2_880));
    }

    public double LayerCreationCanvasHeight
    {
        get => _layerCreationCanvasHeight;
        set => SetProperty(ref _layerCreationCanvasHeight, Math.Clamp(value, WhiteboardDocument.MinimumCanvasHeight, 2_880));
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

    /// <summary>??????õ?ͨ????λ??????㣨?ʰ???ʶ???붯??ӳ?䣩??</summary>
    public PenInputSettingsViewModel PenSettings { get; }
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
    public RelayCommand CopyCommentTextCommand { get; }
    public RelayCommand ToggleFullscreenCommand { get; }
    public RelayCommand ToggleFullscreenToolbarCommand { get; }
    public RelayCommand ToggleRecognitionModeCommand { get; }
    public RelayCommand ToggleThumbnailSidebarCommand { get; }
    public RelayCommand SetPageDisplayModeCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand OpenCommentSettingsCommand { get; }
    public RelayCommand OpenPenSettingsCommand { get; }
    public RelayCommand OpenInlineCommentSettingsCommand { get; }
    public RelayCommand CloseInlineCommentSettingsCommand { get; }
    public RelayCommand ResetCommentSettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }
    public RelayCommand ToggleTipEraserCommand { get; }
    public RelayCommand ClosePenSettingsCommand { get; }
    public RelayCommand ResetPenButtonBindingsCommand { get; }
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
    public RelayCommand CancelCommentActionCommand { get; }
    public RelayCommand OpenCommentCommand { get; }
    public RelayCommand CreateTextCommentCommand { get; }
    public RelayCommand OpenLayerNameCommand { get; }
    public RelayCommand CreateLayerCommand { get; }
    public RelayCommand SetLayerCreationBackgroundColorCommand { get; }
    public RelayCommand SetLayerCreationPatternCommand { get; }
    public RelayCommand CloseCommentCommand { get; }
    public RelayCommand RequestDeleteCommentCommand { get; }
    public RelayCommand RequestDeleteLayerCommand { get; }
    public RelayCommand ConfirmDeleteCommentCommand { get; }
    public RelayCommand CancelDeleteCommentCommand { get; }
    public RelayCommand ToggleLayerPanelCommand { get; }
    public RelayCommand CloseLayerPanelCommand { get; }
    public RelayCommand OpenLayerCommand { get; }
    public RelayCommand BeginRenameLayerCommand { get; }
    public RelayCommand CommitRenameLayerCommand { get; }
    public RelayCommand OpenMainDocumentCommand { get; }
    public RelayCommand CloseLayerEditorCommand { get; }
    public RelayCommand ToggleWhiteboardAppearancePickerCommand { get; }
    public RelayCommand SetWhiteboardBackgroundColorCommand { get; }
    public RelayCommand SetWhiteboardPatternCommand { get; }
    public RelayCommand InsertImageCommand { get; }
    public RelayCommand SaveCommentPresetCommand { get; }
    public RelayCommand ApplyCommentPresetCommand { get; }
    public RelayCommand DeleteCommentPresetCommand { get; }
    public RelayCommand ExportDocumentCommand { get; }
    public RelayCommand RotateSelectedImagesCommand { get; }
    public AsyncRelayCommand DeleteCurrentPageCommand { get; }
    public ICommand? GoHomeCommand { get; set; }
    public Func<WhiteboardViewportSnapshot?>? WhiteboardViewportSnapshotProvider { get; set; }

    /// <summary>
    /// ????/?ָ?/?ر?ǰͬ???ύ??ǰ???ڽ??еġ?ͣ?ٳ??Ρ???λ?ʻỰ??
    /// ?ύ???? StrokeCollection.CollectionChanged ?߼?????״̬??ͳһ??ʷ??¼??
    /// ???ﲻ?ظ? MarkDocumentDirty??????һ????ʻ??????????ʷ?
    /// </summary>
    public Func<bool>? ActiveInkCommitProvider { get; set; }

    /// <summary>
    /// ??ǰָ???ڡ???ʾ????ϵ?????λ???ṩ?ߣ??ɹ?????ע?ᡣ
    /// ճ??ͼƬʱ????ΪĿ????㣨???ָ?봦???????? null ʱ????ҳ????С?
    /// </summary>
    public Func<Point?>? PointerPositionProvider { get; set; }

    /// <summary>??ǰѡ?бʼ??? ISF ?????ṩ?ߣ??ɹ?????/??д??ע?ᣩ??</summary>
    public Func<byte[]?>? SelectedInkSnapshotProvider { get; set; }

    /// <summary>ճ???ʼ????յ?ָ????ʾ???꣨null=ԭλ????ִ??????</summary>
    public Func<byte[], Point?, bool>? PasteInkProvider { get; set; }

    private void FinalizeActiveInkGesture(string reason)
    {
        try
        {
            var committed = ActiveInkCommitProvider?.Invoke() == true;
            if (committed)
            {
                DebugLog.Write($"Active ink gesture finalized before {reason}.");
            }
        }
        catch (Exception exception)
        {
            // ??βʧ?ܲ?????ϱ??棻ԭ?ʼ??Ի??????ύ????Ϊ׼??
            DebugLog.WriteException($"Active ink finalization failed before {reason}", exception);
        }
    }

    // Space uses the regular selection tool. Only the preference saved between
    // sessions differs, so a quick switch does not replace the user's drawing tool.
    private EditorToolKind PersistentTool => _selectionFromSpace ? _toolBeforeSelection : SelectedTool;

    public void ToggleSelectionTool()
    {
        if (IsPdfEditing) { FinishEditing(); return; }
        _selectionFromSpace = SelectedTool != EditorToolKind.Select;
        ApplyTool(_selectionFromSpace ? EditorToolKind.Select : _toolBeforeSelection);
    }

    internal void ToggleTipEraser()
    {
        CloseSettings();
        SelectTool(SelectedTool == EditorToolKind.Eraser ? _toolBeforeEraser : EditorToolKind.Eraser);
    }

    public void SelectTool(EditorToolKind tool)
    {
        if (IsPdfEditing) { FinishEditing(); if (IsPdfEditing) return; }
        // ?????л???ϣ???Ԥ???л????硰???κ??????????????ɴ˶?λ??????Դ??
        // The remote trace already records tool transitions. Avoid walking
        // the stack and synchronously appending to disk on the input thread.
        if (!RemotePenMode.Enabled) DebugLog.Write($"[Tool] SelectTool → {tool}; {CaptureCallerStack()}");
        if (tool is EditorToolKind.Pen or EditorToolKind.Highlighter)
        {
            _lastDrawingTool = tool;
        }
        _selectionFromSpace = false;
        ApplyTool(tool);
        SaveToolSettings(queueWrite: RemotePenMode.Enabled);
    }

    private void ApplyTool(EditorToolKind tool)
    {
        _toolChoiceVersion++;
        // Record toolbar, V and Space transitions once per tab. Reselecting
        // Select must not replace the return tool with Select itself.
        if (tool == EditorToolKind.Select && SelectedTool != EditorToolKind.Select)
        {
            _toolBeforeSelection = SelectedTool;
        }

        if (tool != EditorToolKind.Select && ShowTextBar) ClearTextRange();
        if (tool != EditorToolKind.Select && IsChoosingOcrArea) CancelRecognition();
        if (tool == EditorToolKind.Eraser && SelectedTool != EditorToolKind.Eraser)
            _toolBeforeEraser = SelectedTool;
        SelectedTool = tool;
        ActiveToolSettings = ResolveToolSettings(tool);
        ApplyCurrentToolSettingsToWorkspace();
    }

    public void BeginTemporaryEraser()
        => IsTemporaryEraserActive = true;

    public void EndTemporaryEraser()
        => IsTemporaryEraserActive = false;

    public void BeginTemporarySelection()
    {
        DebugLog.Write($"[Tool] BeginTemporarySelection; {CaptureCallerStack()}");
        IsTemporarySelectionActive = true;
    }

    public void EndTemporarySelection()
    {
        DebugLog.Write("[Tool] EndTemporarySelection");
        IsTemporarySelectionActive = false;
    }

    public void BeginTemporaryLasso()
    {
        // ??ʱ??????????ϣ?????????·?????ɷ?/?м?/??ݼ????????ڴ????µ???????
        DebugLog.Write($"[Tool] BeginTemporaryLasso; {CaptureCallerStack()}");
        IsTemporaryLassoActive = true;
    }

    public void EndTemporaryLasso()
    {
        DebugLog.Write("[Tool] EndTemporaryLasso");
        IsTemporaryLassoActive = false;
    }

    /// <summary>?????л?????ã?ȡ??????֡?ġ?????.??????????????</summary>
    private static string CaptureCallerStack()
    {
        try
        {
            var frames = new System.Diagnostics.StackTrace(1, false).GetFrames();
            if (frames is null || frames.Length == 0)
            {
                return "<unknown>";
            }

            var names = new List<string>(6);
            foreach (var frame in frames)
            {
                var method = frame.GetMethod();
                if (method is null)
                {
                    continue;
                }

                names.Add($"{method.DeclaringType?.Name ?? "?"}.{method.Name}");
                if (names.Count >= 6)
                {
                    break;
                }
            }

            return string.Join(" <- ", names);
        }
        catch (Exception)
        {
            return "<unavailable>";
        }
    }

    public async Task SelectTextOnPageAsync(int pageNumber, Rect selectionBounds, Size displaySize)
    {
        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            return;
        }

        var document = _currentDocument;
        if (_textSelectionService is PdfTextSelectionService)
        {
            await SelectTextRectangleAsync(pageNumber,selectionBounds,displaySize);
            return;
        }
        var request = ++_textSelectionVersion;
        var result = await _textSelectionService.SelectTextAsync(document, pageNumber, selectionBounds, displaySize).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            if (request != _textSelectionVersion || !ReferenceEquals(document, _currentDocument)) return;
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

    public async Task<bool> HasTextAtOnPageAsync(int pageNumber, Rect probeBounds, Size displaySize, CancellationToken cancellationToken = default)
    {
        if (_currentDocument is null || pageNumber < 1 || pageNumber > _currentDocument.PageCount)
        {
            return false;
        }

        return await ProbePageAsync(pageNumber,probeBounds,displaySize,cancellationToken);
    }

    public void SetPageDisplayMode(PageDisplayMode mode)
    {
        if (!IsPdfDocument || !HasDocument)
        {
            return;
        }

        if (IsPdfEditing && mode != PageDisplayMode.SinglePage) { FinishEditing(); if (IsPdfEditing) return; }
        if (PageDisplayMode == mode)
        {
            return;
        }

        CloseInlineCommentSettings();
        PageDisplayMode = mode;
        RaisePropertyChanged(nameof(IsSinglePageMode));
        RaisePropertyChanged(nameof(IsContinuousPageMode));

        if (mode == PageDisplayMode.Continuous)
        {
            InitializeContinuousPages(_currentDocument!);
        }
        else
        {
            CancelContinuousScaleRefreshDebounce();
            CancelContinuousPagesRefresh();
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

    public bool IsCommentHoverPreviewEnabled
        => ResolveToolSettings(EditorToolKind.Comment).CommentShowHoverPreview;

    public void SelectRibbonTab(EditorRibbonTab tab) => SelectedRibbonTab = tab;

    public bool IsSinglePageMode => PageDisplayMode == PageDisplayMode.SinglePage;
    public bool IsContinuousPageMode => PageDisplayMode == PageDisplayMode.Continuous;

    public void OpenCommentSettings()
    {
        CloseInlineCommentSettings();
        ActiveToolSettings = ResolveToolSettings(EditorToolKind.Comment);
        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsDeleteConfirmationOpen = false;
        IsSettingsOpen = false;
        IsPenSettingsOpen = false;
        IsCommentSettingsOpen = true;
        SelectedRibbonTab = EditorRibbonTab.Comment;
    }

    public void OpenInlineCommentSettings(CommentAnnotationViewModel? comment)
    {
        if (comment is null ||
            !_pageCommentAnnotations.TryGetValue(comment.PageNumber, out var comments) ||
            !comments.Contains(comment))
        {
            DebugLog.Write(
                $"[CommentPopup] inline settings rejected: id={comment?.Id ?? "null"}; page={comment?.PageNumber.ToString() ?? "-"}; " +
                $"knownPages=[{string.Join(",", _pageCommentAnnotations.Keys)}]; " +
                $"contains={(comment is not null && _pageCommentAnnotations.TryGetValue(comment.PageNumber, out var pageComments) && pageComments.Contains(comment))}");
            return;
        }

        DebugLog.Write(
            $"[CommentPopup] inline settings requested: id={comment.Id}; page={comment.PageNumber}; kind={comment.Kind}; " +
            $"whiteboard={IsWhiteboardDocument}; embedded={_isEmbeddedWhiteboardDocument}; displayMode={PageDisplayMode}; " +
            $"currentPage={CurrentPageNumber}; markerSize={comment.MarkerSize}");

        CloseInlineCommentSettings();
        ActiveComment = comment;
        ActiveToolSettings = ResolveToolSettings(EditorToolKind.Comment);
        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsDeleteConfirmationOpen = false;
        IsCommentSettingsOpen = false;
        IsSettingsOpen = false;
        IsInlineCommentSettingsOpen = true;
        BeginHistoryTransaction();
        _inlineCommentHistoryActive = true;
    }

    public void CloseInlineCommentSettings()
    {
        IsInlineCommentSettingsOpen = false;
        if (_inlineCommentHistoryActive)
        {
            _inlineCommentHistoryActive = false;
            EndHistoryTransaction();
        }

        if (!IsCommentEditorOpen)
        {
            ActiveComment = null;
        }
    }

    public void ResetCommentSettings()
    {
        var settings = ResolveToolSettings(EditorToolKind.Comment);
        settings.ResetCommentSettings();
        ApplyCommentSettingsToWorkspace();
        SaveToolSettings();
    }

    public CommentAnnotationViewModel? AddCommentAnnotation(Point displayPosition, string text = "")
    {
        if (CurrentPageNumber <= 0)
        {
            return null;
        }

        var pageWidth = IsWhiteboardDocument ? WhiteboardCanvasWidth : CurrentPageDisplayWidth;
        var pageHeight = IsWhiteboardDocument ? WhiteboardCanvasHeight : CurrentPageDisplayHeight;
        if (pageWidth <= 0 || pageHeight <= 0)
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

        var interactionScale = IsWhiteboardDocument ? 1.0 : PageScale;
        // Bubbles are anchored by their center and drawn at a constant screen size, so
        // clamp the anchor itself instead of shifting it by the marker half size.
        var clampedX = ClampCommentAnchor(displayPosition.X, commentSize.Width, pageWidth);
        var clampedY = ClampCommentAnchor(displayPosition.Y, commentSize.Height, pageHeight);
        var comment = CommentAnnotationViewModel.Create(CurrentPageNumber, new Point(clampedX, clampedY), interactionScale, text);
        comment.ApplySettings(ResolveToolSettings(EditorToolKind.Comment));

        var comments = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        BeginHistoryTransaction();
        try
        {
            comments.Add(comment);
            CurrentPageCommentAnnotations = comments;
            TrackCommentAnnotation(comment);
            MarkDocumentDirty();
        }
        finally { EndHistoryTransaction(); }
        RefreshCommentAnnotationDisplays();
        ResetLayerCreationDefaults();
        PendingComment = comment;
        IsCommentActionOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));

        return comment;
    }

    private bool IsPointWithinCommentForbiddenZone(CommentAnnotationViewModel comment, Point point)
    {
        var bounds = GetCommentInteractionBounds(comment);
        // ???ð뾶???ĵ????????㣺ÿ??ע??ʹ???Լ??? BoundaryRadius???????ݻ???Ĭ?? 22????
        var margin = comment.BoundaryRadius * (IsWhiteboardDocument ? 1.0 : PageScale);
        bounds.Inflate(margin, margin);
        return bounds.Contains(point);
    }

    private static double ClampCommentAnchor(double value, double markerSize, double pageSize)
    {
        var half = Math.Max(0, markerSize) / 2;
        return pageSize <= 0 ? value : Math.Clamp(value, half, Math.Max(half, pageSize - half));
    }

    public void OpenComment(CommentAnnotationViewModel? comment)
    {
        if (comment is null)
        {
            return;
        }

        CloseInlineCommentSettings();
        ActiveComment = comment;
        IsCommentActionOpen = false;
        IsCommentSettingsOpen = false;
        IsSettingsOpen = false;
        IsDeleteConfirmationOpen = false;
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
        if (PendingComment is null || !CanCreateCommentLayer)
        {
            return;
        }

        ResetLayerCreationDefaults();
        IsCommentActionOpen = false;
        IsLayerNameOpen = true;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CreateLayer(string? name)
    {
        if (PendingComment is null || !CanCreateCommentLayer)
        {
            return;
        }

        var pendingComment = PendingComment;
        if (_isEmbeddedWhiteboardDocument && ActiveLayer is not null)
        {
            RemoveCommentFromCurrentLayer(pendingComment);
            CommitEmbeddedLayer();
        }

        var normalizedName = string.IsNullOrWhiteSpace(name) ? "未命名图层" : name.Trim();
        var layerId = Guid.NewGuid().ToString("N");
        var canvasWidth = LayerCreationCanvasWidth;
        var canvasHeight = LayerCreationCanvasHeight;
        var content = new HandwritingDocumentState(
            $"{DocumentPath}#layer:{layerId}",
            new[]
            {
                new HandwritingPageState(
                    1,
                    Array.Empty<HandwritingStroke>(),
                    canvasWidth,
                    canvasHeight),
            });
        var layer = new DocumentLayerViewModel(new HandwritingLayerState(
            layerId,
            normalizedName,
            content,
            CanvasWidth: canvasWidth,
            CanvasHeight: canvasHeight,
            Appearance: new WhiteboardAppearance(LayerCreationBackgroundColor, LayerCreationPattern)));
        BeginHistoryTransaction();
        try
        {
            // The temporary marker and the selected child layer are one
            // creation. Undo should never leave a placeholder bubble behind.
            if (_historyTransactionDepth == 1 && TakeMarkerStart(pendingComment) is { } start)
                _historyTransactionBefore = start;
            DocumentLayers.Add(layer);
            TrackDocumentLayer(layer);

            pendingComment.Kind = CommentAnnotationKind.Layer;
            pendingComment.LayerId = layerId;
            pendingComment.Text = normalizedName;
            if (_isEmbeddedWhiteboardDocument)
            {
                AddCommentToEmbeddedParent(pendingComment);
            }

            ActiveComment = pendingComment;
            PendingComment = null;
            LayerNameDraft = string.Empty;
            foreach (var item in DocumentLayers)
            {
                item.IsActive = ReferenceEquals(item, layer);
            }
            ActiveLayer = layer;
            IsLayerNameOpen = false;
            MarkDocumentDirty();
        }
        finally { EndHistoryTransaction(); }
        EnterEmbeddedWhiteboard(layer);
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void CompleteLayerEditing(string layerId, HandwritingDocumentState content, ImageSource? previewImage = null)
    {
        var layer = DocumentLayers.FirstOrDefault(item => item.Id == layerId);
        if (layer is null)
        {
            return;
        }

        layer.Content = content with { SourcePath = $"{DocumentPath}#layer:{layer.Id}" };
        layer.PreviewImage = previewImage ?? DocumentLayerViewModel.CreatePreviewImageForContent(content);
        layer.IsActive = false;
        ActiveLayer = null;
        IsLayerEditorOpen = false;
        MarkDocumentDirty();
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void OpenLayer(DocumentLayerViewModel? layer)
    {
        if (layer != null && IsPdfEditing)
        {
            FinishEditing();
            if (IsPdfEditing) return;
        }
        if (layer is null)
        {
            return;
        }

        if (_isEmbeddedWhiteboardDocument)
        {
            CommitEmbeddedLayer();
        }

        foreach (var item in DocumentLayers)
        {
            item.IsActive = ReferenceEquals(item, layer);
        }

        ActiveLayer = layer;
        EnterEmbeddedWhiteboard(layer);
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void BeginRenameLayer(DocumentLayerViewModel? layer)
    {
        if (layer is null || !DocumentLayers.Contains(layer))
        {
            return;
        }

        foreach (var item in DocumentLayers)
        {
            item.IsRenaming = ReferenceEquals(item, layer);
        }
    }

    public void CommitRenameLayer(DocumentLayerViewModel? layer)
    {
        if (layer is null || !DocumentLayers.Contains(layer))
        {
            return;
        }

        var normalizedName = string.IsNullOrWhiteSpace(layer.Name)
            ? "未命名图层"
            : layer.Name.Trim();
        layer.Name = normalizedName;
        layer.IsRenaming = false;
        MarkDocumentDirty();
    }

    public void CloseLayerEditor()
    {
        if (_isEmbeddedWhiteboardDocument)
        {
            ExitEmbeddedWhiteboard();
            return;
        }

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

    private void EnterEmbeddedWhiteboard(DocumentLayerViewModel layer)
    {
        if (!HasDocument || (IsPdfDocument && _currentDocument is null))
        {
            return;
        }

        SuspendParentHistory();
        ShowSidebar(Sidebar.Layers);
        if (!_isEmbeddedWhiteboardDocument)
        {
            _embeddedWhiteboardSnapshot = new EmbeddedWhiteboardSnapshot(
                BuildHandwritingDocumentState(),
                CurrentPageNumber,
                PageDisplayMode,
                SelectedRibbonTab,
                PersistentTool,
                IsRecognitionModeEnabled,
                DocumentKind,
                _whiteboardCanvasWidth,
                _whiteboardCanvasHeight,
                new WhiteboardViewportSnapshot(
                    WhiteboardZoom,
                    WhiteboardCenterX,
                    WhiteboardCenterY,
                    _whiteboardViewportCoordinateSpaceVersion),
                WhiteboardAppearance,
                _whiteboardExpansionRestrictions,
                IsWhiteboardDocument ? CollectWhiteboardResources() : Array.Empty<WhiteboardResource>(),
                _whiteboardBackgroundOriginX,
                _whiteboardBackgroundOriginY,
                _isInitialWhiteboardViewportPending);
        }

        _isEmbeddedWhiteboardDocument = true;
        RaisePropertyChanged(nameof(IsEmbeddedWhiteboardDocument));
        RaisePropertyChanged(nameof(CanCreateCommentLayer));
        DocumentKind = DocumentKind.Whiteboard;
        IsLayerEditorOpen = false;
        IsCommentActionOpen = false;
        IsCommentEditorOpen = false;
        IsLayerNameOpen = false;
        IsRecognitionModeEnabled = false;

        RestoreWhiteboardResources(layer.Resources);
        ApplyEditableState(layer.Content, replaceLayers: false);
        _whiteboardCanvasWidth = Math.Max(WhiteboardDocument.MinimumCanvasWidth, layer.CanvasWidth);
        _whiteboardCanvasHeight = Math.Max(WhiteboardDocument.MinimumCanvasHeight, layer.CanvasHeight);
        _whiteboardAppearance = layer.Appearance ?? WhiteboardAppearance.Default;
        _whiteboardExpansionRestrictions = layer.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None;
        _whiteboardBackgroundOriginX = layer.BackgroundOriginX;
        _whiteboardBackgroundOriginY = layer.BackgroundOriginY;
        _whiteboardZoom = Math.Clamp(layer.ViewportZoom, 0.1, 8.0);
        _whiteboardOffsetX = layer.ViewportOffsetX > 0 ? layer.ViewportOffsetX : _whiteboardCanvasWidth / 2;
        _whiteboardOffsetY = layer.ViewportOffsetY > 0 ? layer.ViewportOffsetY : _whiteboardCanvasHeight / 2;
        _whiteboardViewportCoordinateSpaceVersion = WhiteboardViewportSnapshot.CurrentCoordinateSpaceVersion;
        _isInitialWhiteboardViewportPending = false;
        TotalPages = Math.Max(1, layer.Content.Pages.Count == 0 ? 1 : layer.Content.Pages.Max(page => page.PageNumber));
        CurrentPageNumber = Math.Clamp(layer.CurrentPageNumber, 1, TotalPages);
        SetCurrentPageSize(_whiteboardCanvasWidth, _whiteboardCanvasHeight);
        SetPageLayoutMetrics(CurrentPageNumber, _whiteboardCanvasWidth, _whiteboardCanvasHeight);
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
        SelectedRibbonTab = layer.SelectedRibbonTab;
        SelectTool(layer.SelectedTool);
        RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
        RaisePropertyChanged(nameof(WhiteboardAppearance));
        RaisePropertyChanged(nameof(WhiteboardBackgroundColor));
        RaisePropertyChanged(nameof(WhiteboardPattern));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));
        RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
        RaisePropertyChanged(nameof(IsInitialWhiteboardViewportPending));
        RaisePropertyChanged(nameof(WhiteboardZoom));
        RaisePropertyChanged(nameof(WhiteboardInverseZoom));
        RaisePropertyChanged(nameof(WhiteboardZoomDisplay));
        RaisePropertyChanged(nameof(WhiteboardCenterX));
        RaisePropertyChanged(nameof(WhiteboardCenterY));
        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
        RaisePropertyChanged(nameof(EffectiveWhiteboardBackgroundColor));
        RaisePropertyChanged(nameof(IsWhiteboardDarkSurface));
        TrackCurrentPageStateForDirtyTracking();
        ResetEditorHistory(enteringLayer: true);
        RaiseWorkspaceStatePropertiesChanged();
    }

    private void RemoveCommentFromCurrentLayer(CommentAnnotationViewModel comment)
    {
        if (_pageCommentAnnotations.TryGetValue(comment.PageNumber, out var comments))
        {
            comments.Remove(comment);
        }
    }

    private void AddCommentToEmbeddedParent(CommentAnnotationViewModel comment)
    {
        if (_embeddedWhiteboardSnapshot is not { } snapshot)
        {
            return;
        }

        var comments = (snapshot.Content.Comments ?? Array.Empty<HandwritingCommentState>())
            .Where(item => !string.Equals(item.Id, comment.Id, StringComparison.Ordinal))
            .Append(ToCommentState(comment))
            .ToArray();
        _embeddedWhiteboardSnapshot = snapshot with
        {
            Content = snapshot.Content with { Comments = comments },
        };
    }

    private void CommitEmbeddedLayer()
    {
        if (!_isEmbeddedWhiteboardDocument || ActiveLayer is null)
        {
            return;
        }

        CaptureLiveWhiteboardViewport();
        var content = BuildHandwritingDocumentState(includeLayers: false) with
        {
            SourcePath = $"{DocumentPath}#layer:{ActiveLayer.Id}",
        };
        ActiveLayer.Content = content;
        ActiveLayer.CanvasWidth = WhiteboardCanvasWidth;
        ActiveLayer.CanvasHeight = WhiteboardCanvasHeight;
        ActiveLayer.Appearance = WhiteboardAppearance;
        ActiveLayer.ExpansionRestrictions = _whiteboardExpansionRestrictions;
        ActiveLayer.Resources = CollectWhiteboardResources();
        ActiveLayer.BackgroundOriginX = _whiteboardBackgroundOriginX;
        ActiveLayer.BackgroundOriginY = _whiteboardBackgroundOriginY;
        ActiveLayer.ViewportZoom = WhiteboardZoom;
        ActiveLayer.ViewportOffsetX = WhiteboardCenterX;
        ActiveLayer.ViewportOffsetY = WhiteboardCenterY;
        ActiveLayer.CurrentPageNumber = CurrentPageNumber;
        ActiveLayer.SelectedRibbonTab = SelectedRibbonTab;
        ActiveLayer.SelectedTool = PersistentTool;
        // 缩略图直接从活动笔迹生成，避免再解码一次刚写入的 Content。
        ActiveLayer.PreviewImage = DocumentLayerViewModel.CreatePreviewImageForStrokes(GetActiveLayerPreviewStrokes());
    }

    private void ExitEmbeddedWhiteboard()
    {
        CloseInlineCommentSettings();
        FlushPendingHistoryMutation();
        var changed = _editorUndoStack.Count > 0;
        var dirty = _hasUnsavedChanges;
        CommitEmbeddedLayer();
        var snapshot = _embeddedWhiteboardSnapshot;
        if (snapshot is null)
        {
            return;
        }

        _isEmbeddedWhiteboardDocument = false;
        RaisePropertyChanged(nameof(IsEmbeddedWhiteboardDocument));
        RaisePropertyChanged(nameof(CanCreateCommentLayer));
        DocumentKind = snapshot.ParentDocumentKind;
        IsLayerEditorOpen = false;
        ApplyEditableState(snapshot.Content, replaceLayers: false);
        if (snapshot.ParentDocumentKind == DocumentKind.Whiteboard)
        {
            RestoreWhiteboardResources(snapshot.Resources);
            _whiteboardCanvasWidth = Math.Max(WhiteboardDocument.MinimumCanvasWidth, snapshot.CanvasWidth);
            _whiteboardCanvasHeight = Math.Max(WhiteboardDocument.MinimumCanvasHeight, snapshot.CanvasHeight);
            _whiteboardZoom = Math.Clamp(snapshot.Viewport.Zoom, 0.1, 8.0);
            _whiteboardOffsetX = snapshot.Viewport.OffsetX;
            _whiteboardOffsetY = snapshot.Viewport.OffsetY;
            _whiteboardViewportCoordinateSpaceVersion = snapshot.Viewport.CoordinateSpaceVersion;
            _whiteboardAppearance = snapshot.Appearance;
            _whiteboardExpansionRestrictions = snapshot.ExpansionRestrictions;
            _whiteboardBackgroundOriginX = snapshot.BackgroundOriginX;
            _whiteboardBackgroundOriginY = snapshot.BackgroundOriginY;
            _isInitialWhiteboardViewportPending = snapshot.InitialViewportPending;
            TotalPages = Math.Max(1, snapshot.Content.Pages.Count);
            SetCurrentPageSize(_whiteboardCanvasWidth, _whiteboardCanvasHeight);
            SetPageLayoutMetrics(1, _whiteboardCanvasWidth, _whiteboardCanvasHeight);
        }
        else
        {
            TotalPages = _currentDocument?.PageCount ?? Math.Max(1, snapshot.Content.Pages.Count);
        }
        PageDisplayMode = snapshot.PageDisplayMode;
        IsRecognitionModeEnabled = snapshot.IsRecognitionModeEnabled;
        SelectedRibbonTab = snapshot.SelectedRibbonTab;
        SelectTool(snapshot.SelectedTool);
        CurrentPageNumber = Math.Clamp(snapshot.CurrentPageNumber, 1, Math.Max(1, TotalPages));
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(CurrentPageNumber);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(CurrentPageNumber);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(CurrentPageNumber);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(CurrentPageNumber);
        ActiveLayer?.IsActive = false;
        ActiveLayer = null;
        _embeddedWhiteboardSnapshot = null;
        ResumeParentHistory(changed, dirty);
        RaisePropertyChanged(nameof(WhiteboardCanvasWidth));
        RaisePropertyChanged(nameof(WhiteboardCanvasHeight));
        RaisePropertyChanged(nameof(WhiteboardAppearance));
        RaisePropertyChanged(nameof(WhiteboardBackgroundColor));
        RaisePropertyChanged(nameof(WhiteboardPattern));
        RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
        RaisePropertyChanged(nameof(IsInitialWhiteboardViewportPending));
        RaisePropertyChanged(nameof(WhiteboardZoom));
        RaisePropertyChanged(nameof(WhiteboardInverseZoom));
        RaisePropertyChanged(nameof(WhiteboardZoomDisplay));
        RaisePropertyChanged(nameof(WhiteboardCenterX));
        RaisePropertyChanged(nameof(WhiteboardCenterY));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
        RaisePropertyChanged(nameof(EffectiveWhiteboardBackgroundColor));
        RaisePropertyChanged(nameof(IsWhiteboardDarkSurface));
        RaiseWorkspaceStatePropertiesChanged();
        TrackCurrentPageStateForDirtyTracking();
        if (_currentDocument is not null)
        {
            StartCurrentPageRefresh(CurrentPageNumber);
            if (IsContinuousPageMode) InitializeContinuousPages(_currentDocument);
            StartThumbnailRefresh(_currentDocument);
        }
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
        CloseInlineCommentSettings();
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

        BeginHistoryTransaction();
        try
        {
            // A layer can be deleted from the sidebar while its marker is on
            // another page. Include only the additional pages affected here.
            var pages = _pageCommentAnnotations.Where(pair => pair.Key != CurrentPageNumber &&
                pair.Value.Any(c => c == comment || layerToDelete != null && c.LayerId == layerToDelete.Id))
                .Select(pair => pair.Key).ToArray();
            if (pages.Length > 0 && _historyTransactionBefore is { } before)
                _historyTransactionBefore = before with { RelatedComments = CaptureRelatedComments(pages) };
            RemoveCommentOrLayer(comment, layerToDelete);
            MarkDocumentDirty();
        }
        finally { EndHistoryTransaction(); }
        RaisePropertyChanged(nameof(HasSelectedAnnotations));
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    private void RemoveCommentOrLayer(CommentAnnotationViewModel? comment, DocumentLayerViewModel? layerToDelete)
    {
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

    }

    public void CancelDeleteComment()
    {
        _commentToDelete = null;
        _layerToDelete = null;
        IsDeleteConfirmationOpen = false;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    public void ToggleLayerPanel()
        => ShowSidebar(IsLayerPanelOpen ? Sidebar.None : Sidebar.Layers);

    public void CloseLayerPanel()
    {
        if (IsLayerPanelOpen)
        {
            ShowSidebar(Sidebar.None);
        }
    }

    public void UpdateActiveLayerPreview()
    {
        if (!_isEmbeddedWhiteboardDocument || ActiveLayer is null)
        {
            return;
        }

        // 预览只画当前层第一页的笔迹；直接使用活动 StrokeCollection，
        // 不再为缩略图做一次全量 HandwritingStroke 转换 + ISF 编解码。
        ActiveLayer.PreviewImage = DocumentLayerViewModel.CreatePreviewImageForStrokes(GetActiveLayerPreviewStrokes());
    }

    private StrokeCollection GetActiveLayerPreviewStrokes()
    {
        foreach (var page in _pageInkStrokes.OrderBy(item => item.Key))
        {
            if (page.Value.Count > 0)
            {
                return page.Value;
            }
        }

        return CurrentPageInkStrokes;
    }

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
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();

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
            if (IsRectangleIntersectingPolygon(bounds, lassoPoints))
            {
                comment.IsSelected = true;
                selectedCount++;
            }
        }

        foreach (var shape in CurrentPageShapeAnnotations)
        {
            var bounds = new Rect(shape.X, shape.Y, shape.Width, shape.Height);
            if (IsRectangleIntersectingPolygon(bounds, lassoPoints))
            {
                shape.IsSelected = true;
                selectedCount++;
            }
        }

        foreach (var image in CurrentPageImageAnnotations)
        {
            var bounds = new Rect(image.X, image.Y, image.Width, image.Height);
            if (IsRectangleIntersectingPolygon(bounds, lassoPoints))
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

    public int DeleteSelectedAnnotations(bool recordImageHistory = true)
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
            comment.MoveByDisplayDelta(displayDelta, interactionScale, basePageSize, GetCommentInteractionSize(comment));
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

    public bool CanUndoImage => CanUndo;
    public bool CanRedoImage => CanRedo;

    public void PushImageUndoState(string actionType)
    {
        BeginInteractiveEdit();
    }

    public bool UndoImageOperation()
        => Undo();

    public bool RedoImageOperation()
        => Redo();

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

        if (!HasDocument)
        {
            IsRecognitionModeEnabled = !IsRecognitionModeEnabled;
            return;
        }
        if (IsOcrBusy || IsChoosingOcrArea) CancelRecognition();
        else StartRecognition([CurrentPageNumber]);
    }

    public void ToggleThumbnailSidebar()
    {
        if (IsPdfDocument)
        {
            ShowSidebar(IsThumbnailSidebarVisible ? Sidebar.None : Sidebar.Pages);
        }
    }

    public void OpenSettings() => OpenToolPanel(quick: false);

    private void OpenToolPanel(bool quick)
    {
        IsTipToolSettings = quick;
        ActiveToolSettings = ResolveToolSettings(SelectedTool);
        IsCommentSettingsOpen = false;
        IsPenSettingsOpen = false;
        IsSettingsOpen = true;
    }

    public void CloseSettings()
    {
        IsSettingsOpen = false;
        IsCommentSettingsOpen = false;
        IsPenSettingsOpen = false;
    }

    /// <summary>
    /// ??????ڵġ???λ?ʰ??????á???????????Դ???ͨ????λ??????㣺
    /// ʶ?????ÿһ?????????????????????ֱ??ָ??????Ϊ???????????????????Ŀɰ??
    /// </summary>
    public void OpenPenSettings()
    {
        CloseInlineCommentSettings();
        IsSettingsOpen = false;
        IsCommentSettingsOpen = false;
        IsCommentActionOpen = false;
        IsPenSettingsOpen = true;
    }

    public void ClosePenSettings()
    {
        IsPenSettingsOpen = false;
    }

    /// <summary>??ѯĳ???ʰ?????ǰ??Ч??????ڶ?????</summary>
    public PenButtonAction ResolvePenButtonAction(string key, string? rawName)
        => PenSettings.Resolve(key, rawName);

    /// <summary>??????⵽?ʰ???ʱ?ϱ???????ʶ?𰴼????????????ʵʱ??????</summary>
    public void ObservePenButtonInput(string key, string? rawName)
        => PenSettings.Observe(key, rawName);

    /// <summary>?û??Ƿ???ʽ?Ѹð???????ˡ??޲??????????ڰ?ȫ???̵?ð????¼?????</summary>
    public bool IsPenButtonExplicitlyDisabled(string key, string? deviceId = null, string? scope = null, string? rawName = null)
        => PenSettings.IsExplicitlyDisabled(key, deviceId, scope, rawName);

    /// <summary>?ð????Ƿ??û??Զ???????Զ???????ʼ??ఴ??Ҳ????ִ??ӳ?䶯??????</summary>
    public bool IsPenButtonCustomized(string key, string? deviceId = null, string? scope = null, string? rawName = null)
        => PenSettings.IsCustomized(key, deviceId, scope, rawName);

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
            if (i <= Thumbnails.Count) item.PreviewImage = Thumbnails[i - 1].PreviewImage;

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
            throw new ArgumentOutOfRangeException(nameof(marginSize), "页边距大小必须大于 0。");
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

        var currentPage = CurrentPageNumber;
        await ExecutePageTransactionAsync("white-margin", page => page, stage =>
        {
            if (applyToAll)
                _pageOperationService.AddWhiteMarginToAll(stage, marginSize, normalizedDirection, color);
            else
                _pageOperationService.AddWhiteMargin(stage, currentPage, marginSize, normalizedDirection, color);
        }, currentPage, margin:new PdfMargin(affectedPages.ToHashSet(), normalizedDirection, marginSize));
        IsWhiteMarginOpen = false;
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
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
        if (_isEmbeddedWhiteboardDocument)
        {
            ExitEmbeddedWhiteboard();
            return;
        }

        IsPageManagerOpen = false;
        IsAddPageOpen = false;
        IsWhiteMarginOpen = false;
        IsWhiteboardAppearancePickerOpen = false;
        IsCommentActionOpen = false;
        CloseInlineCommentSettings();
        IsCommentEditorOpen = false;
        IsDeleteConfirmationOpen = false;
        IsCommentSettingsOpen = false;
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

    private EditorHistorySnapshot? TakeMarkerStart(CommentAnnotationViewModel marker)
    {
        if (!_editorUndoStack.TryPeek(out var creation) || creation.Correction != null || creation.Draft != null ||
            creation.After.ContentRevision != _contentRevision || marker.PageNumber != creation.After.PageNumber ||
            creation.Before.Comments.Any(c => c.Id == marker.Id) ||
            !creation.After.Comments.Any(c => c.Id == marker.Id)) return null;
        _editorUndoStack.Pop();
        return creation.Before;
    }

    private void CancelPendingComment()
    {
        if (PendingComment is null)
        {
            return;
        }

        if (_pageCommentAnnotations.TryGetValue(PendingComment.PageNumber, out var comments) &&
            comments.Remove(PendingComment))
        {
            if (TakeMarkerStart(PendingComment) is { } start)
            {
                _editorHistoryBaseline = start;
                _documentChangeVersion++;
                ReviewContentChanged?.Invoke(this, EventArgs.Empty);
                _contentRevision = start.ContentRevision;
                if (IsPdfDocument) HasUnsavedChanges = _contentRevision != _savedContentRevision;
                RaiseHistoryStateChanged();
            }
            else MarkDocumentDirty();
        }

        PendingComment = null;
    }

    /// <summary>
    /// Cancels the pending comment without leaving the layer that is being edited. Closing
    /// every popup inside a child layer exits that layer, which is not what the comment
    /// overlay's close button (or Escape) should do.
    /// </summary>
    public void CancelCommentAction()
    {
        if (!IsCommentActionOpen && PendingComment is null)
        {
            return;
        }

        IsCommentActionOpen = false;
        IsLayerNameOpen = false;
        CancelPendingComment();
        RaisePropertyChanged(nameof(IsAnyPopupOpen));
    }

    private void ResetLayerCreationDefaults()
    {
        LayerNameDraft = string.Empty;
        LayerCreationBackgroundColor = WhiteboardAppearance.Default.BackgroundColor;
        LayerCreationPattern = WhiteboardAppearance.Default.Pattern;
        LayerCreationCanvasWidth = WhiteboardDocument.DefaultCanvasWidth;
        LayerCreationCanvasHeight = WhiteboardDocument.DefaultCanvasHeight;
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
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tiff;*.webp)|*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tiff;*.webp|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        InsertImageFromPath(dialog.FileName);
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

    /// <summary>?ʼ??????ʽ????껷 / ?ʼ?Բ?㡣</summary>
    public Editor.Core.TipHighlightMode PenTipHighlightMode
        => ResolveToolSettings(EditorToolKind.Pen).TipHighlightMode;

    /// <summary>?ʼ?Բ?????С??ʾ?ߴ磨??Ļ???أ???</summary>
    public double PenTipMinimumSize
        => ResolveToolSettings(EditorToolKind.Pen).PenTipMinimumSize;

    public bool HoldToShapeEnabled
    {
        get => _holdToShapeEnabled;
        set
        {
            if (SetProperty(ref _holdToShapeEnabled, value))
            {
                SaveToolSettings();
            }
        }
    }

    public int HoldToShapeDwellMilliseconds
    {
        get => _holdToShapeDwellMilliseconds;
        set
        {
            var clamped = Math.Clamp(value, 250, 900);
            if (SetProperty(ref _holdToShapeDwellMilliseconds, clamped))
            {
                SaveToolSettings();
            }
        }
    }

    public Brush PenToolIconBrush
        => CreateToolIconBrush(EditorToolKind.Pen);

    public Brush HighlighterToolIconBrush
        => CreateToolIconBrush(EditorToolKind.Highlighter);

    public double? GetTemporaryEraserHitDiameter()
        => EraserHitDiameter;

    public double EraserHitDiameter
    {
        get
        {
            // Keep the original temporary stylus eraser and local mode synced
            // to the drawing tool. The dedicated remote eraser has its own size.
            if (RemotePenMode.Enabled && SelectedTool == EditorToolKind.Eraser)
                return ResolveToolSettings(EditorToolKind.Eraser).Thickness;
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
            afterPage + 1, delta:1, copiedPage:copiedPage);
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
            afterPage + 1, delta:1);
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
            Math.Min(deletedPage, TotalPages - 1), delta:-1);
    }

    public Task InsertLinedPageTransactionalAsync(int afterPage, double width, double height, double lineSpacing)
    {
        if (!IsPdfDocument || !HasDocument || afterPage < 1 || afterPage > TotalPages)
            return Task.CompletedTask;
        return ExecutePageTransactionAsync(
            "insert-lined-page", page => page > afterPage ? page + 1 : page,
            stage => _pageOperationService.InsertLinedPage(stage, afterPage,
                width > 0 ? width : 595, height > 0 ? height : 842, lineSpacing),
            afterPage + 1, delta:1);
    }

    private async Task ExecutePageTransactionAsync(
        string operationName, Func<int, int> remapPageData, Action<string> mutatePdf,
        int selectPageAfterReload, int delta = 0, int? copiedPage = null, PdfMargin? margin = null)
    {
        if (!IsPdfDocument || !HasDocument || IsPageOperationInProgress) return;
        if (IsVersionBusy || IsOcrBusy || IsApplyingEdit || IsSaving)
            throw new InvalidOperationException("请等待当前任务结束后再更改页面。");
        if (!CanModifyPdf()) throw new InvalidOperationException(RecognitionMessage);
        IsPageOperationInProgress = true;
        RaiseHistoryStateChanged();
        try
        {
            // Finish the active text draft and capture an independent save
            // point before starting any structural write.
            if (!await SaveDocumentAsync() || HasUnsavedChanges || _pdfRevision == null)
                throw new InvalidOperationException("请先保存当前更改，再执行页面操作。");
            await _saveGate.WaitAsync();
            try
            {
                var number = _documentVersion;
                var documentPath = DocumentPath;
                var revision = _pdfRevision;
                var before = revision.Current;
                var session = _versions;
                var change = new PdfPageChange(TotalPages, delta, remapPageData, copiedPage, margin);
                await ActiveOcrCache;
                if (number != _documentVersion || HasUnsavedChanges || revision != _pdfRevision)
                    throw new InvalidOperationException("文档内容已变化，请重新执行页面操作。");
                var originalState = CaptureCurrentHandwritingDocumentState();
                var edited = change.MoveAnnotations(originalState);
                var previousRecognition = CaptureOcrSnapshot();
                var recognition = change.MoveRecognition(previousRecognition);
                var previousPages = _openPageHistory;
                var originalPage = CurrentPageNumber;
                var copied = Math.Max(0,change.Destination(CopiedPageNumber));
                var cache = RememberOcrResults ? _ocrCache : null;
                var target = Math.Clamp(selectPageAfterReload, 1, change.NewCount);
                await Task.Run(() =>
                {
                    PdfHandwritingPersistenceService.ChangePages(documentPath, revision, change, mutatePdf, edited);
                    session?.Saved(before, revision.Current, target, change.NewCount);
                });
                // Once the validated PDF was atomically replaced, a cache error
                // or a tab switch must not roll back or retry that write.
                if (cache != null)
                {
                    try
                    {
                        await cache.StoreAsync(revision.Snapshot, recognition, enable:false,
                            session is { Enabled:true } ? session.Journal : null, before.Digest);
                    }
                    catch (Exception ex) { DebugLog.Write($"Page-change OCR cache update failed ({ex.GetType().Name})."); }
                }
                if (number != _documentVersion || revision != _pdfRevision) return;
                await ReloadAfterPageChange();
                await ActiveVersions;
                await ActiveOcrCache;
                if (_pdfRevision is not { } loaded || !PathsEqual(DocumentPath, documentPath) || !HasDocument ||
                    !await Task.Run(() => loaded.Expected.AsSpan().SequenceEqual(revision.Expected)) ||
                    loaded != _pdfRevision) return;
                CopiedPageNumber = copied;
                if (_versions is { HasData:false, Problem:null })
                {
                    _openPageHistory = TemporaryPageHistory.AfterPageChange(previousPages,before,originalPage,
                        change.OldCount,previousRecognition,loaded.Current,target,change.NewCount);
                    if (_openPageHistory == null && (before.Bytes == null || loaded.Current.Bytes == null))
                        Notice("页面已保存。此文件超过当前窗口的页面撤回容量。", 5600);
                }
                foreach (var (page, result) in recognition.Pages)
                {
                    if (!MatchesInput(result, GetOcrImages(page), result.Orientation) ||
                        PageSpace(page) is not { } space || Math.Abs(space.Size.Width-result.Space.Size.Width)>.025 ||
                        Math.Abs(space.Size.Height-result.Space.Size.Height)>.025 || space.Rotation != result.Space.Rotation)
                        continue;
                    _recognizedPages.TryAdd(page,result with { Space=space });
                    InvalidateTextIndex(page);
                }
                if (recognition.Pages.Count>0) OcrOrientation = recognition.Orientation;
                SelectPage(target);
                NotifyTextSurface();
                if (cache != null && !RememberOcrResults)
                    Notice("页面已保存，当前识别结果仍可用。未更新本机识别记录，请检查存储空间。", 6500);
            }
            finally { _saveGate.Release(); }
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Page operation {operationName} failed ({ex.GetType().Name}).");
            throw;
        }
        finally
        {
            IsPageOperationInProgress = false;
            RaiseHistoryStateChanged();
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

    public bool IsTemporaryLassoActive
    {
        get => _isTemporaryLassoActive;
        private set
        {
            if (SetProperty(ref _isTemporaryLassoActive, value))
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
            : IsTemporaryLassoActive
                ? EditorToolKind.Lasso
                : SelectedTool;

    private EditorToolKind? _lastDisplayedToolLogged;

    public EditorToolKind DisplayedTool
    {
        get
        {
            var value = IsTemporaryEraserActive
                ? EditorToolKind.Eraser
                : IsTemporarySelectionActive
                    ? EditorToolKind.Select
                    : IsTemporaryLassoActive
                        ? EditorToolKind.Lasso
                        : SelectedTool;
            if (_lastDisplayedToolLogged != value)
            {
                // ??????????????????ʵ??Դ???κ?;??????ʾֵ?仯?????ڴ????Ρ?
                _lastDisplayedToolLogged = value;
                DebugLog.Write($"[Tool] DisplayedTool → {value}");
            }

            return value;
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
            DebugLog.Write($"[Paste] clipboard formats: {DescribeClipboardFormats()}");
            var clipboardImage = GetClipboardImage();
            Point? pasteCenter = null;
            try
            {
                pasteCenter = PointerPositionProvider?.Invoke();
            }
            catch (Exception providerFailure)
            {
                // ָ?붨λʧ?ܲ????????????????˵?ҳ??/?ӿ????ġ?
                DebugLog.WriteException("Pointer position provider failed; pasting at the viewport center", providerFailure);
            }
            if (clipboardImage is null)
            {
                // ֻ?С????ı??????塱?Ű????????? Ctrl+V ???壩??
                // ͼ?Ļ?ϵ??κκ?ͼ???????ļ??????᲻??ͼʱ????????ɼ???????
                if (ClipboardContainsText() && !ClipboardHasImageClue())
                {
                    DebugLog.Write("[Paste] no image; clipboard is text-only, staying silent.");
                    return;
                }

                var formats = DescribeClipboardFormats();
                MessageBox.Show(
                    string.IsNullOrEmpty(formats)
                        ? "剪贴板里没有可识别的图像。"
                        : $"剪贴板里没有可识别的图像。\n当前剪贴板格式：{formats}",
                    "粘贴图片",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            await InsertImageAnnotationAsync(clipboardImage, ".png", pasteCenter);
        }
        catch (Exception ex)
        {
            DebugLog.WriteException("粘贴图片失败", ex);
            MessageBox.Show($"粘贴图片失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>???????Ƿ?????κΡ???????ͼ?񡱵?????????ʽ???????жϲ???ʱ????ͼ???????????ʾҲ????Ĭ??</summary>
    private static bool ClipboardHasImageClue()
    {
        try
        {
            foreach (var format in System.Windows.Clipboard.GetDataObject()?.GetFormats() ?? Array.Empty<string>())
            {
                if (format.Contains("Bitmap", StringComparison.OrdinalIgnoreCase) ||
                    format.Contains("Dib", StringComparison.OrdinalIgnoreCase) ||
                    format.Contains("PNG", StringComparison.OrdinalIgnoreCase) ||
                    format.Contains("Jpeg", StringComparison.OrdinalIgnoreCase) ||
                    format.Contains("JFIF", StringComparison.OrdinalIgnoreCase) ||
                    format.Contains("Image", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TaskCanceledException)
        {
            return true;
        }
    }

    // ===== ע????ʽԤ?裺һ??????/????ȫ??ע???趨 =====

    public ObservableCollection<CommentStylePreset> CommentPresets { get; } = new();

    private string _commentPresetName = string.Empty;
    public string CommentPresetName
    {
        get => _commentPresetName;
        set => SetProperty(ref _commentPresetName, value);
    }

    private CommentStylePreset? _selectedCommentPreset;
    public CommentStylePreset? SelectedCommentPreset
    {
        get => _selectedCommentPreset;
        set
        {
            if (SetProperty(ref _selectedCommentPreset, value))
            {
                RaisePropertyChanged(nameof(HasSelectedCommentPreset));
            }
        }
    }

    public bool HasSelectedCommentPreset => SelectedCommentPreset is not null;

    private bool _applyPresetToCurrentComment = true;
    public bool ApplyPresetToCurrentComment
    {
        get => _applyPresetToCurrentComment;
        set => SetProperty(ref _applyPresetToCurrentComment, value);
    }

    /// <summary>????Ԥ?裺ȡ??ǰ???ע??????ȡ????Ĭ?ϣ???ȫ???趨??ͬ?????ǡ?</summary>
    public void SaveCommentPreset()
    {
        var name = CommentPresetName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var source = ActiveComment ?? CurrentPageCommentAnnotations.FirstOrDefault(comment => comment.IsSelected);
        var preset = CaptureCommentPreset(name, source);
        var existing = CommentPresets.FirstOrDefault(item =>
            string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            CommentPresets.Remove(existing);
        }

        CommentPresets.Add(preset);
        SelectedCommentPreset = preset;
        RaisePropertyChanged(nameof(CommentPresets));
        SaveToolSettings();
        DebugLog.Write($"[Preset] comment preset saved: {name}");
    }

    /// <summary>Ӧ??Ԥ?裺д????ע??Ĭ?ϣ???ѡͬʱ???õ???ǰѡ??/???ע??</summary>
    public void ApplyCommentPreset()
    {
        if (SelectedCommentPreset is not { } preset)
        {
            return;
        }

        var appliedCount = 0;
        if (ApplyPresetToCurrentComment)
        {
            foreach (var comment in CurrentPageCommentAnnotations.Where(comment =>
                         comment.IsSelected || ReferenceEquals(comment, ActiveComment)))
            {
                ApplyPresetToComment(comment, preset);
                appliedCount++;
            }
        }

        ApplyPresetToDefaults(ResolveToolSettings(EditorToolKind.Comment), preset);
        SaveToolSettings();
        DebugLog.Write($"[Preset] comment preset applied: {preset.Name}; comments={appliedCount}");
    }

    public void DeleteCommentPreset()
    {
        if (SelectedCommentPreset is not { } preset)
        {
            return;
        }

        CommentPresets.Remove(preset);
        SelectedCommentPreset = null;
        RaisePropertyChanged(nameof(CommentPresets));
        SaveToolSettings();
        DebugLog.Write($"[Preset] comment preset deleted: {preset.Name}");
    }

    private static CommentStylePreset CaptureCommentPreset(string name, CommentAnnotationViewModel? comment)
    {
        var marker = comment?.MarkerColor ?? Color.FromRgb(37, 99, 235);
        var border = comment?.BorderColor ?? Color.FromRgb(229, 209, 139);
        var fill = comment?.FillColor ?? Color.FromRgb(255, 253, 244);
        var text = comment?.TextColor ?? Color.FromRgb(37, 49, 66);
        return new CommentStylePreset
        {
            Name = name,
            MarkerRed = marker.R,
            MarkerGreen = marker.G,
            MarkerBlue = marker.B,
            BorderRed = border.R,
            BorderGreen = border.G,
            BorderBlue = border.B,
            FillRed = fill.R,
            FillGreen = fill.G,
            FillBlue = fill.B,
            TextRed = text.R,
            TextGreen = text.G,
            TextBlue = text.B,
            BorderThickness = comment?.BorderThickness ?? 3,
            CardWidth = comment?.CardWidth ?? 390,
            CardMinHeight = comment?.CardMinHeight ?? 150,
            CardPadding = comment?.CardPadding ?? 22,
            CardCornerRadius = comment?.CardCornerRadius ?? 16,
            FontSize = comment?.FontSize ?? 14,
            ShowHoverPreview = comment?.ShowHoverPreview ?? true,
            MarkerSize = comment?.MarkerSize ?? CommentAnnotationViewModel.DefaultMarkerSize,
            MarkerCornerRadius = comment?.MarkerCornerRadius ?? 6,
            MarkerPadding = comment?.MarkerPadding ?? 3,
            BoundaryRadius = comment?.BoundaryRadius ?? CommentAnnotationViewModel.DefaultBoundaryRadius,
        };
    }

    private static void ApplyPresetToComment(CommentAnnotationViewModel comment, CommentStylePreset preset)
    {
        comment.MarkerColor = Color.FromRgb(preset.MarkerRed, preset.MarkerGreen, preset.MarkerBlue);
        comment.BorderColor = Color.FromRgb(preset.BorderRed, preset.BorderGreen, preset.BorderBlue);
        comment.FillColor = Color.FromRgb(preset.FillRed, preset.FillGreen, preset.FillBlue);
        comment.TextColor = Color.FromRgb(preset.TextRed, preset.TextGreen, preset.TextBlue);
        comment.BorderThickness = preset.BorderThickness;
        comment.CardWidth = preset.CardWidth;
        comment.CardMinHeight = preset.CardMinHeight;
        comment.CardPadding = preset.CardPadding;
        comment.CardCornerRadius = preset.CardCornerRadius;
        comment.FontSize = preset.FontSize;
        comment.ShowHoverPreview = preset.ShowHoverPreview;
        comment.MarkerSize = preset.MarkerSize;
        comment.MarkerCornerRadius = preset.MarkerCornerRadius;
        comment.MarkerPadding = preset.MarkerPadding;
        comment.BoundaryRadius = preset.BoundaryRadius;
    }

    private static void ApplyPresetToDefaults(EditorToolSettingsViewModel defaults, CommentStylePreset preset)
    {
        defaults.Red = preset.MarkerRed;
        defaults.Green = preset.MarkerGreen;
        defaults.Blue = preset.MarkerBlue;
        defaults.CommentBorderColor = Color.FromRgb(preset.BorderRed, preset.BorderGreen, preset.BorderBlue);
        defaults.CommentFillColor = Color.FromRgb(preset.FillRed, preset.FillGreen, preset.FillBlue);
        defaults.CommentTextColor = Color.FromRgb(preset.TextRed, preset.TextGreen, preset.TextBlue);
        defaults.CommentBorderThickness = preset.BorderThickness;
        defaults.CommentCardWidth = preset.CardWidth;
        defaults.CommentCardMinHeight = preset.CardMinHeight;
        defaults.CommentCardPadding = preset.CardPadding;
        defaults.CommentCardCornerRadius = preset.CardCornerRadius;
        defaults.CommentFontSize = preset.FontSize;
        defaults.CommentShowHoverPreview = preset.ShowHoverPreview;
        defaults.CommentMarkerSize = preset.MarkerSize;
        defaults.CommentMarkerCornerRadius = preset.MarkerCornerRadius;
        defaults.CommentMarkerPadding = preset.MarkerPadding;
        defaults.CommentBoundaryRadius = preset.BoundaryRadius;
    }

    // ===== Ӧ?????ݼ????壺?ּ?/ͼƬ/??ҳ?????ļ?????ͼ?㸴??ճ?? =====

    /// <summary>
    /// ???????ȼ???ѡ???ּ? ?? ѡ??ͼƬ ?? ??ǰ??ҳ???ּ?+ͼƬ+ҳ???ͼ????
    /// ???ݽ???Ӧ?ü??????壬?л??ĵ?/ͼ????Կ?ճ????
    /// </summary>
    public bool CopySelectedContent()
    {
        if (!HasDocument)
        {
            return false;
        }

        try
        {
            var ink = SelectedInkSnapshotProvider?.Invoke();
            if (ink is { Length: > 0 })
            {
                ContentClipboard.Set(new ClipboardInkContent(ink));
                DebugLog.Write($"[Copy] selected ink copied to the content clipboard ({ink.Length} bytes).");
                return true;
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Copy selected ink failed", exception);
        }

        var imagePayloads = BuildImagePayloads(
            CurrentPageImageAnnotations.Where(image => image.IsSelected));
        if (imagePayloads.Count > 0)
        {
            ContentClipboard.Set(new ClipboardImageContent(imagePayloads));
            DebugLog.Write($"[Copy] {imagePayloads.Count} image(s) copied to the content clipboard.");
            return true;
        }

        var page = BuildPageClipboardPayload();
        if (page is not null)
        {
            ContentClipboard.Set(page);
            DebugLog.Write("[Copy] current page copied to the content clipboard.");
            return true;
        }

        DebugLog.Write("[Copy] nothing to copy: no selected ink, no selected images, and the page is empty.");
        return false;
    }

    private static List<ClipboardImagePayload> BuildImagePayloads(
        IEnumerable<ImageAnnotationViewModel> images)
    {
        var payloads = new List<ClipboardImagePayload>();
        foreach (var image in images)
        {
            if (ClipboardImagePayloadFactory.FromBitmapSource(
                    image.Image as BitmapSource,
                    image.Width,
                    image.Height,
                    image.Rotation) is { } payload)
            {
                payloads.Add(payload);
            }
        }

        return payloads;
    }

    private ClipboardPageContent? BuildPageClipboardPayload()
    {
        var ink = SerializeInkSnapshot(CurrentPageInkStrokes);
        var images = BuildImagePayloads(CurrentPageImageAnnotations);
        var background = IsPdfDocument && CurrentPageImage is BitmapSource pageImage
            ? ImageDecodeService.EncodeToPngBytes(pageImage)
            : null;

        if (ink is null && images.Count == 0 && background is null)
        {
            return null;
        }

        return new ClipboardPageContent(
            (int)Math.Max(1, CurrentPageLayoutWidth),
            (int)Math.Max(1, CurrentPageLayoutHeight),
            background,
            ink ?? Array.Empty<byte>(),
            images);
    }

    private static byte[]? SerializeInkSnapshot(StrokeCollection? strokes)
    {
        if (strokes is not { Count: > 0 })
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream();
            strokes.Save(stream);
            return stream.ToArray();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// ճ???????ݼ????????ȣ??ּ???ָ?봦??ͼƬ??ָ?봦????ҳ????ǰҳ???????ҳ????
    /// Ϊ???ٻ???ϵͳ??????ͼƬ??
    /// </summary>
    public void PasteContentClipboard()
    {
        try
        {
            switch (ContentClipboard.GetCurrentOrSystem())
            {
                case ClipboardInkContent ink:
                    if (PasteInkProvider?.Invoke(ink.Strokes, InvokePointerPosition()) == true)
                    {
                        MarkDocumentDirty();
                        DebugLog.Write("[Paste] ink pasted from the content clipboard.");
                        return;
                    }

                    break;

                case ClipboardImageContent images:
                    _ = PasteImagePayloadsAsync(images.Images, InvokePointerPosition());
                    return;

                case ClipboardPageContent page:
                    _ = PastePageClipboardPayloadAsync(page);
                    return;
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Content clipboard paste failed", exception);
            MessageBox.Show($"粘贴失败: {exception.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        InsertImageFromClipboard();
    }

    private Point? InvokePointerPosition()
    {
        try
        {
            return PointerPositionProvider?.Invoke();
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Pointer position provider failed; pasting at the viewport center", exception);
            return null;
        }
    }

    private async Task PasteImagePayloadsAsync(
        IReadOnlyList<ClipboardImagePayload> images,
        Point? center)
    {
        for (var index = 0; index < images.Count; index++)
        {
            var payload = images[index];
            if (ClipboardImagePayloadFactory.ToBitmapSource(payload) is not { } image)
            {
                continue;
            }

            // ????ͼƬ??ԭ????˳????΢??λճ???????ֿɷֱ档
            Point? target = center is { } point
                ? new Point(point.X + (index * 16), point.Y + (index * 16))
                : null;
            await InsertImageAnnotationAsync(
                image,
                ".png",
                target,
                explicitDisplaySize: new Size(Math.Max(1, payload.DisplayWidth), Math.Max(1, payload.DisplayHeight)),
                rotationDegrees: payload.Rotation);
        }
    }

    private async Task PastePageClipboardPayloadAsync(ClipboardPageContent page)
    {
        var afterPage = Math.Max(1, CurrentPageNumber);
        if (IsPdfDocument)
        {
            string? temporaryBackground = null;
            try
            {
                if (page.BackgroundPng is { Length: > 0 })
                {
                    temporaryBackground = Path.Combine(
                        Path.GetTempPath(),
                        $"inkboard-copied-page-{Guid.NewGuid():N}.png");
                    await File.WriteAllBytesAsync(temporaryBackground, page.BackgroundPng);
                    await InsertImagePageTransactionalAsync(afterPage, temporaryBackground);
                }
                else
                {
                    await InsertBlankPageTransactionalAsync(afterPage, page.SourcePageWidth, page.SourcePageHeight);
                }

                var newPage = Math.Min(afterPage + 1, Math.Max(1, TotalPages));
                await FillPageFromClipboardPayloadAsync(newPage, page);
                SelectPage(newPage);
                MarkDocumentDirty();
                DebugLog.Write($"[Paste] page pasted as page {newPage}.");
            }
            finally
            {
                if (temporaryBackground is not null)
                {
                    try
                    {
                        File.Delete(temporaryBackground);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }

            return;
        }

        // ?װ壺״̬??????????ҳ??λ???ٰ?????ʱģ????????ݡ?
        var state = CaptureCurrentHandwritingDocumentState();
        RestoreHandwritingDocumentState(InsertPageIntoDocumentState(state, afterPage, page));
        var whiteboardPage = Math.Min(afterPage + 1, Math.Max(1, TotalPages));
        await FillPageFromClipboardPayloadAsync(whiteboardPage, page);
        SelectPage(whiteboardPage);
        MarkDocumentDirty();
        DebugLog.Write($"[Paste] page pasted as whiteboard page {whiteboardPage}.");
    }

    private async Task FillPageFromClipboardPayloadAsync(int pageNumber, ClipboardPageContent page)
    {
        if (page.InkStrokes is { Length: > 0 })
        {
            try
            {
                var pasted = new StrokeCollection(new MemoryStream(page.InkStrokes));
                var target = GetOrCreatePageInkStrokes(pageNumber);
                foreach (var stroke in pasted)
                {
                    target.Add(stroke);
                }

                if (pageNumber == CurrentPageNumber)
                {
                    CurrentPageInkStrokes = target;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
                DebugLog.WriteException("Copied page ink failed to restore", ex);
            }
        }

        foreach (var payload in page.Images)
        {
            if (ClipboardImagePayloadFactory.ToBitmapSource(payload) is not { } image)
            {
                continue;
            }

            await InsertImageAnnotationAsync(
                image,
                ".png",
                desiredCenter: null,
                explicitDisplaySize: new Size(Math.Max(1, payload.DisplayWidth), Math.Max(1, payload.DisplayHeight)),
                rotationDegrees: payload.Rotation,
                targetPage: pageNumber);
        }
    }

    private static HandwritingDocumentState InsertPageIntoDocumentState(
        HandwritingDocumentState state,
        int afterPage,
        ClipboardPageContent page)
    {
        int Shift(int number) => number > afterPage ? number + 1 : number;

        var pages = state.Pages
            .Select(existing => existing with { PageNumber = Shift(existing.PageNumber) })
            .ToList();
        pages.Add(new HandwritingPageState(
            afterPage + 1,
            Array.Empty<HandwritingStroke>(),
            page.SourcePageWidth,
            page.SourcePageHeight));

        return state with
        {
            Pages = pages,
            Comments = state.Comments?.Select(comment => comment with { PageNumber = Shift(comment.PageNumber) }).ToList(),
            Shapes = state.Shapes?.Select(shape => shape with { PageNumber = Shift(shape.PageNumber) }).ToList(),
            Images = state.Images?.Select(image => image with { PageNumber = Shift(image.PageNumber) }).ToList(),
        };
    }

    public Task InsertBlankPageTransactionalAsync(int afterPage, double width, double height)
    {
        if (!IsPdfDocument || !HasDocument || afterPage < 1 || afterPage > TotalPages)
        {
            return Task.CompletedTask;
        }

        return ExecutePageTransactionAsync(
            "insert-blank-page",
            page => page > afterPage ? page + 1 : page,
            documentPath => _pageOperationService.InsertBlankPage(
                documentPath,
                afterPage,
                width > 0 ? width : 595,
                height > 0 ? height : 842),
            afterPage + 1, delta:1);
    }

    private static bool ClipboardContainsText()
    {
        try
        {
            return System.Windows.Clipboard.ContainsText();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TaskCanceledException)
        {
            return false;
        }
    }

    private static string DescribeClipboardFormats()
    {
        try
        {
            var formats = System.Windows.Clipboard.GetDataObject()?.GetFormats() ?? Array.Empty<string>();
            return string.Join(", ", formats);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TaskCanceledException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// ???????غɹ?һΪ?ֽڣ?byte[]?????? Stream???? UnmanagedMemoryStream????
    /// BitmapSource ???󶼱?????ȡ??ͼ???ֽڣ?©һ?־ͻᡰճ??û??Ӧ????
    /// </summary>
    private static byte[]? ToPayloadBytes(object? payload)
    {
        switch (payload)
        {
            case byte[] raw:
                return raw;
            case System.IO.Stream stream:
                stream.Position = 0;
                using (var copy = new System.IO.MemoryStream())
                {
                    stream.CopyTo(copy);
                    return copy.ToArray();
                }
            case BitmapSource bitmap:
                try
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var buffer = new System.IO.MemoryStream();
                    encoder.Save(buffer);
                    return buffer.ToArray();
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
                {
                    return null;
                }
            default:
                return null;
        }
    }

    private static BitmapSource? GetClipboardImage()
    {
        var dataObject = GetClipboardDataObjectWithRetry();
        if (dataObject is null)
        {
            return null;
        }

        // 1) ԭʼ?ֽ??غ????ȣ?DIB/PNG/JPEG/BMP/WEBP ?Ȱ?ħ??ʶ???????ʽ??ͨ?ã???
        //    ?????????? Clipboard.GetImage()?????? 32 λ??alpha ??ͨ??Ϊ 0???? DIB
        //    ????Ԥ??ת??????ɫ??????Ĩ?? 0??֮?? alpha ֻ?ܵõ?ȫ??ͼƬ??
        try
        {
            foreach (var format in dataObject.GetFormats())
            {
                if (format == System.Windows.DataFormats.FileDrop)
                {
                    continue;
                }

                object? payload;
                try
                {
                    payload = dataObject.GetData(format, autoConvert: false);
                }
                catch (Exception)
                {
                    continue;
                }

                var bytes = ToPayloadBytes(payload);
                if (bytes is null || !ImageDecodeService.LooksLikeImagePayload(bytes))
                {
                    continue;
                }

                try
                {
                    BitmapSource? decoded = ImageDecodeService.LooksLikeDibPayload(bytes)
                        ? ConvertDibToBitmap(new System.IO.MemoryStream(bytes))
                        : ImageDecodeService.LoadFromBytes(bytes, format);
                    if (decoded is not null)
                    {
                        return PrepareInsertedImageSource(decoded);
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
                {
                    // ?ø?ʽ?غ???ͼ?񵫽ⲻ????????????????ʽ??
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or NotSupportedException)
        {
        }

        // 2) ?ļ??Ϸţ??????ļ???
        try
        {
            if (dataObject.GetDataPresent(System.Windows.DataFormats.FileDrop)
                && dataObject.GetData(System.Windows.DataFormats.FileDrop) is string[] files
                && files.Length > 0)
            {
                var ext = System.IO.Path.GetExtension(files[0]).ToLowerInvariant();
                if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tiff" or ".webp" or ".jfif")
                {
                    return LoadBitmapSourceFromFile(files[0]);
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or NotSupportedException or IOException)
        {
        }

        // 3) ???ף?WPF ?Զ?ת???ľ??? Bitmap???????ܴ?Ԥ?????ˣ?
        //    ֻ????û??ԭʼ?ֽ??غ?ʱ??ʹ?á?
        try
        {
            if (dataObject.GetDataPresent(System.Windows.DataFormats.Bitmap) &&
                GetClipboardImageWithRetry() is { } img)
            {
                return PrepareInsertedImageSource(img);
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or NotSupportedException)
        {
        }

        return null;
    }

    /// <summary>?????峣?????????????ռ?ã?COM ?ⲿ?쳣?????̼???????????ٷ?????</summary>
    private static System.Windows.IDataObject GetClipboardDataObjectWithRetry()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return System.Windows.Clipboard.GetDataObject()
                       ?? throw new InvalidOperationException("剪贴板为空。");
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TaskCanceledException)
            {
                if (attempt >= 2)
                {
                    throw;
                }

                Thread.Sleep(40);
            }
        }
    }

    private static BitmapSource GetClipboardImageWithRetry()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return System.Windows.Clipboard.GetImage()
                       ?? throw new InvalidOperationException("剪贴板中没有图像。");
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TaskCanceledException)
            {
                if (attempt >= 2)
                {
                    throw;
                }

                Thread.Sleep(40);
            }
        }
    }

    private static System.IO.Stream? AsStream(object? data)
        => data switch
        {
            System.IO.MemoryStream memory => memory,
            byte[] bytes => new System.IO.MemoryStream(bytes),
            _ => null,
        };

    private static BitmapSource? DecodeImageStream(System.IO.Stream stream)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is NotSupportedException or System.IO.FileFormatException or ArgumentException)
        {
            return null;
        }
    }

    private static BitmapSource? ConvertDibToBitmap(System.IO.Stream dibStream)
    {
        try
        {
            dibStream.Position = 0;
            byte[] dibBytes;
            if (dibStream is System.IO.MemoryStream memory)
            {
                dibBytes = memory.ToArray();
            }
            else
            {
                using var copy = new System.IO.MemoryStream();
                dibStream.CopyTo(copy);
                dibBytes = copy.ToArray();
            }

            if (dibBytes.Length < 40)
            {
                return null;
            }

            // DIB format: BITMAPINFOHEADER starts at offset 0
            // We need to prepend a BMP file header (14 bytes)
            var headerSize = BitConverter.ToInt32(dibBytes, 0);
            if (headerSize < 40 || headerSize > dibBytes.Length)
            {
                return null;
            }

            var bitsPerPixel = BitConverter.ToInt16(dibBytes, 14);
            var compression = BitConverter.ToInt32(dibBytes, 16);
            var colorsUsed = BitConverter.ToInt32(dibBytes, 32);
            var paletteEntries = bitsPerPixel is > 0 and <= 8
                ? (colorsUsed > 0 ? colorsUsed : 1 << bitsPerPixel)
                : 0;
            var bitfieldBytes = compression switch
            {
                3 => 12,
                6 => 16,
                _ => 0,
            };
            var pixelDataOffset = 14 + headerSize + (paletteEntries * 4) + bitfieldBytes;
            if (pixelDataOffset < 14 || pixelDataOffset > 14 + dibBytes.Length)
            {
                return null;
            }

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
            var imageSource = LoadBitmapSourceFromFile(imagePath);
            await InsertImageAnnotationAsync(imageSource, System.IO.Path.GetExtension(imagePath));
        }
        catch (Exception ex)
        {
            DebugLog.WriteException("插入图片失败", ex);
            MessageBox.Show($"插入图片失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task InsertImageAnnotationAsync(
        BitmapSource imageSource,
        string fileExtension,
        Point? desiredCenter = null,
        Size? explicitDisplaySize = null,
        double rotationDegrees = 0,
        int? targetPage = null)
    {
        var prepared = PrepareInsertedImageSource(imageSource);
        var imageId = $"img-{Guid.NewGuid():N}";
        var imgWidth = prepared.PixelWidth;
        var imgHeight = prepared.PixelHeight;
        var documentVersion = _documentVersion;
        var pageNumber = targetPage ?? CurrentPageNumber;
        var interactionScale = IsWhiteboardDocument ? 1.0 : PageScale;

        var pageW = IsWhiteboardDocument ? CurrentPageLayoutWidth : CurrentPageDisplayWidth;
        var pageH = IsWhiteboardDocument ? CurrentPageLayoutHeight : CurrentPageDisplayHeight;
        if (pageNumber <= 0 || pageW <= 0 || pageH <= 0 || imgWidth <= 0 || imgHeight <= 0)
        {
            DebugLog.Write(
                $"[Paste] aborted: page={pageNumber} pageW={pageW} pageH={pageH} img={imgWidth}x{imgHeight}");
            return;
        }

        // ?װ廭????????????չ??????????Զ??ԭ?㣬?л? [0,????] ???ͼ?ŵ??ӿ??⣻
        // ??˰װ尴Ŀ???ԭλ???ã?PDF ?żл?ҳ??߽硣
        var clampToPage = !IsWhiteboardDocument;
        var displayBounds = explicitDisplaySize is { Width: > 0, Height: > 0 } explicitSize
            ? ComputeExplicitImageBounds(
                pageW,
                pageH,
                explicitSize.Width,
                explicitSize.Height,
                desiredCenter,
                clampToPage)
            : ComputeInitialImageBounds(
                pageW,
                pageH,
                imgWidth,
                imgHeight,
                desiredCenter,
                clampToPage);
        var displayW = displayBounds.Width;
        var displayH = displayBounds.Height;
        var displayX = displayBounds.X;
        var displayY = displayBounds.Y;

        var storageDir = GetImageStorageDirectory();
        var ext = NormalizeImageFileExtension(fileExtension);
        var destPath = Path.Combine(storageDir, imageId + ext);
        try
        {
            // ???ؼ????̣߳?UI ?̸߳???ȡ????????????󳣱? UI ?̳߳??У???
            // ??ֻ̨?Ӵ??ֽ?????ͱ??߳??Խ??ı?????󡪡????߳?ӵ??Ȩ?쳣?ӽṹ?ϲ????ܡ?
            var stride = imgWidth * 4;
            var pixels = new byte[stride * imgHeight];
            prepared.CopyPixels(pixels, stride, 0);
            await Task.Run(() => SavePixelBuffer(pixels, imgWidth, imgHeight, destPath));

            if (!HasDocument || documentVersion != _documentVersion)
            {
                DebugLog.Write("[Paste] aborted: document changed while saving the image.");
                DeleteImageFile(destPath);
                return;
            }

            var annotation = ImageAnnotationViewModel.Create(
                pageNumber,
                new Rect(displayX, displayY, displayW, displayH),
                interactionScale,
                imageId);
            annotation.SetImageForDisplaySize(prepared, displayW, displayH);
            if (Math.Abs(rotationDegrees) > 0.001)
            {
                annotation.Rotation = rotationDegrees;
            }

            var annotations = GetOrCreatePageImageAnnotations(pageNumber);
            annotations.Add(annotation);
            if (pageNumber == CurrentPageNumber)
            {
                CurrentPageImageAnnotations = annotations;
            }

            MarkDocumentDirty();
            DebugLog.Write(
                $"[Paste] image inserted: page={pageNumber} at=({displayX:0},{displayY:0}) size={displayW:0}x{displayH:0}");
        }
        catch
        {
            DeleteImageFile(destPath);
            throw;
        }
    }

    /// <summary>??̨?߳?ֻ?Ӵ??ֽڻ????뱾?߳??Խ??? WPF ???󣬶ž????߳?ӵ??Ȩ?쳣??</summary>
    private static void SavePixelBuffer(byte[] pixels, int width, int height, string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("The image storage directory is unavailable.");
        }

        Directory.CreateDirectory(directory);
        var temporaryPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        BitmapEncoder encoder = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
            ".bmp" => new BmpBitmapEncoder(),
            ".tiff" => new TiffBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        try
        {
            // ??һ?????ֱͨ Bgra32???????Ҳ??ֱͨ???ͣ?͸????/??ɫ????Ļһ?¡?
            var source = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            source.Freeze();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(stream);
            }

            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            DeleteImageFile(temporaryPath);
        }
    }

    private static BitmapSource LoadBitmapSourceFromFile(string imagePath)
    {
        // ?Ƚ????룺WPF ???ȡ?Skia ???ˣ?WebP ?ȣ?????ͬ??/ռ?????ԣ?
        // ʧ??ʱ???????ļ????Ŀɲ??????󣬲??????? GDI+/??ʽ?쳣??
        return PrepareInsertedImageSource(ImageDecodeService.LoadFromFile(imagePath));
    }

    private static BitmapSource PrepareInsertedImageSource(BitmapSource source)
    {
        if (source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            throw new InvalidDataException("The image has no valid pixel dimensions.");
        }

        var scale = Math.Min(
            1.0,
            Math.Min(
                MaxInsertedImagePixelDimension / (double)Math.Max(source.PixelWidth, source.PixelHeight),
                Math.Sqrt(MaxInsertedImagePixelCount / (double)source.PixelWidth / source.PixelHeight)));

        BitmapSource prepared = source;
        if (scale < 0.9999)
        {
            prepared = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        }

        return EnsureFrozenBitmap(prepared);
    }

    /// <summary>
    /// ???ر?֤?Ѷ??ᡢ??Ϊ Pbgra32 ???ֵ?ͼ?񸱱???
    /// ?? Pbgra32 ??Դ???????? InteropBitmap??DIB??JPEG ????֡????ֱ?Ӱ? Pbgra32
    /// ???????أ?????ֽڻᱻ???? alpha=0????ͼƬ??????ɹ???ȴ??ȫ͸??????????
    /// </summary>
    private static BitmapSource EnsureFrozenBitmap(BitmapSource source)
        => ImageDecodeService.NormalizeToRenderable(source);

    /// <summary>
    /// ????ͼƬ?ĳ?ʼ??ʾ?򣺰?ҳ????óߴ?ȱ????䣨Сͼ?Ŵ???С?ɲ????ߴ磩??
    /// ???? desiredCenter??ճ???㣩ʱ?Ըõ?Ϊ???Ĳ?????л?ҳ???ڣ?????ҳ????С?
    /// </summary>
    public static Rect ComputeInitialImageBounds(
        double pageWidth,
        double pageHeight,
        double imageWidth,
        double imageHeight,
        Point? desiredCenter,
        bool clampToPage = true)
    {
        var maxDisplayW = Math.Max(2, pageWidth * InitialImageMaxPageFraction);
        var maxDisplayH = Math.Max(2, pageHeight * InitialImageMaxPageFraction);
        var fitScale = Math.Min(maxDisplayW / imageWidth, maxDisplayH / imageHeight);
        var scale = Math.Min(1, fitScale);
        var shortestImageSide = Math.Min(imageWidth, imageHeight);
        if (shortestImageSide > 0 && scale * shortestImageSide < InitialImageMinimumDisplaySize)
        {
            scale = Math.Min(fitScale, InitialImageMinimumDisplaySize / shortestImageSide);
        }

        var displayW = imageWidth * scale;
        var displayH = imageHeight * scale;
        double displayX;
        double displayY;
        if (desiredCenter is { } center)
        {
            displayX = center.X - (displayW / 2);
            displayY = center.Y - (displayH / 2);
            if (clampToPage)
            {
                displayX = Math.Clamp(displayX, 0, Math.Max(0, pageWidth - displayW));
                displayY = Math.Clamp(displayY, 0, Math.Max(0, pageHeight - displayH));
            }
        }
        else
        {
            displayX = Math.Max(0, (pageWidth - displayW) / 2);
            displayY = Math.Max(0, (pageHeight - displayH) / 2);
        }

        return new Rect(displayX, displayY, displayW, displayH);
    }

    /// <summary>
    /// ????ʽ??ʾ?ߴ???ã?????ճ??????ԭ?ߴ磩???? ComputeInitialImageBounds
    /// һ?µ????/??ȡ????
    /// </summary>
    public static Rect ComputeExplicitImageBounds(
        double pageWidth,
        double pageHeight,
        double width,
        double height,
        Point? desiredCenter,
        bool clampToPage = true)
    {
        double displayX;
        double displayY;
        if (desiredCenter is { } center)
        {
            displayX = center.X - (width / 2);
            displayY = center.Y - (height / 2);
            if (clampToPage)
            {
                displayX = Math.Clamp(displayX, 0, Math.Max(0, pageWidth - width));
                displayY = Math.Clamp(displayY, 0, Math.Max(0, pageHeight - height));
            }
        }
        else
        {
            displayX = Math.Max(0, (pageWidth - width) / 2);
            displayY = Math.Max(0, (pageHeight - height) / 2);
        }

        return new Rect(displayX, displayY, width, height);
    }

    private static string NormalizeImageFileExtension(string? fileExtension)
    {
        var extension = string.IsNullOrWhiteSpace(fileExtension)
            ? string.Empty
            : fileExtension.Trim().ToLowerInvariant();
        return extension is ".jpg" or ".jpeg" or ".bmp" or ".tiff" or ".png"
            ? extension
            : ".png";
    }

    private static void DeleteImageFile(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch
        {
        }
    }

    private ObservableCollection<ImageAnnotationViewModel> GetOrCreatePageImageAnnotations(int pageNumber)
    {
        if (_pageImageAnnotations.TryGetValue(pageNumber, out var annotations))
        {
            return annotations;
        }

        annotations = new ObservableCollection<ImageAnnotationViewModel>();
        annotations.CollectionChanged+=(_,e)=>PicturesChanged(pageNumber,e);
        _pageImageAnnotations[pageNumber] = annotations;
        return annotations;
    }

    private string GetImageStorageDirectory()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "InkboardPdfStudio", "image-annotations");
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
                Thumbnails[i].ShowSidebarPlaceholder(_pendingThumbnailPreviews[i]);
            }
            _pendingThumbnailPreviews = null;
        }

        // Always refresh page manager after page change
        if (IsPageManagerOpen)
        {
            RefreshPageManagerItems();
        }

        // OpenDocumentDeferredAsync has already started the new thumbnails.
        // Restarting here would discard the first batch after every page edit.
    }

    private void HandleEscape()
    {
        if (IsWhiteboardAppearancePickerOpen)
        {
            IsWhiteboardAppearancePickerOpen = false;
            return;
        }

        if (IsCommentActionOpen || (PendingComment is not null && IsLayerNameOpen))
        {
            CancelCommentAction();
            return;
        }

        if (IsAnyPopupOpen)
        {
            CloseAllPopups();
            return;
        }

        if (IsInlineCommentSettingsOpen)
        {
            CloseInlineCommentSettings();
            return;
        }

        if (IsSettingsOpen)
        {
            CloseSettings();
            return;
        }

        if (IsCommentSettingsOpen)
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

    /// <summary>触控双指缩放使用：把页面倍率设为指定值（内部按适配比例与安全上限夹紧）。</summary>
    public void ZoomToPageZoom(double pageZoom)
    {
        if (!IsWhiteboardDocument)
        {
            SetPageZoom(pageZoom);
        }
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
        // ???续???????????Ž?????Ⱦ????ϵ?????? WPF/MIL ??ȫ??Χ??Լ ??2^15 ?豸???أ?
        // ??ʼ?????????ʧ??????ǰ?????ߴ??ս????????ޡ?
        var maxZoom = Math.Max(
            0.25,
            Math.Min(8.0, MaxRenderableDeviceExtent / Math.Max(1.0, Math.Max(WhiteboardCanvasWidth, WhiteboardCanvasHeight))));
        var clampedZoom = Math.Clamp(zoom, 0.1, maxZoom);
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
            RefreshCommentAnnotationDisplays();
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
        _whiteboardBackgroundOriginX = 0;
        _whiteboardBackgroundOriginY = 0;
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
        RefreshCommentAnnotationDisplays();
        RaisePropertyChanged(nameof(WhiteboardCenterX));
        RaisePropertyChanged(nameof(WhiteboardCenterY));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));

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

        // 滚动范围和视口回写使用同一余量，贴边缩放仍可保持锚点，但不能滚进纯空白。
        var slackX = WhiteboardPanPadding(viewportWorldSize.Width) - viewportWorldSize.Width / 2;
        var slackY = WhiteboardPanPadding(viewportWorldSize.Height) - viewportWorldSize.Height / 2;
        return new Point(
            Math.Clamp(center.X, -slackX, WhiteboardCanvasWidth + slackX),
            Math.Clamp(center.Y, -slackY, WhiteboardCanvasHeight + slackY));
    }

    internal static double WhiteboardPanPadding(double viewportLength) => viewportLength * 0.875;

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
            var size = GetCommentInteractionSize(comment);
            Include(new Rect(
                comment.BaseX - (size.Width / 2),
                comment.BaseY - (size.Height / 2),
                size.Width,
                size.Height));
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
                // 每次书写都会重置该计时；停笔 3 秒后才做一次全量恢复快照。
                // 全量序列化是 O(总笔迹量) 的 UI 线程工作，延迟太短会在
                // 大图层/大笔迹量下造成收笔后的卡顿。
                await Task.Delay(3000, cancellationSource.Token).ConfigureAwait(false);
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

        _whiteboardBackgroundOriginX += shift.X;
        _whiteboardBackgroundOriginY += shift.Y;
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));
    }

    private void SetWhiteboardZoom(double zoom)
        => SetWhiteboardViewport(zoom, WhiteboardCenterX, WhiteboardCenterY);

    public void SetViewportFitScale(double fitScale)
    {
        var maxFit = Math.Max(0.25, MaxSafePageScale / Math.Max(0.0001, PageZoom));
        var clamped = Math.Clamp(fitScale, 0.25, Math.Min(15.0, maxFit));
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

        var document = _currentDocument;
        var pageNumber = CurrentPageNumber;
        if (_textSelectionService is PdfTextSelectionService)
        {
            await SelectTextRectangleAsync(pageNumber,selectionBounds,displaySize);
            return SelectedText;
        }
        var request = ++_textSelectionVersion;
        var selection = await _textSelectionService
            .SelectTextAsync(document, pageNumber, selectionBounds, displaySize, cancellationToken);

        RunOnUiThread(() =>
        {
            if (request != _textSelectionVersion || !ReferenceEquals(document, _currentDocument) ||
                CurrentPageNumber != pageNumber || cancellationToken.IsCancellationRequested) return;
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

        if (!CurrentPageHasSelectableText || selectionBounds.Width <= 0 || selectionBounds.Height <= 0)
        {
            return false;
        }

        try
        {
            return await ProbePageAsync(CurrentPageNumber,selectionBounds,displaySize,cancellationToken);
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
        RunOnUiThread(ClearTextRange);
    }

    public void CopySelectedText()
    {
        if (string.IsNullOrWhiteSpace(SelectedText))
        {
            return;
        }

        _clipboardService.CopyText(SelectedText);
    }

    public void CopyCommentText(CommentAnnotationViewModel? comment)
    {
        if (comment is null || string.IsNullOrWhiteSpace(comment.Text))
        {
            return;
        }

        _clipboardService.CopyText(comment.Text);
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
        _textSelectionVersion++;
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

        foreach (var image in CurrentPageImageAnnotations)
        {
            TrackImageAnnotation(image);
        }
    }

    private void DetachDocumentTracking(bool includeLayers = true)
    {
        foreach (var strokes in _trackedStrokeCollections)
            ((INotifyCollectionChanged)strokes).CollectionChanged -= CurrentPageInkStrokes_CollectionChanged;
        foreach (var comment in _trackedComments) comment.PropertyChanged -= CommentAnnotation_PropertyChanged;
        foreach (var shape in _trackedShapes) shape.PropertyChanged -= ShapeAnnotation_PropertyChanged;
        foreach (var image in _trackedImages) image.PropertyChanged -= ImageAnnotation_PropertyChanged;
        _trackedStrokeCollections.Clear();
        _trackedComments.Clear();
        _trackedShapes.Clear();
        _trackedImages.Clear();
        if (!includeLayers) return;
        foreach (var layer in _trackedLayers) layer.PropertyChanged -= DocumentLayer_PropertyChanged;
        _trackedLayers.Clear();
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

    private void TrackImageAnnotation(ImageAnnotationViewModel image)
    {
        if (!_trackedImages.Add(image))
        {
            return;
        }

        image.PropertyChanged += ImageAnnotation_PropertyChanged;
    }

    private void CurrentPageInkStrokes_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is StrokeCollection strokes)
        {
            if (e.Action == NotifyCollectionChangedAction.Replace && e.NewItems is [WhiteboardStroke] &&
                HandwritingStrokeHistorySuppression.IsSuppressed(strokes)) return;
            MarkDocumentDirty(addingInk: e.Action == NotifyCollectionChangedAction.Add);
        }
    }

    private void CommentAnnotation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is CommentAnnotationViewModel comment &&
            e.PropertyName == nameof(CommentAnnotationViewModel.Text) &&
            comment.IsLayerComment &&
            !string.IsNullOrWhiteSpace(comment.LayerId))
        {
            var normalizedText = string.IsNullOrWhiteSpace(comment.Text)
                ? "未命名图层"
                : comment.Text.Trim();
            if (!string.Equals(comment.Text, normalizedText, StringComparison.Ordinal))
            {
                comment.Text = normalizedText;
                return;
            }

            var layer = DocumentLayers.FirstOrDefault(item => item.Id == comment.LayerId);
            if (layer is not null && !string.Equals(layer.Name, normalizedText, StringComparison.Ordinal))
            {
                layer.Name = normalizedText;
            }
        }

        if (e.PropertyName is nameof(CommentAnnotationViewModel.Text)
            or nameof(CommentAnnotationViewModel.MarkerColor)
            or nameof(CommentAnnotationViewModel.TextColor)
            or nameof(CommentAnnotationViewModel.BorderColor)
            or nameof(CommentAnnotationViewModel.FillColor)
            or nameof(CommentAnnotationViewModel.BorderThickness)
            or nameof(CommentAnnotationViewModel.CardWidth)
            or nameof(CommentAnnotationViewModel.CardMinHeight)
            or nameof(CommentAnnotationViewModel.CardPadding)
            or nameof(CommentAnnotationViewModel.CardCornerRadius)
            or nameof(CommentAnnotationViewModel.FontSize)
            or nameof(CommentAnnotationViewModel.ShowHoverPreview)
            or nameof(CommentAnnotationViewModel.MarkerSize)
            or nameof(CommentAnnotationViewModel.MarkerCornerRadius)
            or nameof(CommentAnnotationViewModel.MarkerPadding)
            or nameof(CommentAnnotationViewModel.BoundaryRadius))
        {
            MarkDocumentDirty();
        }
    }

    private void DocumentLayer_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Writing the current board back into its parent is not a new stroke
        // or a new document edit. Its history is committed on return.
        if (_isEmbeddedWhiteboardDocument && sender == ActiveLayer &&
            e.PropertyName != nameof(DocumentLayerViewModel.Name)) return;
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

    // The viewport rewrites X/Y/Width/Height for every page on fit and zoom.
    // Only page-space geometry is persisted or participates in undo.
    private void ShapeAnnotation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShapeAnnotationViewModel.BaseX)
            or nameof(ShapeAnnotationViewModel.BaseY)
            or nameof(ShapeAnnotationViewModel.BaseWidth)
            or nameof(ShapeAnnotationViewModel.BaseHeight)
            or nameof(ShapeAnnotationViewModel.StrokeColor)
            or nameof(ShapeAnnotationViewModel.FillColor)
            or nameof(ShapeAnnotationViewModel.StrokeThickness))
        {
            MarkDocumentDirty();
        }
    }

    private void ImageAnnotation_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is ImageAnnotationViewModel image && e.PropertyName is nameof(image.BaseX) or nameof(image.BaseY)
            or nameof(image.BaseWidth) or nameof(image.BaseHeight) or nameof(image.Rotation) or nameof(image.Image))
        {
            InvalidateTextIndex(image.PageNumber);
            PictureGeometryChanged(image);
            if (e.PropertyName == nameof(image.Image)) _recognizedPages.Remove(image.PageNumber);
            else if (_recognizedPages.TryGetValue(image.PageNumber, out var entry) && entry.CoveredAreas.Count > 0)
                _recognizedPages[image.PageNumber] = entry with { CoveredAreas = [] };
            if (_activeRange?.PageNumber == image.PageNumber) ClearTextRange();
        }
        if (e.PropertyName is nameof(ImageAnnotationViewModel.BaseX) or nameof(ImageAnnotationViewModel.BaseY)
            or nameof(ImageAnnotationViewModel.BaseWidth) or nameof(ImageAnnotationViewModel.BaseHeight)
            or nameof(ImageAnnotationViewModel.Rotation) or nameof(ImageAnnotationViewModel.BorderColor)
            or nameof(ImageAnnotationViewModel.BorderThickness))
        {
            MarkDocumentDirty();
        }
    }

    private void MarkDocumentDirty(bool recordHistory = true, bool addingInk = false)
    {
        if (HasDocument)
        {
            // Undo eligibility changes on the first stroke of a pending batch.
            // Don't requery every routed command in the window for later points.
            bool requery = !addingInk || !HasUnsavedChanges || _historyMutationTimer?.IsEnabled != true;
            _closePersistenceCompleted = false;
            _discardWhiteboardRecoveryOnClose = false;
            _documentChangeVersion++;
            ReviewContentChanged?.Invoke(this, EventArgs.Empty);
            if (_preparedSave != null) DiscardSavePreparation();
            if (!_isRestoringHistory) _contentRevision = _documentChangeVersion;
            HasUnsavedChanges = true;
            SchedulePdfRecovery();
            if (!_isRestoringHistory && recordHistory)
            {
                if (_historyTransactionDepth > 0)
                {
                    _historyTransactionChanged = true;
                }
                else
                {
                    ScheduleHistoryMutation();
                }
            }
            else if (!_isRestoringHistory && _historyTransactionDepth == 0)
            {
                _editorHistoryBaseline = CaptureEditorHistorySnapshot();
            }
            if (_interactiveEditDepth > 0)
            {
                _interactiveEditChanged = true;
                return;
            }

            if (IsWhiteboardDocument && !_isEmbeddedWhiteboardDocument && !_isAdjustingWhiteboardWorld)
            {
                ScheduleWhiteboardRecoverySave();
            }
            if (requery) CommandManager.InvalidateRequerySuggested();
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

    private void AdvanceDocumentVersion()
    {
        _exportJob?.Cancel();
        ResetAgainList();
        _documentVersion++;
    }

    public void PrepareDocumentOpen(string path)
    {
        var fullPath = Path.GetFullPath(path);
        AdvanceDocumentVersion();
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

        AdvanceDocumentVersion();
        _deferredOpenVersion++;
        IsInitializingDocument = false;
        DocumentLoadErrorMessage = string.Empty;
        ApplyDocument(_documentService.LoadDocument(path));
    }

    public void SelectPage(int pageNumber)
    {
        if (IsPdfEditing && pageNumber!=CurrentPageNumber && !FlushEditDraft()) return;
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
            // Commit pending ink on the old page before changing the undo baseline.
            FlushPendingHistoryMutation();
            if (!TryGetCachedPageImage(nextPage, GetPageRenderScale(), out _))
            {
                CurrentPageImage = null;
            }
        }
        CurrentPageNumber = nextPage;
        CurrentPageInkStrokes = GetOrCreatePageInkStrokes(nextPage);
        CurrentPageCommentAnnotations = GetOrCreatePageCommentAnnotations(nextPage);
        CurrentPageShapeAnnotations = GetOrCreatePageShapeAnnotations(nextPage);
        CurrentPageImageAnnotations = GetOrCreatePageImageAnnotations(nextPage);
        if (!ApplyPageLayoutMetrics(nextPage))
        {
            SetCurrentPageSize(0, 0);
        }
        else
        {
            ApplyPageNativeTextState(nextPage);
        }
        TrackCurrentPageStateForDirtyTracking();
        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
        ApplySelectedTextStateForCurrentPage();
        UpdateThumbnailSelection();
        StartCurrentPageRefresh(nextPage);
        if (IsContinuousPageMode) RefreshContinuousPagesAroundCurrent();
        RefreshEditorHistoryBaseline();
    }

    /// <summary>
    /// 目标文件不可写时（例如微信、QQ 的接收目录，或只读介质），由宿主把当前文档
    /// 复制到可写位置并返回新路径；返回空表示无法重定位。未注入时保存失败直接上抛。
    /// </summary>
    public Func<string, string>? InaccessibleDocumentRelocator { get; set; }

    /// <summary>保存重定位成功后在 UI 线程通知宿主（旧路径, 新路径）。</summary>
    public Action<string, string>? DocumentRelocatedCallback { get; set; }

    // Include the open generation. Reopening the very same file still creates a different editor session.
    internal (int Document, string Path) SaveTarget => (_documentVersion, DocumentPath);

    public void SaveDocument()
    {
        if (!HasDocument) return;
        var target = SaveTarget;
        // Completion must be dispatched back to the owner before another write can start.
        // Never synchronously wait for that dispatcher from the dispatcher itself.
        if (SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext ||
            Application.Current?.Dispatcher.CheckAccess() == true)
        {
            if (!_saveGate.Wait(0)) throw new InvalidOperationException("正在保存，请等当前保存完成后再试。");
        }
        else _saveGate.Wait();
        try
        {
            if (!HasDocument || SaveTarget != target) return;
            IsSaving = true;
            if (SaveTarget != target) return;
            var prepared = PrepareDocumentSave();
            if (prepared is not null) FinishSave(WritePreparedDocumentSaveWithFallback(prepared));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Document save failed: {target.Path}", exception);
            throw;
        }
        finally
        {
            try { IsSaving = false; }
            finally { _saveGate.Release(); }
        }
    }

    /// <returns>True when the write completed for the document still open in this editor.</returns>
    public async Task<bool> SaveDocumentAsync()
    {
        if (!HasDocument) return false;
        var target = SaveTarget;
        await _saveGate.WaitAsync().ConfigureAwait(true);
        try
        {
            if (!HasDocument || SaveTarget != target) return false;
            IsSaving = true;
            if (SaveTarget != target) return false;
            if (IsPdfEditing && HasDraftChanges) _saveProgress!.Step = DocumentSaveStep.ApplyingText;
            if (IsPdfEditing && HasDraftChanges && !_blocksReady.IsCompleted)
            {
                await _blocksReady;
                if (SaveTarget != target) return false;
            }
            if (IsPdfEditing && HasDraftChanges)
            {
                var accepted = await ApplyEditAsync();
                if (SaveTarget != target) return false;
                if (!accepted) throw new InvalidDataException(RecognitionMessage);
            }
            _saveProgress!.Step = DocumentSaveStep.Document;
            var prepared = PrepareDocumentSave();
            if (prepared is null) return false;
            var outcome = await Task.Run(() => WritePreparedDocumentSaveWithFallback(prepared)).ConfigureAwait(false);
            var saved = false;
            RunOnUiThread(() => saved = FinishSave(outcome));
            return saved;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Document save failed: {target.Path}", exception);
            throw;
        }
        finally
        {
            // Keep the gate through relocation, save-point bookkeeping and busy-state notification.
            // Otherwise an older completion can clear the next writer's indicator or its dirty flag.
            try { RunOnUiThread(() => IsSaving = false); }
            finally { _saveGate.Release(); }
        }
    }

    private bool FinishSave(SaveWriteOutcome outcome)
    {
        var saved = outcome.Prepared;
        var original = outcome.RelocatedFromPath ?? saved.Path;
        if (!HasDocument || saved.DocumentVersion != _documentVersion ||
            !string.Equals(original, DocumentPath, StringComparison.OrdinalIgnoreCase))
            return false;
        return CompleteDocumentSave(ApplyRelocatedSave(outcome).Prepared);
    }

    private PreparedDocumentSave? PrepareDocumentSave(bool forCopy = false)
    {
        if (!HasDocument)
        {
            return null;
        }

        if (IsVersionBusy) throw new InvalidOperationException("正在切换本机版本，请稍候再保存。");
        if (IsPdfEditing && !FlushEditDraft()) throw new InvalidDataException(RecognitionMessage);
        var documentPath = DocumentPath;
        FinalizeActiveInkGesture("save");
        // A stroke drawn immediately after Save must not coalesce with ink
        // already in the file. Close the pending batch at the save point.
        FlushPendingHistoryMutation();
        DebugLog.Write($"Saving document: {documentPath}; kind={DocumentKind}");

        if (_isEmbeddedWhiteboardDocument)
        {
            CommitEmbeddedLayer();
            if (_embeddedWhiteboardSnapshot is null)
            {
                return null;
            }

            var parentState = _embeddedWhiteboardSnapshot.Content with
            {
                Layers = DocumentLayers.Select(layer => layer.ToState()).ToArray(),
            };
            if (_embeddedWhiteboardSnapshot.ParentDocumentKind == DocumentKind.Whiteboard)
            {
                return new PreparedDocumentSave(
                    documentPath,
                    _documentVersion,
                    _documentChangeVersion,
                    new WhiteboardDocument(
                        WhiteboardDocument.CurrentFormatVersion,
                        DocumentTitle,
                        _embeddedWhiteboardSnapshot.CanvasWidth,
                        _embeddedWhiteboardSnapshot.CanvasHeight,
                        _embeddedWhiteboardSnapshot.Viewport,
                        parentState,
                        _embeddedWhiteboardSnapshot.Resources,
                        _embeddedWhiteboardSnapshot.Appearance,
                        _embeddedWhiteboardSnapshot.ExpansionRestrictions,
                        _embeddedWhiteboardSnapshot.InitialViewportPending,
                        _embeddedWhiteboardSnapshot.BackgroundOriginX,
                        _embeddedWhiteboardSnapshot.BackgroundOriginY),
                    null,
                    DeleteWhiteboardRecovery: true,
                    RecordWhiteboardRecent: false,
                    RecentPdfDocument: null);
            }

            return new PreparedDocumentSave(
                documentPath,
                _documentVersion,
                _documentChangeVersion,
                null,
                ForPdfWrite(parentState),
                DeleteWhiteboardRecovery: false,
                RecordWhiteboardRecent: false,
                RecentPdfDocument: null,
                Versions: _versions,
                VersionPage: _embeddedWhiteboardSnapshot.CurrentPageNumber,
                VersionPages: _embeddedWhiteboardSnapshot.ParentDocumentKind == DocumentKind.Pdf
                    ? _currentDocument?.PageCount ?? 0 : 0);
        }

        if (IsWhiteboardDocument)
        {
            CaptureLiveWhiteboardViewport();
            if (!forCopy)
            {
                CompactWhiteboardWorldIfNeeded();
                CancelWhiteboardRecoverySave();
            }
            var whiteboard = BuildWhiteboardDocument();
            DebugLog.Write($"Whiteboard save begin: {DescribeWhiteboardDocument(whiteboard)}");
            return new PreparedDocumentSave(
                documentPath,
                _documentVersion,
                _documentChangeVersion,
                whiteboard,
                null,
                DeleteWhiteboardRecovery: true,
                RecordWhiteboardRecent: true,
                RecentPdfDocument: null,
                ContentRevision: _contentRevision);
        }

        return new PreparedDocumentSave(
            documentPath,
            _documentVersion,
            _documentChangeVersion,
            null,
            ForPdfWrite(BuildHandwritingDocumentState()) with { PendingWrite = forCopy ? null : TakeSavePreparation() },
            DeleteWhiteboardRecovery: false,
            RecordWhiteboardRecent: false,
            RecentPdfDocument: _currentDocument,
            Recognition: forCopy ? null : CaptureOcrForSave(),
            ContentRevision: _contentRevision,
            Versions: _versions,
            VersionPage: CurrentPageNumber,
            VersionPages: TotalPages);
    }

    private void WritePreparedDocumentSave(PreparedDocumentSave prepared)
    {
        if (prepared.Whiteboard is { } whiteboard)
        {
            WhiteboardDocument verified;
            if (_whiteboardDocumentService is WhiteboardDocumentService files)
            {
                verified = files.SaveVerified(prepared.Path, whiteboard, EnsureWhiteboardSaveMatches);
            }
            else
            {
                _whiteboardDocumentService.Save(prepared.Path, whiteboard);
                verified = _whiteboardDocumentService.Load(prepared.Path);
                EnsureWhiteboardSaveMatches(whiteboard, verified);
            }
            if (prepared.DeleteWhiteboardRecovery)
            {
                _whiteboardRecoveryService.Delete(prepared.Path);
            }

            var fileInfo = new FileInfo(prepared.Path);
            DebugLog.Write(
                $"Whiteboard save verified: {DescribeWhiteboardDocument(verified)}; " +
                $"bytes={fileInfo.Length}; writeUtc={fileInfo.LastWriteTimeUtc:O}; recoveryDeleted={prepared.DeleteWhiteboardRecovery}");
        }
        else if (prepared.Handwriting is { } handwriting)
        {
            var before = handwriting.FileRevision?.Current;
            var versions = before != null && prepared.Versions is { } session && PathsEqual(session.Path, prepared.Path)
                ? session : null;
            if (versions is { Enabled: true, Journal: { } journal })
                handwriting = handwriting with { VersionWrite = new(versions.Store, journal) };
            handwriting = handwriting with { Progress = _saveProgress };
            _handwritingPersistenceService.SaveEditableState(prepared.Path, handwriting);
            if (before != null && versions != null)
            {
                if (handwriting.VersionWrite != null && _saveProgress is { } active)
                    active.Step = DocumentSaveStep.Versions;
                try
                {
                    versions.Saved(before, handwriting.FileRevision!.Current, prepared.VersionPage, prepared.VersionPages,
                        handwriting.VersionWrite);
                }
                finally
                {
                    if (_saveProgress != null) _saveProgress.Step = DocumentSaveStep.Document;
                }
            }
        }

    }

    private SaveWriteOutcome WritePreparedDocumentSaveWithFallback(PreparedDocumentSave prepared)
    {
        using var recognition = prepared.Recognition;
        var outcome = WriteWithAccessRetry(prepared);
        recognition?.Commit(outcome.Prepared.Path, outcome.Prepared.Versions is { Enabled:true } versions
            ? versions.Journal : null);
        return outcome;
    }

    private SaveWriteOutcome WriteWithAccessRetry(PreparedDocumentSave prepared)
    {
        try
        {
            WritePreparedDocumentSave(prepared);
            return new SaveWriteOutcome(prepared, null);
        }
        catch (Exception exception)
        {
            if (!IsDocumentWriteAccessFailure(exception))
            {
                throw;
            }

            // 只是“只读”属性时，清除属性后原地重试，不打扰用户、也不产生副本。
            if (TryClearReadOnlyAttribute(prepared.Path))
            {
                try
                {
                    WritePreparedDocumentSave(prepared);
                    return new SaveWriteOutcome(prepared, null);
                }
                catch (Exception retryException) when (IsDocumentWriteAccessFailure(retryException))
                {
                    DebugLog.WriteException(
                        $"Save is still denied after clearing the read-only attribute: {prepared.Path}",
                        retryException);
                }
            }

            if (InaccessibleDocumentRelocator is null)
            {
                throw;
            }

            var relocatedPath = TryRelocateInaccessibleDocument(prepared.Path);
            if (string.IsNullOrWhiteSpace(relocatedPath) ||
                PathsEqual(relocatedPath, prepared.Path))
            {
                throw;
            }

            // File.Copy 会保留源文件的只读属性；副本必须可写才能继续保存。
            TryClearReadOnlyAttribute(relocatedPath);
            var relocated = prepared with { Path = relocatedPath };
            if (relocated.Whiteboard is { } whiteboard)
            {
                // 文档库导入会按文件名校正白板标题，重试写入时保持一致。
                relocated = relocated with
                {
                    Whiteboard = whiteboard with
                    {
                        Title = Path.GetFileNameWithoutExtension(relocatedPath),
                    },
                };
            }

            DebugLog.Write(
                $"Save target is not writable; relocated document: {prepared.Path} -> {relocatedPath}");
            WritePreparedDocumentSave(relocated);
            if (prepared.DeleteWhiteboardRecovery)
            {
                // 旧路径的恢复快照已写进副本，不再需要留在原路径下。
                _whiteboardRecoveryService.Delete(prepared.Path);
            }

            return new SaveWriteOutcome(relocated, prepared.Path);
        }
    }

    private string? TryRelocateInaccessibleDocument(string sourcePath)
    {
        try
        {
            return InaccessibleDocumentRelocator?.Invoke(sourcePath);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Relocating unwritable document failed: {sourcePath}", exception);
            return null;
        }
    }

    private static bool IsDocumentWriteAccessFailure(Exception exception)
    {
        if (exception is UnauthorizedAccessException)
        {
            return true;
        }

        if (exception is not IOException)
        {
            return false;
        }

        // Win32: 5 = access denied, 32 = sharing violation, 33 = lock violation.
        return (exception.HResult & 0xFFFF) is 5 or 32 or 33;
    }

    private static bool TryClearReadOnlyAttribute(string documentPath)
    {
        try
        {
            var attributes = File.GetAttributes(documentPath);
            if ((attributes & FileAttributes.ReadOnly) == 0)
            {
                return false;
            }

            File.SetAttributes(documentPath, attributes & ~FileAttributes.ReadOnly);
            DebugLog.Write($"Cleared the read-only attribute before saving: {documentPath}");
            return true;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Clearing the read-only attribute failed: {documentPath}", exception);
            return false;
        }
    }

    private static bool PathsEqual(string left, string right)
        => string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);

    private SaveWriteOutcome ApplyRelocatedSave(SaveWriteOutcome outcome)
    {
        if (outcome.RelocatedFromPath is not { } previousPath)
        {
            return outcome;
        }

        var currentPath = outcome.Prepared.Path;
        ApplyRelocatedDocumentIdentity(previousPath, currentPath);

        var prepared = outcome.Prepared;
        if (prepared.RecentPdfDocument is not null && _currentDocument is not null)
        {
            prepared = prepared with { RecentPdfDocument = _currentDocument };
        }

        return outcome with { Prepared = prepared };
    }

    private void ApplyRelocatedDocumentIdentity(string previousPath, string currentPath)
    {
        var title = Path.GetFileNameWithoutExtension(currentPath);
        DebugLog.Write($"Document relocated: {previousPath} -> {currentPath}");
        _recentDocumentsService.ReplaceDocumentPath(previousPath, currentPath, title);
        DocumentPath = currentPath;
        DocumentTitle = title;
        _currentDocument = _currentDocument is null
            ? null
            : _currentDocument with { FilePath = currentPath, Title = title };

        try
        {
            DocumentRelocatedCallback?.Invoke(previousPath, currentPath);
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Document relocation notification failed", exception);
        }
    }

    private bool CompleteDocumentSave(PreparedDocumentSave prepared)
    {
        if (prepared.RecordWhiteboardRecent && prepared.Whiteboard is not null)
        {
            _recentDocumentsService.RecordOpened(prepared.Path, prepared.Whiteboard.Title);
        }
        else if (prepared.RecentPdfDocument is not null)
        {
            _recentDocumentsService.RecordOpened(prepared.RecentPdfDocument);
        }

        if (_documentVersion != prepared.DocumentVersion ||
            !string.Equals(DocumentPath, prepared.Path, StringComparison.OrdinalIgnoreCase)) return false;
        if (prepared.ContentRevision is { } saved && !_isEmbeddedWhiteboardDocument)
        {
            _savedContentRevision = saved;
            HasUnsavedChanges = _contentRevision != saved;
        }
        if (_documentChangeVersion == prepared.ChangeVersion)
        {
            ClearUnsavedChanges();
            if (_isEmbeddedWhiteboardDocument && _parentHistory != null) _parentHistory.SavedInLayer = true;
            if (prepared.Handwriting != null && IsPdfDocument)
            {
                if (_ocrCachePath != null && !string.Equals(_ocrCachePath, DocumentPath, StringComparison.OrdinalIgnoreCase))
                {
                    ResetOcrCache();
                    BeginOcrRestore();
                }
                else if (RememberOcrResults || _openingOcr != null) ObserveSavedOcr(prepared.Recognition);
            }
        }

        if (prepared.Handwriting != null && IsPdfDocument) ObserveSavedAgainList();
        if (prepared.Handwriting != null) CompleteVersionSave(prepared);
        return true;
    }

    public void SaveRecoverySnapshotNow()
    {
        if (!IsWhiteboardDocument || _isEmbeddedWhiteboardDocument || !HasDocument)
        {
            return;
        }

        try
        {
            FinalizeActiveInkGesture("recovery snapshot");
            if (!HasUnsavedChanges)
            {
                return;
            }
            CaptureLiveWhiteboardViewport();
            // ?ر?/???????񳡾?????ͬ?????̣????̿????????˳?????
            // ?????????̨????д?벢?????ȵ????ó?բ?š?
            _whiteboardRecoverySaveGate.Wait(TimeSpan.FromMilliseconds(500));
            try
            {
                _whiteboardRecoveryService.Save(DocumentPath, BuildWhiteboardDocument());
                DebugLog.Write($"Whiteboard recovery snapshot saved: {DocumentPath}");
            }
            finally
            {
                _whiteboardRecoverySaveGate.Release();
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException($"Whiteboard recovery save failed: {DocumentPath}", exception);
        }
    }

    private void SaveRecoverySnapshot()
    {
        if (!IsWhiteboardDocument || _isEmbeddedWhiteboardDocument || !HasDocument || !HasUnsavedChanges)
        {
            return;
        }

        // ?ĵ?ģ?͹??????ʼ? ISF ???룩?????? UI ?̣߳????л??? 1MB ???ļ?д??
        // ?ŵ???̨??????ͣ?ʺ????ĵ?д??ѽ??濨ס??
        var document = BuildWhiteboardDocument();
        var documentPath = DocumentPath;
        var documentVersion = _documentVersion;
        _ = Task.Run(async () =>
        {
            await _whiteboardRecoverySaveGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_documentVersion != documentVersion ||
                    !string.Equals(DocumentPath, documentPath, StringComparison.OrdinalIgnoreCase))
                {
                    // ?Ŷ??ڼ??????ֱ??ˣ????????µĿ??գ?????????ݸ????????ݡ?
                    return;
                }

                _whiteboardRecoveryService.Save(documentPath, document);
                DebugLog.Write($"Whiteboard recovery snapshot saved: {documentPath}");
            }
            catch (Exception exception)
            {
                DebugLog.WriteException($"Whiteboard recovery save failed: {documentPath}", exception);
            }
            finally
            {
                _whiteboardRecoverySaveGate.Release();
            }
        });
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
            InitialViewportPending: false,
            BackgroundOriginX: _whiteboardBackgroundOriginX,
            BackgroundOriginY: _whiteboardBackgroundOriginY);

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
        Require(SameDouble(expected.Viewport.OffsetX, actual.Viewport.OffsetX), "视图坐标 X");
        Require(SameDouble(expected.Viewport.OffsetY, actual.Viewport.OffsetY), "视图坐标 Y");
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
            Require(expectedPage.Strokes.Count == actualPage.Strokes.Count, $"第 {expectedPage.PageNumber} 页笔迹数");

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
                    if (!SameDouble(expectedPoint.X, actualPoint.X) ||
                        !SameDouble(expectedPoint.Y, actualPoint.Y) ||
                        !SameDouble(expectedPoint.Pressure, actualPoint.Pressure) ||
                        !SameDouble(expectedPoint.TimestampMs, actualPoint.TimestampMs))
                        Require(false, $"{fieldPrefix}第 {pointIndex + 1} 个点");
                }
            }
        }

        Require(SequenceEqual(expected.Content.Comments, actual.Content.Comments), "批注");
        Require(SequenceEqual(expected.Content.Shapes, actual.Content.Shapes), "图形");
        Require(SequenceEqual(expected.Content.Images, actual.Content.Images), "图片");
        Require(SequenceEqual(expected.Resources, actual.Resources), "图片资源");
        Require(Equals(expected.Appearance, actual.Appearance), "外观");
        Require(Equals(expected.ExpansionRestrictions, actual.ExpansionRestrictions), "扩展限制");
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

        var openVersion = ++_deferredOpenVersion;
        AdvanceDocumentVersion();
        try
        {
            if (IsWhiteboardPath(fullPath))
            {
                var whiteboard = await Task.Run(() => _whiteboardDocumentService.Load(fullPath)).ConfigureAwait(false);
                RunOnUiThread(() =>
                {
                    if (openVersion == _deferredOpenVersion) ApplyWhiteboardDocument(fullPath, whiteboard);
                });
                return;
            }

            // Read the optional attachment in parallel with page metadata. Publish
            // a single complete set of editing collections; no late replacement can
            // drop a stroke made while an annotated PDF is opening.
            await OcrResultCache.BeforeReopenAsync(fullPath).ConfigureAwait(false);
            if (openVersion != _deferredOpenVersion) return;
            var documentTask = Task.Run(() => _documentService.LoadDocument(fullPath));
            var stateTask = deferEditableState ? Task.Run(() => ReadEditableStateIfAvailable(fullPath)) : null;
            var document = await documentTask.ConfigureAwait(false);
            var state = stateTask is null ? null : await stateTask.ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                if (openVersion != _deferredOpenVersion) return;
                ApplyDocument(document, skipEditableStateLoad: deferEditableState,
                    skipThumbnailRefresh: deferThumbnailRefresh, editableState: state);
                if (deferThumbnailRefresh && ReferenceEquals(document, _currentDocument))
                {
                    StartThumbnailRefresh(document);
                }
            });
        }
        catch (Exception exception)
        {
            RunOnUiThread(() =>
            {
                if (openVersion != _deferredOpenVersion) return;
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

        var documentPath = DocumentPath;
        var state = ForPdfWrite(BuildHandwritingDocumentState());
        var previous = _pdfRevision?.Current;
        try
        {
            _handwritingPersistenceService.MergeIntoPdf(documentPath, state);
        }
        catch (Exception exception) when (
            IsDocumentWriteAccessFailure(exception) &&
            InaccessibleDocumentRelocator is not null)
        {
            var relocatedPath = TryRelocateInaccessibleDocument(documentPath);
            if (string.IsNullOrWhiteSpace(relocatedPath) || PathsEqual(relocatedPath, documentPath))
            {
                throw;
            }

            _handwritingPersistenceService.MergeIntoPdf(relocatedPath, state);
            ApplyRelocatedDocumentIdentity(documentPath, relocatedPath);
            documentPath = relocatedPath;
        }

        if (_versions is { } versions && PathsEqual(versions.Path, documentPath) &&
            previous != null && _pdfRevision is { } revision)
            versions.Saved(previous, revision.Current, CurrentPageNumber, TotalPages);
        OpenDocument(documentPath);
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
        copy.InaccessibleDocumentRelocator = InaccessibleDocumentRelocator;
        copy.DocumentRelocatedCallback = DocumentRelocatedCallback;
        copy.GoHomeCommand = GoHomeCommand;
        return copy;
    }

    public void RecordCurrentDocumentClosed()
    {
        if (IsOcrBusy && RememberOcrResults) _ = SaveOcrSnapshot();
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
        if (IsPageOperationInProgress || IsVersionBusy)
        {
            Notice("请等待页面或版本操作完成后再关闭。");
            return false;
        }
        if (!HasDocument)
        {
            return true;
        }

        if (_isEmbeddedWhiteboardDocument)
        {
            ExitEmbeddedWhiteboard();
        }

        if (_closePersistenceCompleted)
        {
            DebugLog.Write($"TryCloseDocument already prepared: {DocumentPath}");
            return true;
        }

        FinalizeActiveInkGesture("close");
        DebugLog.Write(
            $"TryCloseDocument: {DocumentPath}; dirty={HasUnsavedChanges}");

        if (!HasUnsavedChanges)
        {
            if (IsPdfDocument && !ForgetMyDraftOnClose()) return false;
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
            if (IsPdfDocument && !ForgetMyDraftOnClose()) return false;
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

    private HandwritingDocumentState BuildHandwritingDocumentState(bool includeLayers = true)
    {
        // PDF 的页数由文档本身决定，连续页初始化会为每一页建空集合；
        // 保存时只写真正有内容的页即可。白板没有 PDF 页数可依赖，空页
        // 也必须保留，否则“加页但未书写”的页在重新打开后会丢失。
        var contentPageNumbers = new HashSet<int>();
        foreach (var page in _pageInkStrokes.Where(item => item.Value.Count > 0))
        {
            contentPageNumbers.Add(page.Key);
        }

        foreach (var page in _pageCommentAnnotations.Where(item => item.Value.Count > 0))
        {
            contentPageNumbers.Add(page.Key);
        }

        foreach (var page in _pageShapeAnnotations.Where(item => item.Value.Count > 0))
        {
            contentPageNumbers.Add(page.Key);
        }

        foreach (var page in _pageImageAnnotations.Where(item => item.Value.Count > 0))
        {
            contentPageNumbers.Add(page.Key);
        }

        var pageNumbers = _pageInkStrokes.Keys
            .Concat(_pageCommentAnnotations.Keys)
            .Concat(_pageShapeAnnotations.Keys)
            .Concat(_pageImageAnnotations.Keys)
            .Distinct()
            .Where(pageNumber => IsWhiteboardDocument || contentPageNumbers.Contains(pageNumber))
            .OrderBy(pageNumber => pageNumber);

        var pages = pageNumbers
            .Select(pageNumber =>
            {
                _pageInkStrokes.TryGetValue(pageNumber, out var pageStrokes);
                var (layoutWidth, layoutHeight) = TryGetDocumentPageLayoutMetrics(pageNumber, out var documentLayoutWidth, out var documentLayoutHeight)
                    ? (documentLayoutWidth, documentLayoutHeight)
                    : TryGetPageLayoutMetrics(pageNumber, out var cachedLayoutWidth, out var cachedLayoutHeight)
                        ? (cachedLayoutWidth, cachedLayoutHeight)
                        : (0d, 0d);
                return InkSnapshotCache.Capture(pageStrokes, pageNumber, layoutWidth, layoutHeight);
            })
            .ToArray();

        var comments = _pageCommentAnnotations
            .OrderBy(item => item.Key)
            .SelectMany(item => item.Value.Select(ToCommentState))
            .ToArray();

        var layers = includeLayers
            ? DocumentLayers.Select(layer => layer.ToState()).ToArray()
            : Array.Empty<HandwritingLayerState>();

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

        return new HandwritingDocumentState(DocumentPath, pages, comments, shapes, images, layers,
            IsPdfDocument && _studio.HasContent ? _studio : null)
        {
            PictureAssets = IsPdfDocument ? _pageImageAnnotations.Values.SelectMany(items => items)
                .Where(i=>i.Image is BitmapSource).GroupBy(i=>i.ImageId).ToDictionary(g=>g.Key,
                    g=>(BitmapSource)g.First().Image!) : null
        };
    }

    private static HandwritingCommentState ToCommentState(CommentAnnotationViewModel comment)
        => new(
            comment.PageNumber,
            comment.BaseX,
            comment.BaseY,
            comment.Text ?? string.Empty,
            comment.BorderColor,
            comment.FillColor,
            comment.BorderThickness,
            comment.Id,
            comment.Kind,
            comment.LayerId,
            comment.MarkerColor,
            comment.BorderColor,
            comment.FillColor,
            comment.TextColor,
            comment.CardWidth,
            comment.CardMinHeight,
            comment.CardPadding,
            comment.CardCornerRadius,
            comment.FontSize,
            comment.ShowHoverPreview,
            comment.MarkerSize,
            comment.MarkerCornerRadius,
            comment.MarkerPadding,
            comment.BoundaryRadius);

    // Switching tools does not change the palette. Leave the other WPF item
    // containers (and their icon templates) in place instead of clearing the bar.
    private void UpdateToolbarSelection()
    {
        var selected = DisplayedTool;
        var settings = ToolbarEntries.FirstOrDefault(item => item.IsSettingsButton);
        if (settings is null || !ToolbarEntries.Any(item => !item.IsSettingsButton && item.Tool == selected))
        {
            RebuildToolbarEntries();
            return;
        }
        if (settings.Tool == selected) return;
        ToolbarEntries.Remove(settings);
        int target = 0;
        for (var i = 0; i < ToolbarEntries.Count; i++)
        {
            var item = ToolbarEntries[i];
            var active = item.Tool == selected;
            if (active) target = i;
            if (item.IsSelected != active)
                ToolbarEntries[i] = item with { IsSelected = active };
        }
        ToolbarEntries.Insert(target + 1, new EditorToolbarEntryViewModel(selected, true, false)
        {
            ToolIconBrush = ToolbarEntries[target].ToolIconBrush
        });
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
        // ?Ż?Ĭ?ϴ?ϸ??2.5 ?? 3.0??????Ȼ????д??ϸ??
        // ?ֱʹر?ƽ????????ʴ?ԭʼ?ʸУ????????߱???ƽ??
        _toolSettings[EditorToolKind.Select] = new EditorToolSettingsViewModel(EditorToolKind.Select, Colors.Black, 3.0, 1.0, true);
        _toolSettings[EditorToolKind.Pen] = new EditorToolSettingsViewModel(EditorToolKind.Pen, Color.FromRgb(17, 24, 39), 3.0, 1.0, true, penTipHighlightEnabled: true);
        _toolSettings[EditorToolKind.Highlighter] = new EditorToolSettingsViewModel(EditorToolKind.Highlighter, Color.FromRgb(250, 204, 21), 16, 0.28, true);
        _toolSettings[EditorToolKind.Eraser] = new EditorToolSettingsViewModel(EditorToolKind.Eraser, Colors.White, 14, 1.0, false);
        _toolSettings[EditorToolKind.Shape] = new EditorToolSettingsViewModel(EditorToolKind.Shape, Color.FromRgb(37, 99, 235), 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Lasso] = new EditorToolSettingsViewModel(EditorToolKind.Lasso, Colors.Black, 2.5, 1.0, true);
        _toolSettings[EditorToolKind.Comment] = new EditorToolSettingsViewModel(EditorToolKind.Comment, Color.FromRgb(37, 99, 235), 2.5, 1.0, true);
        foreach (var settings in _toolSettings.Values)
        {
            settings.PropertyChanged += (_, change) =>
            {
                if (ReferenceEquals(settings, ActiveToolSettings) || settings.Tool == SelectedTool)
                {
                    ApplyCurrentToolSettingsToWorkspace();
                }
                if (change.PropertyName == nameof(EditorToolSettingsViewModel.Thickness))
                {
                    // Changing width doesn't change either toolbar icon's colour.
                    if (!_loadingToolSettings) _thicknessChanged = true;
                    SaveToolSettings(queueWrite: RemotePenMode.Enabled);
                    return;
                }
                if (settings.Tool == EditorToolKind.Pen)
                {
                    RaisePropertyChanged(nameof(IsPenTipHighlightEnabled));
                    RaisePropertyChanged(nameof(PenTipHighlightMode));
                    RaisePropertyChanged(nameof(PenTipMinimumSize));
                }
                if (settings.Tool is EditorToolKind.Pen or EditorToolKind.Highlighter)
                {
                    RaisePropertyChanged(nameof(EraserHitDiameter));
                    RaisePropertyChanged(nameof(PenToolIconBrush));
                    RaisePropertyChanged(nameof(HighlighterToolIconBrush));
                    RebuildToolbarEntries();
                }
                if (settings.Tool == EditorToolKind.Comment)
                {
                    RaisePropertyChanged(nameof(IsCommentHoverPreviewEnabled));
                    ApplyCommentSettingsToWorkspace();
                }
                SaveToolSettings();
            };
        }

        ActiveToolSettings = ResolveToolSettings(SelectedTool);
    }

    // Already-open tabs can otherwise overwrite newer slots with their old
    // snapshot on the next unrelated tool change. Keep tab-local tools intact.
    internal void ShareThicknessPresets(IEnumerable<EditorViewModel> editors)
    {
        if (!_thicknessChanged || _toolSettingsStore is not ToolSettingsStore local) return;
        _thicknessChanged = false;
        var widths = _toolSettings.Values.Where(s => s.HasThickness)
            .ToDictionary(s => s.Tool.ToString(), s => new ToolSettingsEntry
            {
                Thickness = s.Thickness, ActiveThicknessPreset = s.ActiveThicknessPreset,
                ThicknessPresets = s.ThicknessPresets.Select(p => p.Value).ToArray()
            });
        foreach (var editor in editors)
            if (editor != this && editor._toolSettingsStore is ToolSettingsStore other && local.SharesProfileWith(other))
                editor.ImportThicknessPresets(widths);
    }

    internal void ImportThicknessPresets(IReadOnlyDictionary<string, ToolSettingsEntry> widths)
    {
        _loadingToolSettings = true;
        try
        {
            foreach (var settings in _toolSettings.Values)
            {
                if (!settings.HasThickness || !widths.TryGetValue(settings.Tool.ToString(), out var entry) ||
                    entry?.ThicknessPresets is not { Length: 4 } values || entry.ActiveThicknessPreset is not (>= 0 and < 4) ||
                    values.Any(v => v is < 0.5 or > 24 || !double.IsFinite(v))) continue;
                var index = entry.ActiveThicknessPreset.Value;
                settings.RestoreThickness(values[index], values, index);
            }
        }
        finally { _loadingToolSettings = false; }
    }

    private void SaveToolSettings()
        => SaveToolSettings(queueWrite: false);

    private void SaveToolSettings(bool queueWrite)
    {
        if (_loadingToolSettings) return;
        try
        {
            var snapshot = new ToolSettingsSnapshot
            {
                SelectedTool = PersistentTool.ToString(),
                HoldToShapeEnabled = HoldToShapeEnabled,
                HoldToShapeDwellMilliseconds = HoldToShapeDwellMilliseconds,
            };

            foreach (var (kind, settings) in _toolSettings)
            {
                snapshot.ToolSettings[kind.ToString()] = new ToolSettingsEntry
                {
                    Red = settings.Red,
                    Green = settings.Green,
                    Blue = settings.Blue,
                    Thickness = settings.Thickness,
                    ThicknessPresets = settings.HasThickness ? settings.ThicknessPresets.Select(p => p.Value).ToArray() : null,
                    ActiveThicknessPreset = settings.HasThickness ? settings.ActiveThicknessPreset : null,
                    Opacity = settings.Opacity,
                    SmoothLines = settings.SmoothLines,
                    PenTipHighlightEnabled = settings.PenTipHighlightEnabled,
                    PenTipHighlightMode = settings.TipHighlightMode.ToString(),
                    PenTipMinimumSize = settings.PenTipMinimumSize,
                    CommentBorderRed = settings.CommentBorderColor.R,
                    CommentBorderGreen = settings.CommentBorderColor.G,
                    CommentBorderBlue = settings.CommentBorderColor.B,
                    CommentFillRed = settings.CommentFillColor.R,
                    CommentFillGreen = settings.CommentFillColor.G,
                    CommentFillBlue = settings.CommentFillColor.B,
                    CommentTextRed = settings.CommentTextColor.R,
                    CommentTextGreen = settings.CommentTextColor.G,
                    CommentTextBlue = settings.CommentTextColor.B,
                    CommentBorderThickness = settings.CommentBorderThickness,
                    CommentCardWidth = settings.CommentCardWidth,
                    CommentCardMinHeight = settings.CommentCardMinHeight,
                    CommentCardPadding = settings.CommentCardPadding,
                    CommentCardCornerRadius = settings.CommentCardCornerRadius,
                    CommentFontSize = settings.CommentFontSize,
                    CommentShowHoverPreview = settings.CommentShowHoverPreview,
                    CommentMarkerSize = settings.CommentMarkerSize,
                    CommentMarkerCornerRadius = settings.CommentMarkerCornerRadius,
                    CommentMarkerPadding = settings.CommentMarkerPadding,
                    CommentBoundaryRadius = settings.CommentBoundaryRadius,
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

            snapshot.PenButtonBindings = PenSettings.Export();
            snapshot.PenDoubleTapShortcut = PenSettings.DoubleTapShortcutText;
            snapshot.PenSqueezeShortcut = PenSettings.SqueezeShortcutText;
            snapshot.CommentPresets = CommentPresets.ToList();

            if (queueWrite && _toolSettingsStore is ToolSettingsStore local)
                local.Save(snapshot, queueWrite: true);
            else
                _toolSettingsStore.Save(snapshot);
        }
        catch (Exception exception)
        {
            // ????ʧ?ܱ????׷?٣??????á???????ѡ???ˡ?ʵ??û???̡???Ĭ??????
            DebugLog.WriteException("Tool settings save failed", exception);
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

                // ֱд?ֶ??ƹ??? setter?????ﲹ??ȫ??????֪ͨ???ؽ???????????????ͼ
                // ??Ribbon ????/????????????ͣ???ڹ???ʱ??ֵ?????֡?ʵ??ѡȡ???ʸ???????
                // SelectedTool ????һ??????????д??/????ҳ??д??? SelectedTool DP
                // ֱ?Ӱ?????©?????ñʼ???ͣ????Ĭ?Ϲ????ϡ???????Ϊ??????????ʾ?ʡ?
                // ʵ?????ȴ??????/???????߹???????
                RaisePropertyChanged(nameof(SelectedTool));
                RaisePropertyChanged(nameof(InputTool));
                RaisePropertyChanged(nameof(DisplayedTool));
                RebuildToolbarEntries();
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
                settings.RestoreThickness(entry.Thickness, entry.ThicknessPresets, entry.ActiveThicknessPreset);
                settings.Opacity = entry.Opacity;
                settings.SmoothLines = entry.SmoothLines;
                settings.PenTipHighlightEnabled = entry.PenTipHighlightEnabled;
                if (Enum.TryParse<Editor.Core.TipHighlightMode>(entry.PenTipHighlightMode, ignoreCase: true, out var tipHighlightMode))
                {
                    settings.TipHighlightMode = tipHighlightMode;
                }

                if (entry.PenTipMinimumSize > 0)
                {
                    settings.PenTipMinimumSize = entry.PenTipMinimumSize;
                }
                if (entry.CommentBorderRed.HasValue && entry.CommentBorderGreen.HasValue && entry.CommentBorderBlue.HasValue)
                {
                    settings.CommentBorderColor = Color.FromRgb(entry.CommentBorderRed.Value, entry.CommentBorderGreen.Value, entry.CommentBorderBlue.Value);
                }
                if (entry.CommentFillRed.HasValue && entry.CommentFillGreen.HasValue && entry.CommentFillBlue.HasValue)
                {
                    settings.CommentFillColor = Color.FromRgb(entry.CommentFillRed.Value, entry.CommentFillGreen.Value, entry.CommentFillBlue.Value);
                }
                if (entry.CommentTextRed.HasValue && entry.CommentTextGreen.HasValue && entry.CommentTextBlue.HasValue)
                {
                    settings.CommentTextColor = Color.FromRgb(entry.CommentTextRed.Value, entry.CommentTextGreen.Value, entry.CommentTextBlue.Value);
                }
                if (entry.CommentBorderThickness > 0) settings.CommentBorderThickness = entry.CommentBorderThickness;
                if (entry.CommentCardWidth is > 0) settings.CommentCardWidth = entry.CommentCardWidth.Value;
                if (entry.CommentCardMinHeight is > 0) settings.CommentCardMinHeight = entry.CommentCardMinHeight.Value;
                if (entry.CommentCardPadding is > 0) settings.CommentCardPadding = entry.CommentCardPadding.Value;
                if (entry.CommentCardCornerRadius is >= 0) settings.CommentCardCornerRadius = entry.CommentCardCornerRadius.Value;
                if (entry.CommentFontSize is > 0) settings.CommentFontSize = entry.CommentFontSize.Value;
                if (entry.CommentShowHoverPreview.HasValue) settings.CommentShowHoverPreview = entry.CommentShowHoverPreview.Value;
                if (entry.CommentMarkerSize is > 0) settings.CommentMarkerSize = entry.CommentMarkerSize.Value;
                if (entry.CommentMarkerCornerRadius is >= 0) settings.CommentMarkerCornerRadius = entry.CommentMarkerCornerRadius.Value;
                if (entry.CommentMarkerPadding is >= 0) settings.CommentMarkerPadding = entry.CommentMarkerPadding.Value;
                if (entry.CommentBoundaryRadius is >= 0) settings.CommentBoundaryRadius = entry.CommentBoundaryRadius.Value;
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

            PenSettings.Import(snapshot.PenButtonBindings);
            PenSettings.ImportShortcuts(snapshot.PenDoubleTapShortcut, snapshot.PenSqueezeShortcut);

            CommentPresets.Clear();
            foreach (var preset in snapshot.CommentPresets)
            {
                if (!string.IsNullOrWhiteSpace(preset.Name))
                {
                    CommentPresets.Add(preset);
                }
            }
            RaisePropertyChanged(nameof(CommentPresets));

            _holdToShapeEnabled = snapshot.HoldToShapeEnabled;
            _holdToShapeDwellMilliseconds = Math.Clamp(snapshot.HoldToShapeDwellMilliseconds, 250, 900);
            RaisePropertyChanged(nameof(HoldToShapeEnabled));
            RaisePropertyChanged(nameof(HoldToShapeDwellMilliseconds));

            ActiveToolSettings = ResolveToolSettings(_selectedTool);
            ApplyCurrentToolSettingsToWorkspace();
        }
        catch (Exception exception)
        {
            // ??????ʱ????ϱ༭????????????????¿??????־??
            DebugLog.WriteException("Tool settings load failed", exception);
        }
    }

    private EditorToolSettingsViewModel ResolveToolSettings(EditorToolKind tool)
    {
        if (_toolSettings.TryGetValue(tool, out var settings))
        {
            return settings;
        }

        var fallback = new EditorToolSettingsViewModel(tool, Colors.Black, 3.0, 1.0, true);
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
            // 圆形笔尖在斜线/曲线上边缘更连续；默认矩形笔尖会产生阶梯状锯齿。
            StylusTip = StylusTip.Ellipse,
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

    private void ApplyCommentSettingsToWorkspace()
    {
        var settings = ResolveToolSettings(EditorToolKind.Comment);
        foreach (var comment in _pageCommentAnnotations.Values.SelectMany(items => items))
        {
            comment.ApplySettings(settings);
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

    private void ApplyDocument(PdfDocumentInfo document, bool skipEditableStateLoad = false,
        bool skipThumbnailRefresh = false, HandwritingDocumentState? editableState = null,
        PdfFileRevision? localDisk = null, int startPage = 1)
    {
        AdvanceDocumentVersion();
        CancelContinuousScaleRefreshDebounce();
        CancelContinuousPagesRefresh();
        CancelCurrentPageRefresh();
        CancelThumbnailRefresh();
        ClearPageImageCache();
        if (_textSelectionService is PdfTextSelectionService previous) previous.Invalidate(_currentDocument?.EngineDocument);
        // The shell reuses its first editor after the last tab was closed.
        // A close decision belongs to the old tab only. Inheriting it would
        // reject an immediate Ctrl+Z on the newly reopened PDF.
        _closePersistenceCompleted = false;
        _discardWhiteboardRecoveryOnClose = false;
        CopiedPageNumber = 0;
        _currentDocument = document;
        _pdfRevision = localDisk ?? (document.EngineDocument is { } source ? new(source.Content,
            source.CheckedWriteRestrictions && !source.IsWriteProtected ? source.PageCount : 0) : null);
        DocumentKind = DocumentKind.Pdf;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        DocumentLayers.Clear();
        _pageLayoutMetrics.Clear();
        _pageDocumentLayoutMetrics.Clear();
        ReleaseTextSession();
        _pageHasNativeText.Clear();
        _whiteboardBackgroundOriginX = 0;
        _whiteboardBackgroundOriginY = 0;
        _pageTextSelections.Clear();
        DetachDocumentTracking();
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
        SetCurrentPageSize(0, 0);
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        TotalPages = document.PageCount;
        CurrentPageNumber = 0;
        RebuildThumbnails();
        SeedPageLayoutMetrics(document);
        if (!skipEditableStateLoad)
        {
            editableState = ReadEditableStateIfAvailable(document.FilePath);
        }
        if (editableState is not null)
        {
            try
            {
                ApplyEditableState(editableState);
                if (localDisk == null && _pdfRevision is not null && document.EngineDocument?.IsWriteProtected == false &&
                    _handwritingPersistenceService is PdfHandwritingPersistenceService)
                    PdfHandwritingPersistenceService.RecordOpened(_pdfRevision, editableState);
            }
            catch (Exception exception)
            {
                if (localDisk != null) throw;
                DebugLog.WriteException("Editable state restore failed", exception);
            }
        }

        // 打开 PDF 时还原进入白板前记住的 PDF 显示模式（默认连续页）。
        if (_pdfPageDisplayModeBeforeWhiteboard is { } restoredDisplayMode)
        {
            _pdfPageDisplayModeBeforeWhiteboard = null;
            if (PageDisplayMode != restoredDisplayMode)
            {
                PageDisplayMode = restoredDisplayMode;
                RaisePropertyChanged(nameof(IsSinglePageMode));
                RaisePropertyChanged(nameof(IsContinuousPageMode));
            }
        }

        if (PageDisplayMode == PageDisplayMode.Continuous)
        {
            InitializeContinuousPages(document);
        }
        else
        {
            ContinuousPages.Clear();
        }
        SelectPage(Math.Clamp(startPage, 1, Math.Max(1, document.PageCount)));
        if (!skipThumbnailRefresh)
        {
            StartThumbnailRefresh(document);
        }
        ClearUnsavedChanges();
        ResetEditorHistory();
        if (localDisk == null)
        {
            _recentDocumentsService.RecordOpened(document);
            BeginOcrRestore();
            TrackAgainRevision();
            BeginLocalVersions();
        }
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

        AdvanceDocumentVersion();
        _deferredOpenVersion++;
        CancelThumbnailRefresh();
        CancelCurrentPageRefresh();
        CancelContinuousPagesRefresh();
        ClearPageImageCache();
        _currentDocument = null;
        _pdfRevision = null;
        DocumentKind = DocumentKind.Whiteboard;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _pageDocumentLayoutMetrics.Clear();
        ReleaseTextSession();
        _pageHasNativeText.Clear();
        _pageTextSelections.Clear();
        DetachDocumentTracking();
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
        _whiteboardBackgroundOriginX = document.BackgroundOriginX;
        _whiteboardBackgroundOriginY = document.BackgroundOriginY;
        _whiteboardViewportCoordinateSpaceVersion = Math.Max(1, document.Viewport.CoordinateSpaceVersion);
        _isInitialWhiteboardViewportPending = document.InitialViewportPending;
        WhiteboardAppearance = document.Appearance ?? WhiteboardAppearance.Default;
        _whiteboardExpansionRestrictions = document.ExpansionRestrictions ?? WhiteboardExpansionRestrictions.None;
        PageFitScale = 1;
        PageZoom = 1;
        SetCurrentPageSize(_whiteboardCanvasWidth, _whiteboardCanvasHeight);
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
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginX));
        RaisePropertyChanged(nameof(WhiteboardBackgroundOriginY));
        RaisePropertyChanged(nameof(IsWhiteboardTopExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardBottomExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardLeftExpansionBlocked));
        RaisePropertyChanged(nameof(IsWhiteboardRightExpansionBlocked));
        RaisePropertyChanged(nameof(IsInitialWhiteboardViewportPending));
        RaiseWorkspaceStatePropertiesChanged();
        ResetEditorHistory();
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
        // ͼ???ǹ?????ɫ??չʾ????ɫ?½??ڵ?Ĭ?Ϻ?ͼ?귭?ף????ֿɱ棻
        // ??ɫ??ӫ??Ƶȣ???????
        var display = ThemeDisplayColor.MapInk(Color.FromRgb(color.R, color.G, color.B), onDarkSurface: true);
        return new SolidColorBrush(display);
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
        _deferredOpenVersion++;
        CancelContinuousScaleRefreshDebounce();
        CancelPageScaleRefreshDebounce();
        CancelThumbnailRefresh();
        CancelCurrentPageRefresh();
        ClearPageImageCache();
        _currentDocument = null;
        _pdfRevision = null;
        DocumentKind = DocumentKind.Pdf;
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        _pageLayoutMetrics.Clear();
        _pageDocumentLayoutMetrics.Clear();
        ReleaseTextSession();
        _pageHasNativeText.Clear();
        _pageTextSelections.Clear();
        DetachDocumentTracking();
        ClearAnnotationSelections();
        CurrentPageInkStrokes = new StrokeCollection();
        CurrentPageCommentAnnotations = new ObservableCollection<CommentAnnotationViewModel>();
        CurrentPageShapeAnnotations = new ObservableCollection<ShapeAnnotationViewModel>();
        DocumentTitle = title;
        DocumentPath = string.Empty;
        IsSampleDocument = false;
        TotalPages = 0;
        CurrentPageNumber = 0;
        SetCurrentPageSize(0, 0);
        CurrentPageHasNativeText = false;
        Thumbnails.Clear();
        ContinuousPages.Clear();
        CancelContinuousPagesRefresh();
        CurrentPageImage = null;
        CurrentPageRenderErrorMessage = string.Empty;
        ClearSelectedTextStateForCurrentPage();
        ClearUnsavedChanges();
        ResetEditorHistory();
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

    private HandwritingDocumentState? ReadEditableStateIfAvailable(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        try
        {
            var state = _handwritingPersistenceService.LoadEditableState(filePath);
            return state.Pages.Count > 0 || state.Comments is { Count: > 0 } ||
                state.Images is { Count: > 0 } || state.Shapes is { Count: > 0 } ||
                state.Layers is { Count: > 0 } || state.TextStudio?.HasContent == true ? state : null;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Editable state load failed", exception);
            return null;
        }
    }

    private void ApplyEditableState(HandwritingDocumentState state, bool replaceLayers = true)
    {
        DetachDocumentTracking(replaceLayers);
        _studio = state.TextStudio ?? PdfStudioState.Empty;
        _activeMarkId = null;
        MarkStateChanged();
        NotifyTextSurface();
        _pageInkStrokes.Clear();
        _pageCommentAnnotations.Clear();
        _pageShapeAnnotations.Clear();
        _pageImageAnnotations.Clear();
        if (replaceLayers)
        {
            DocumentLayers.Clear();
        }
        ClearAnnotationSelections();

        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1)
            {
                continue;
            }

            SetPageLayoutMetrics(pageState.PageNumber, pageState.LayoutWidth, pageState.LayoutHeight);
            var strokes = CreateStrokeCollection(pageState);
            _pageInkStrokes[pageState.PageNumber] = IsWhiteboardDocument
                ? new StrokeCollection(strokes.Select(WhiteboardStroke.Prepare))
                : strokes;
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
                commentState.LayerId,
                commentState.MarkerColor,
                commentState.CardBorderColor,
                commentState.CardFillColor,
                commentState.TextColor,
                commentState.CardWidth,
                commentState.CardMinHeight,
                commentState.CardPadding,
                commentState.CardCornerRadius,
                commentState.FontSize,
                commentState.ShowHoverPreview,
                commentState.MarkerSize,
                commentState.MarkerCornerRadius,
                commentState.MarkerPadding,
                commentState.BoundaryRadius)
            {
                BorderColor = commentState.BorderColor ?? Color.FromRgb(229, 209, 139),
                FillColor = commentState.FillColor ?? Color.FromRgb(255, 253, 244),
                BorderThickness = commentState.BorderThickness > 0 ? commentState.BorderThickness : 3,
            });
        }

        if (replaceLayers)
        {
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

            if (state.PictureAssets?.TryGetValue(imageState.ImageId,out var embedded)==true)
            {
                annotation.SetImageForDisplaySize(embedded,imageState.Width*PageScale,imageState.Height*PageScale);
            }
            else if (Directory.Exists(imageStorageDir) && imageState.ImageId is { Length:>0 and <=128 } &&
                     imageState.ImageId.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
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

        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
    }

    private static StrokeCollection CreateStrokeCollection(HandwritingPageState pageState)
    {
        if (HandwritingInkCodec.TryDecode(pageState.SerializedInk, out var serializedStrokes) &&
            serializedStrokes.Count == GetExpectedSerializedStrokeCount(pageState) &&
            (pageState.SerializedInkPointCount <= 0 ||
             serializedStrokes.Sum(stroke => stroke.StylusPoints.Count) == pageState.SerializedInkPointCount))
        {
            InkSnapshotCache.BindRestored(serializedStrokes, pageState);
            return serializedStrokes;
        }

        return CreateStrokeCollection(pageState.Strokes);
    }

    private static int GetExpectedSerializedStrokeCount(HandwritingPageState pageState)
        => pageState.SerializedInkStrokeCount > 0
            ? pageState.SerializedInkStrokeCount
            : pageState.Strokes.Count;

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
                StylusTip = StylusTip.Ellipse,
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

            // ?ָ??ıʼ??Ǽ?????ɫ???洢ɫ??????ɫ????ʾɫ?????ڱ??水??ӳ?䣬
            // ????/?????л???Զ???棬?????ٰ???ʾɫ???????ݡ?
            Views.Controls.HandwritingLayer.SetStrokeAuthoredColor(restoredStroke, drawingAttributes.Color);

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
        if (_activeRange is not null)
        {
            RefreshTextRange();
            return;
        }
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
        var page = parameter switch { ThumbnailItem thumbnail => thumbnail.PageNumber, int n => n, _ => 0 };
        if (page < 1 || page > TotalPages) return;
        if (page != CurrentPageNumber) ReadingJumpStarting?.Invoke(this, EventArgs.Empty);
        SelectPage(page);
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
        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
        RaiseWorkspaceStatePropertiesChanged();
    }

    private void SetPageZoom(double zoom)
    {
        var maxZoom = Math.Max(0.25, MaxSafePageScale / Math.Max(0.0001, PageFitScale));
        var clamped = Math.Clamp(zoom, 0.25, Math.Min(15.0, maxZoom));
        if (Math.Abs(clamped - PageZoom) < 0.0001)
        {
            return;
        }

        PageZoom = clamped;
    }

    private void RefreshCurrentPageForScaleChange()
    {
        BeginInteractiveZoom();
        RefreshCommentAnnotationDisplays();
        RefreshShapeAnnotationDisplays();
        RefreshImageAnnotationDisplays();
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

        _ = WaitForPageScaleRefreshAsync(cancellationSource.Token);
    }

    private async Task WaitForPageScaleRefreshAsync(CancellationToken token)
    {
        try
        {
            // 缩放停手后稍等再替换位图：连续滚轮/捏合的间隙不会触发中途重渲染，
            // 也减少清晰度瞬间跳变造成的“闪一下”。
            await Task.Delay(260, token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (token.IsCancellationRequested || CurrentPageNumber <= 0 || !HasDocument)
                {
                    return;
                }

                // 缩放过程中位图替换本身就是一次可见的“闪一下”。当前位图的
                // 渲染比例与新比例相差不大时继续复用，只在超过约 25% 时重渲染。
                if (CurrentPageImage is not null)
                {
                    var target = GetPageRenderScale();
                    var current = Math.Max(0.0001, _currentPageImageRenderScale);
                    var ratio = target / current;
                    if (ratio is >= 0.8 and <= 1.25)
                    {
                        EndInteractiveZoom();
                        return;
                    }
                }

                StartCurrentPageRefresh(CurrentPageNumber);
            });
        }
        catch (OperationCanceledException)
        {
        }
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

    private void RefreshCommentAnnotationDisplays()
    {
        var positionScale = IsWhiteboardDocument ? 1.0 : PageScale;
        // Every page shares the same display scale, and continuous mode renders all
        // pages at once, so annotations on pages that are not current must be kept in
        // sync as well. Otherwise their bubbles stay at the previous zoom (or at the
        // uninitialised origin) until the page becomes the current one.
        foreach (var comment in _pageCommentAnnotations.Values.SelectMany(page => page))
        {
            comment.UpdateDisplayPosition(positionScale);
        }
    }

    private void RefreshShapeAnnotationDisplays()
    {
        var scale = IsWhiteboardDocument ? 1.0 : PageScale;
        foreach (var shape in _pageShapeAnnotations.Values.SelectMany(page => page))
        {
            shape.UpdateDisplayBounds(scale);
        }
    }

    private void RefreshImageAnnotationDisplays()
    {
        var scale = IsWhiteboardDocument ? 1.0 : PageScale;
        foreach (var image in _pageImageAnnotations.Values.SelectMany(page => page))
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

    private static bool IsRectangleIntersectingPolygon(Rect rectangle, IReadOnlyList<Point> polygon)
    {
        if (rectangle.IsEmpty || polygon.Count < 3)
        {
            return false;
        }

        var corners = new[]
        {
            new Point(rectangle.Left, rectangle.Top),
            new Point(rectangle.Right, rectangle.Top),
            new Point(rectangle.Right, rectangle.Bottom),
            new Point(rectangle.Left, rectangle.Bottom),
        };

        if (corners.Any(corner => IsPointInsideOrOnPolygon(corner, polygon)) ||
            polygon.Any(rectangle.Contains))
        {
            return true;
        }

        var rectangleEdges = new[]
        {
            (corners[0], corners[1]),
            (corners[1], corners[2]),
            (corners[2], corners[3]),
            (corners[3], corners[0]),
        };

        for (var index = 0; index < polygon.Count; index++)
        {
            var polygonStart = polygon[index];
            var polygonEnd = polygon[(index + 1) % polygon.Count];
            if (rectangleEdges.Any(edge => DoSegmentsIntersect(edge.Item1, edge.Item2, polygonStart, polygonEnd)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPointInsideOrOnPolygon(Point point, IReadOnlyList<Point> polygon)
    {
        if (IsPointInsidePolygon(point, polygon))
        {
            return true;
        }

        for (var index = 0; index < polygon.Count; index++)
        {
            if (IsPointOnSegment(point, polygon[index], polygon[(index + 1) % polygon.Count]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DoSegmentsIntersect(Point firstStart, Point firstEnd, Point secondStart, Point secondEnd)
    {
        const double epsilon = 0.0001;
        var firstOrientation = CrossProduct(firstStart, firstEnd, secondStart);
        var secondOrientation = CrossProduct(firstStart, firstEnd, secondEnd);
        var thirdOrientation = CrossProduct(secondStart, secondEnd, firstStart);
        var fourthOrientation = CrossProduct(secondStart, secondEnd, firstEnd);

        if (Math.Abs(firstOrientation) <= epsilon && IsPointOnSegment(secondStart, firstStart, firstEnd) ||
            Math.Abs(secondOrientation) <= epsilon && IsPointOnSegment(secondEnd, firstStart, firstEnd) ||
            Math.Abs(thirdOrientation) <= epsilon && IsPointOnSegment(firstStart, secondStart, secondEnd) ||
            Math.Abs(fourthOrientation) <= epsilon && IsPointOnSegment(firstEnd, secondStart, secondEnd))
        {
            return true;
        }

        return ((firstOrientation > epsilon && secondOrientation < -epsilon) ||
                (firstOrientation < -epsilon && secondOrientation > epsilon)) &&
               ((thirdOrientation > epsilon && fourthOrientation < -epsilon) ||
                (thirdOrientation < -epsilon && fourthOrientation > epsilon));
    }

    private static bool IsPointOnSegment(Point point, Point segmentStart, Point segmentEnd)
    {
        const double epsilon = 0.0001;
        return Math.Abs(CrossProduct(segmentStart, segmentEnd, point)) <= epsilon &&
               point.X >= Math.Min(segmentStart.X, segmentEnd.X) - epsilon &&
               point.X <= Math.Max(segmentStart.X, segmentEnd.X) + epsilon &&
               point.Y >= Math.Min(segmentStart.Y, segmentEnd.Y) - epsilon &&
               point.Y <= Math.Max(segmentStart.Y, segmentEnd.Y) + epsilon;
    }

    private static double CrossProduct(Point first, Point second, Point third)
        => ((second.X - first.X) * (third.Y - first.Y)) -
           ((second.Y - first.Y) * (third.X - first.X));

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
                        if (!cancellationToken.IsCancellationRequested && versionAtStart == _thumbnailGenerationVersion &&
                            pageNumber > 0 && pageNumber <= Thumbnails.Count && Thumbnails[pageNumber - 1].PageNumber == pageNumber)
                        {
                            Thumbnails[pageNumber - 1].PreviewImage = image;
                            if (IsPageManagerOpen && pageNumber <= PageManagerItems.Count &&
                                PageManagerItems[pageNumber - 1].PageNumber == pageNumber)
                            {
                                PageManagerItems[pageNumber - 1].PreviewImage = image;
                            }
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

        var renderScale = GetPageRenderScale();
        if (TryGetCachedPageImage(pageNumber, renderScale, out var cachedImage))
        {
            CurrentPageRenderErrorMessage = string.Empty;
            _currentPageImageRenderScale = renderScale;
            CurrentPageImage = cachedImage;
            UpdateContinuousPageImage(pageNumber, cachedImage, renderScale);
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
        _currentPageRenderTask = RefreshCurrentPageAsync(_currentDocument, pageNumber, renderScale, versionAtStart, cancellationSource.Token);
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
                    _pageImageCache.Store(CreatePageImageCacheKey(pageNumber, scale), pageImage);
                    _currentPageImageRenderScale = scale;
                    CurrentPageImage = pageImage;
                    UpdateContinuousPageImage(pageNumber, pageImage, scale);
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
                if (!cancellationToken.IsCancellationRequested && versionAtStart == _currentPageRenderVersion &&
                    ReferenceEquals(document, _currentDocument) && pageNumber == CurrentPageNumber)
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

        // λͼ????Ⱦ?ֱ??ʣ?GetPageRenderScale?????ɣ????ư???ߴ???????ͬһ??
        // ??Ⱦ????????ǰ???? PageScale ??Ѱ??????/??С????д???갴?????һ??
        // ????????¼??ؾͻ??????λ?????ܳ?ҳ?档
        var scale = Math.Max(0.0001, _currentPageImageRenderScale);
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
        CancelContinuousPagesRefresh();
        _continuousViewport = default;
        _renderedContinuousPages.Clear();
        var pages = new List<ContinuousPageItemViewModel>(document.PageCount);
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

            foreach (var shape in shapeAnnotations) TrackShapeAnnotation(shape);
            foreach (var image in imageAnnotations) TrackImageAnnotation(image);

            var item = new ContinuousPageItemViewModel(pageNumber, inkStrokes, shapeAnnotations, commentAnnotations, imageAnnotations)
            {
                Thumbnail = pageNumber <= Thumbnails.Count ? Thumbnails[pageNumber - 1] : null,
            };
            if (_pageLayoutMetrics.TryGetValue(pageNumber, out var layout))
            {
                item.LayoutWidth = layout.LayoutWidth;
                item.LayoutHeight = layout.LayoutHeight;
            }

            if (_pageHasNativeText.TryGetValue(pageNumber, out var hasNativeText))
            {
                item.HasNativeText = hasNativeText;
            }

            item.DisplayScale = PageScale;

            pages.Add(item);
        }

        ContinuousPages = new ObservableCollection<ContinuousPageItemViewModel>(pages);
        if (IsContinuousPageMode && CurrentPageNumber > 0) RefreshContinuousPagesAroundCurrent();
    }

    private void ClearContinuousPageHighlights()
    {
        foreach (var page in ContinuousPages)
        {
            page.SelectionHighlights.Clear();
        }
    }

    private void UpdateContinuousPageImage(int pageNumber, ImageSource? pageImage, double renderScale)
    {
        if (pageNumber < 1 || pageNumber > ContinuousPages.Count) return;
        var item = ContinuousPages[pageNumber - 1];
        if (pageImage is null) _renderedContinuousPages.Remove(pageNumber);
        else _renderedContinuousPages.Add(pageNumber);
        item.PageImage = pageImage;
        item.RenderedScale = pageImage is null ? null : renderScale;
        if (_pageLayoutMetrics.TryGetValue(pageNumber, out var layout))
        {
            item.LayoutWidth = layout.LayoutWidth;
            item.LayoutHeight = layout.LayoutHeight;
        }

        if (_pageHasNativeText.TryGetValue(pageNumber, out var hasNativeText))
        {
            item.HasNativeText = hasNativeText;
        }

        item.DisplayScale = PageScale;
    }

    private void RefreshContinuousPageDisplayScale()
    {
        // 切回连续模式会用最新比例重建页面，单页缩放无需刷新隐藏的整份文档。
        if (!IsContinuousPageMode || _currentDocument is null || ContinuousPages.Count == 0)
        {
            return;
        }

        var effectiveScale = PageScale;
        foreach (var page in ContinuousPages)
        {
            page.DisplayScale = effectiveScale;
        }

        DebounceContinuousScaleRefresh();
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

        _ = WaitForContinuousScaleRefreshAsync(cancellationSource.Token);
    }

    private async Task WaitForContinuousScaleRefreshAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(180, token).ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (!token.IsCancellationRequested &&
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
    }

    private void CancelContinuousPagesRefresh()
    {
        _continuousPagesRenderCancellationSource?.Cancel();
        _continuousPagesRenderCancellationSource?.Dispose();
        _continuousPagesRenderCancellationSource = null;
        _continuousRenderTarget = null;
    }

    // At 25% zoom or on short landscape pages several sheets can be on screen.
    // The view supplies a 1-based inclusive range; never use a stale range across a jump.
    internal void SetContinuousViewport(int first, int last)
    {
        if (!IsContinuousPageMode || first < 1 || last < first || last > ContinuousPages.Count ||
            _continuousViewport == (first, last)) return;
        _continuousViewport = (first, last);
        if (CurrentPageNumber >= first && CurrentPageNumber <= last)
        {
            RefreshContinuousPagesAroundCurrent();
        }
    }

    /// <summary>Render only the viewport and nearby pages, in order of distance.</summary>
    public void RefreshContinuousPagesAroundCurrent(bool forceRender = false)
    {
        if (!IsContinuousPageMode || _currentDocument is null || CurrentPageNumber < 1 ||
            CurrentPageNumber > ContinuousPages.Count) return;

        double scale = GetPageRenderScale();
        var center = CurrentPageNumber;
        var (first, last) = center >= _continuousViewport.First && center <= _continuousViewport.Last
            ? _continuousViewport : (center, center);
        var target = (center, CreatePageImageCacheKey(center, scale).ScaleBucket, first, last);
        if (!forceRender && _continuousRenderTarget == target && !_continuousPagesRenderTask.IsCompleted) return;

        CancelContinuousPagesRefresh();
        var cancellation = new CancellationTokenSource();
        _continuousPagesRenderCancellationSource = cancellation;
        _continuousRenderTarget = target;
        _continuousPagesRenderTask = RefreshContinuousPagesAroundAsync(
            _currentDocument, center, first, last, scale, ++_continuousPagesRenderVersion, cancellation.Token);
    }

    private async Task RefreshContinuousPagesAroundAsync(
        PdfDocumentInfo document, int centerPage, int first, int last, double scale, int version, CancellationToken token)
    {
        bool IsStale() => token.IsCancellationRequested || version != _continuousPagesRenderVersion ||
                          !ReferenceEquals(document, _currentDocument) || !IsContinuousPageMode;
        try
        {
            var pages = PagePreviewPlan.Schedule(centerPage, first, last, ContinuousPages.Count, number =>
            {
                var item = ContinuousPages[number - 1];
                return PagePreviewPlan.For(item.LayoutWidth, item.LayoutHeight, scale).Bytes;
            });
            ReleaseDistantContinuousPageImages(pages);
            foreach (var pageNumber in pages)
            {
                if (IsStale()) return;
                if (pageNumber == centerPage && IsCurrentPageRendering) continue;

                var item = ContinuousPages[pageNumber - 1];
                if (HasCurrentResolution(item, pageNumber, scale)) continue;

                if (!TryGetCachedPageImage(pageNumber, scale, out var image))
                {
                    // Resume on the dispatcher that owns ContinuousPages. Never
                    // enumerate a live WPF collection on a PDF renderer thread.
                    try
                    {
                        image = await _pageImageService.RenderPageAsync(document, pageNumber, scale, token);
                    }
                    catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
                    {
                        // A damaged neighbour must not leave the remaining visible pages blank.
                        if (IsStale()) return;
                        DebugLog.WriteException($"PDF preview failed on page {pageNumber}", error);
                        continue;
                    }
                    if (IsStale()) return;
                    _pageImageCache.Store(CreatePageImageCacheKey(pageNumber, scale), image);
                }

                UpdateContinuousPageImage(pageNumber, image, scale);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            DebugLog.WriteException("Continuous PDF preview failed", error);
        }
    }

    private void ReleaseDistantContinuousPageImages(int[] scheduled)
    {
        // Iterate only rows with a bitmap. The LRU is the sole owner of distant previews.
        var keep = scheduled.ToHashSet();
        foreach (var number in _renderedContinuousPages.ToArray())
        {
            if (keep.Contains(number)) continue;
            _renderedContinuousPages.Remove(number);
            if (number > ContinuousPages.Count) continue;
            var page = ContinuousPages[number - 1];
            page.PageImage = null;
            page.RenderedScale = null;
        }
    }

    private bool HasCurrentResolution(ContinuousPageItemViewModel item, int pageNumber, double renderScale)
        => item.PageImage is not null
           && item.RenderedScale is double renderedScale
           && CreatePageImageCacheKey(pageNumber, renderedScale).ScaleBucket
               == CreatePageImageCacheKey(pageNumber, renderScale).ScaleBucket;

    private (int PageNumber, int ScaleBucket) CreatePageImageCacheKey(int pageNumber, double scale)
    {
        // The engine clamps high zoom to 240 DPI. Do not accumulate identical large bitmaps.
        if (_pageImageService is PdfPageImageService && _currentDocument?.EngineDocument is not null)
            return (pageNumber, PagePreviewPlan.RenderDpi(scale));
        return (pageNumber, (int)Math.Round(Math.Log(Math.Max(0.25, scale), 1.15), MidpointRounding.AwayFromZero));
    }

    private bool TryGetCachedPageImage(int pageNumber, double scale, out ImageSource image)
    {
        if (_pageImageCache.TryGet(CreatePageImageCacheKey(pageNumber, scale), out image)) return true;
        if (IsContinuousPageMode && pageNumber >= 1 && pageNumber <= ContinuousPages.Count &&
            ContinuousPages[pageNumber - 1] is { PageImage: { } visible } item &&
            HasCurrentResolution(item, pageNumber, scale))
        {
            image = visible;
            return true;
        }
        return false;
    }

    private void ClearPageImageCache()
    {
        _pageImageCache.Clear();
        _renderedContinuousPages.Clear();
    }

    private bool ApplyPageLayoutMetrics(int pageNumber)
    {
        if (TryGetPageLayoutMetrics(pageNumber, out var layoutWidth, out var layoutHeight))
        {
            SetCurrentPageSize(layoutWidth, layoutHeight);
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
            SetCurrentPageSize(layoutWidth, layoutHeight);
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

    public string AccessibleName => IsSettingsButton ? $"{ToolName}设置" : ToolName;

    private string ToolName => Tool switch
    {
        EditorToolKind.Select => "选取",
        EditorToolKind.Pen => "铅笔",
        EditorToolKind.Highlighter => "荧光笔",
        EditorToolKind.Eraser => "整笔擦除",
        EditorToolKind.Shape => "形状",
        EditorToolKind.Lasso => "套索",
        EditorToolKind.Comment => "批注",
        _ => "工具",
    };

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
