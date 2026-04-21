using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Forms = System.Windows.Forms;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services;
using InkboardPdfStudio.ViewModels;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using InputCursors = System.Windows.Input.Cursors;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using Orientation = System.Windows.Controls.Orientation;

namespace InkboardPdfStudio;

public partial class MainWindow : Window
{
    private AppThemeService ThemeService => AppThemeService.Instance;
    private readonly SessionPersistenceService _sessionPersistenceService = new();
    private readonly DocumentWorkspaceCacheService _documentWorkspaceCacheService = new();
    private readonly PendingSourceSaveService _pendingSourceSaveService = new();
    private readonly LocalPdfPreviewRenderService _pdfPreviewRenderService = new();
    private readonly PdfDocumentInspectionService _pdfDocumentInspectionService = new();
    private readonly LocalPdfExportService _pdfExportService = new();
    private readonly NativePdfInkAnnotationService _nativePdfInkAnnotationService = new();
    private readonly CommitPackageService _commitPackageService = new();
    private Dictionary<int, CanvasWorkspaceState> _pdfPageStates = new();
    private CanvasWorkspaceState _whiteboardState = new()
    {
        SurfaceWidth = 2200,
        SurfaceHeight = 1600
    };

    private readonly DispatcherTimer _autoPersistTimer = new();
    private readonly DispatcherTimer _saveToastTimer = new();
    private readonly DispatcherTimer _focusRibbonHideTimer = new();
    private readonly DispatcherTimer _pdfViewerLoadTimeoutTimer = new();
    private readonly SemaphoreSlim _backgroundPersistGate = new(1, 1);
    private const double PdfPointsToCssPixels = 96d / 72d;
    private const string PdfViewerHostName = "inkboardpdfstudio.example";
    private const string PdfViewerCacheBuster = "20260417-3";
    private static readonly object PdfViewerDiagnosticsLock = new();
    private static readonly string PdfViewerDiagnosticsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InkboardPdfStudio",
        "pdf-viewer-diagnostics.log");
    private bool _isUpdatingToolControls;
    private bool _allowClose;
    private bool _isLoadingWorkspaceState;
    private bool _isSavingToSource;
    private bool _isContinuousScrollTransition;
    private bool _hasPendingRecoverySave;
    private bool _hasPendingDocumentCacheSave;
    private bool _isSwitchingDocument;
    private string? _dockedToolEdge;
    private string? _lastDocumentPath;
    private DocumentSession? _loadedDocumentSession;
    private long _lastPointerUiTick;
    private long _lastTelemetryTick;
    private DateTime _lastContinuousPageSwitchUtc = DateTime.MinValue;
    private Point _lastPointerUiPosition = new(double.NaN, double.NaN);
    private bool _isHandPanning;
    private Point _handPanStartPoint;
    private double _handPanStartHorizontalOffset;
    private double _handPanStartVerticalOffset;
    private bool _isRightButtonLassoActive;
    private EditorTool _rightButtonPreviousTool = EditorTool.Pen;
    private InkCanvas? _rightButtonLassoTargetCanvas;
    private readonly List<Point> _rightButtonLassoPoints = [];
    private bool _isSnappingToolPalette;
    private bool _isToolPaletteSnapQueued;
    private bool _isPdfFitQueued;
    private bool _queuedPdfFitOnlyShrink;
    private bool _isPdfViewerReady;
    private bool _isPdfViewerNavigating;
    private bool _isApplyingViewerCommand;
    private bool _isUpdatingFromViewerState;
    private bool _hasPendingSourcePdfEdits;
    private long _pdfViewerVersion;
    private string? _currentPdfDocumentPath;
    private Point _lastPdfViewerZoomAnchor = new(double.NaN, double.NaN);
    private Point _lastContinuousZoomAnchor = new(double.NaN, double.NaN);
    private double _pdfViewerScale = 1.0;
    private int _pdfViewerPageNumber = 1;
    private int _pdfViewerPageCount;
    private double _pdfViewerScrollLeft;
    private double _pdfViewerScrollTop;
    private double _pdfViewerContainerWidth;
    private double _pdfViewerContainerHeight;
    private Point _pdfViewerPageRectTopLeft = new(0, 0);
    private Size _pdfViewerPageRectSize = Size.Empty;
    private bool _restorePdfViewerScrollAfterReload;
    private double _restorePdfViewerScrollLeft;
    private double _restorePdfViewerScrollTop;
    private int _lastWorkspaceSyncedPageNumber = 1;
    private Point _lastPdfViewerPenZoomAnchor = new(double.NaN, double.NaN);
    private readonly List<InkOverlayPoint> _nativePdfInkPreviewPoints = [];
    private int _nativePdfInkPreviewPageNumber = -1;
    private bool _nativePdfInkPreviewActive;
    private string _lastNativePdfInkSignature = string.Empty;
    private Task? _nativePdfViewerInitTask;
    private string? _pdfViewerAssetsFolder;
    private readonly Dictionary<int, Point> _activePdfTouchPoints = new();
    private bool _isPdfTouchZoomActive;
    private double _pdfTouchZoomStartDistance;
    private double _pdfTouchZoomStartFactor = 1.0;

    public MainWindow()
    {
        InitializeComponent();
        _autoPersistTimer.Interval = TimeSpan.FromMilliseconds(700);
        _autoPersistTimer.Tick += AutoPersistTimer_OnTick;
        _saveToastTimer.Interval = TimeSpan.FromSeconds(2.2);
        _saveToastTimer.Tick += SaveToastTimer_OnTick;
        _focusRibbonHideTimer.Interval = TimeSpan.FromMilliseconds(900);
        _focusRibbonHideTimer.Tick += FocusRibbonHideTimer_OnTick;
        _pdfViewerLoadTimeoutTimer.Interval = TimeSpan.FromSeconds(15);
        _pdfViewerLoadTimeoutTimer.Tick += PdfViewerLoadTimeoutTimer_OnTick;
        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        SizeChanged += OnWindowSizeChanged;
        StateChanged += OnWindowStateChanged;
        Deactivated += OnWindowDeactivated;
        Closing += OnClosingWindow;
        Closed += OnWindowClosed;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (_isRightButtonLassoActive)
        {
            e.Handled = true;
            return;
        }

        if (!ViewModel.IsPdfWorkspace)
        {
            base.OnPreviewMouseWheel(e);
            return;
        }

        CaptureCurrentZoomAnchorFromMouse();

        if (!ShouldHandlePdfViewerGesturesFromHost())
        {
            base.OnPreviewMouseWheel(e);
            return;
        }

        if (TryHandleZoomShortcut(e.Delta, GetZoomShortcutAnchorPoint()))
        {
            e.Handled = true;
            return;
        }

        if (IsPointerOverPdfContentArea() && e.Delta != 0)
        {
            SendPdfViewerScroll(e.Delta * -0.4, 0);
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseWheel(e);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (_isRightButtonLassoActive)
        {
            if (Mouse.RightButton == MouseButtonState.Pressed)
            {
                UpdateRightButtonLasso(e);
            }
            else
            {
                CompleteRightButtonLasso();
            }

            e.Handled = true;
            return;
        }

        CaptureCurrentZoomAnchorFromMouse();
        base.OnPreviewMouseMove(e);
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (TryBeginRightButtonLasso(e))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseRightButtonDown(e);
    }

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (_isRightButtonLassoActive)
        {
            CompleteRightButtonLasso();
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseRightButtonUp(e);
    }

    private MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ThemeService.ThemeChanged -= OnThemeServiceChanged;
        ThemeService.ThemeChanged += OnThemeServiceChanged;
        PdfWebView.PreviewKeyDown -= PdfWebView_OnPreviewKeyDown;
        PdfWebView.PreviewKeyDown += PdfWebView_OnPreviewKeyDown;
        PdfWebView.KeyDown -= PdfWebView_OnPreviewKeyDown;
        PdfWebView.KeyDown += PdfWebView_OnPreviewKeyDown;
        ApplyWorkspaceMode();
        ApplyShellMode();
        EnsureWindowFitsScreen();
        RefreshToolPaletteSelection();
        SyncToolSettingsControls();
        SyncWorkspaceOverlayState();
        QueueSnapToolPaletteToNearestEdge();
        QueueFitPdfIntoWorkspace(onlyShrink: false);
        UpdatePdfInteractionMode();
        ApplyPdfViewerTheme();
        _ = EnsureNativePdfViewerAsync();
        TryRestoreRecoverySnapshot();

        Dispatcher.BeginInvoke(() =>
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            EnsureWindowFitsScreen();
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }, DispatcherPriority.ApplicationIdle);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        EnsureWindowFitsScreen();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ThemeService.ThemeChanged -= OnThemeServiceChanged;
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueFitPdfIntoWorkspace(onlyShrink: false);
        QueueSnapToolPaletteToNearestEdge();
        UpdatePdfPageClip();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isSwitchingDocument && e.PropertyName != nameof(MainWindowViewModel.ActiveDocument))
        {
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.ActiveTool))
        {
            ApplyWorkspaceMode();
            RefreshToolPaletteSelection();
            SyncToolSettingsControls();
            RefreshContinuousPageInkCanvasModes();
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsFocusMode))
        {
            ApplyShellMode();
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsRibbonExpanded))
        {
            if (ViewModel.IsFocusMode && ViewModel.IsRibbonExpanded)
            {
                ShowFocusRibbonOverlay();
            }

            QueueFitPdfIntoWorkspace(onlyShrink: false);
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.IsContinuousPdfViewMode))
        {
            RefreshContinuousPdfPages();
            _ = UpdateNativePdfViewerAsync();
            UpdatePdfInteractionMode();
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.ActiveDocument))
        {
            HandleActiveDocumentChanged();
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.ZoomFactor))
        {
            if (!_isUpdatingFromViewerState && !_isApplyingViewerCommand)
            {
                SendPdfViewerScale(ViewModel.ZoomFactor);
                UpdateEditableOverlayPlacement();
            }
            else if (PdfWebView.CoreWebView2 is null || !_isPdfViewerReady)
            {
                UpdateEditableOverlayPlacement();
            }
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.SurfaceWidth) || e.PropertyName == nameof(MainWindowViewModel.SurfaceHeight))
        {
            UpdatePdfPageClip();
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            UpdateEditableOverlayPlacement();
            return;
        }

        if (e.PropertyName == nameof(MainWindowViewModel.CurrentPageNumber) || e.PropertyName == nameof(MainWindowViewModel.ContinuousPdfPages))
        {
            var currentPageNumber = Math.Max(ViewModel.CurrentPageNumber, 1);
            var pageChanged = currentPageNumber != _lastWorkspaceSyncedPageNumber || _isUpdatingFromViewerState;

            if (e.PropertyName == nameof(MainWindowViewModel.CurrentPageNumber) && !pageChanged)
            {
                return;
            }

            UpdateContinuousPageOverlayState();
            if (pageChanged && !_isUpdatingFromViewerState)
            {
                SendPdfViewerPage(currentPageNumber);
            }

            if (pageChanged || e.PropertyName == nameof(MainWindowViewModel.ContinuousPdfPages))
            {
                SyncWorkspaceOverlayState();
                UpdateEditableOverlayPlacement();
                _lastWorkspaceSyncedPageNumber = currentPageNumber;
            }

            return;
        }

    }

    private void ApplyWorkspaceMode()
    {
        EditorInkCanvas.DefaultDrawingAttributes = ViewModel.CreateDrawingAttributes();
        EditorInkCanvas.EditingMode = ViewModel.ActiveTool switch
        {
            EditorTool.Eraser => InkCanvasEditingMode.EraseByStroke,
            EditorTool.Lasso => InkCanvasEditingMode.Select,
            EditorTool.Hand => InkCanvasEditingMode.None,
            EditorTool.Text => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.Ink
        };

        UpdatePdfInteractionMode();
        SyncWorkspaceOverlayState();
        RefreshContinuousPageInkCanvasModes();
    }

    private void ApplyShellMode()
    {
        WindowStyle = ViewModel.IsFocusMode ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = ViewModel.IsFocusMode ? WindowState.Maximized : WindowState.Normal;

        if (ViewModel.IsFocusMode)
        {
            FocusTopHotspot.Visibility = Visibility.Visible;
            HideFocusRibbonOverlay(immediate: true);
        }
        else
        {
            _focusRibbonHideTimer.Stop();
            FocusTopHotspot.Visibility = Visibility.Collapsed;
            HideFocusRibbonOverlay(immediate: true);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        SyncWorkspaceOverlayState();
        EnsureWindowFitsScreen();

        if (WindowState != WindowState.Minimized)
        {
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            QueueSnapToolPaletteToNearestEdge();
            UpdatePdfPageClip();
        }
    }

    private void SyncWorkspaceOverlayState()
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace)
        {
            PdfEditableOverlayHost.Visibility = Visibility.Collapsed;
            PdfEditableOverlayHost.IsHitTestVisible = false;
            EditorInkCanvas.Visibility = Visibility.Collapsed;
            EditorInkCanvas.IsHitTestVisible = false;
            ClearPdfViewerInkPointer();
            ResetPdfTouchZoomState();
            return;
        }

        var isLassoTool = ViewModel.ActiveTool == EditorTool.Lasso;
        var allowWpfInkEditing = ViewModel.ActiveTool is EditorTool.Pen or EditorTool.Highlighter or EditorTool.Eraser or EditorTool.Signature;
        var allowWpfSelectionEditing = ViewModel.IsContinuousPdfViewMode && isLassoTool;
        var allowOverlayInteraction = ViewModel.ActiveTool == EditorTool.Hand || allowWpfInkEditing || allowWpfSelectionEditing;
        var currentState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber, ViewModel.SurfaceWidth, ViewModel.SurfaceHeight);

        PdfEditableOverlayHost.Visibility = Visibility.Visible;
        PdfEditableOverlayHost.IsHitTestVisible = allowOverlayInteraction;

        EditorInkCanvas.Strokes = currentState.Ink;
        EditorInkCanvas.DefaultDrawingAttributes = ViewModel.CreateDrawingAttributes();
        EditorInkCanvas.EditingMode = ViewModel.ActiveTool switch
        {
            EditorTool.Eraser => InkCanvasEditingMode.EraseByStroke,
            EditorTool.Lasso => InkCanvasEditingMode.Select,
            EditorTool.Hand => InkCanvasEditingMode.None,
            EditorTool.Text => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.Ink
        };
        EditorInkCanvas.IsHitTestVisible = allowWpfInkEditing || allowWpfSelectionEditing;
        EditorInkCanvas.Visibility = Visibility.Visible;
        EditorInkCanvas.Opacity = ViewModel.IsPdfWorkspace ? 0.0 : 1.0;

        UpdatePdfInteractionMode();
        ResetNativePdfInkPreviewBuffer();
        SyncNativePdfInkOverlayState(force: true);
        UpdateEditableOverlayPlacement();
    }

    private void UpdatePdfInteractionMode()
    {
        var handMode = ViewModel.ActiveTool == EditorTool.Hand;
        var handCursor = _isHandPanning ? InputCursors.ScrollAll : InputCursors.Hand;
        var allowTextSelection = ViewModel.ActiveTool == EditorTool.Lasso && !ViewModel.IsContinuousPdfViewMode;
        var activeCursor = handMode ? handCursor : (allowTextSelection ? InputCursors.IBeam : InputCursors.Arrow);

        PdfEditableOverlayHost.Cursor = activeCursor;
        PdfWebView.Cursor = activeCursor;

        if (EditorInkCanvas.Visibility == Visibility.Visible)
        {
            EditorInkCanvas.Cursor = ViewModel.ActiveTool == EditorTool.Hand
                ? InputCursors.Hand
                : allowTextSelection ? InputCursors.Arrow : InputCursors.Pen;
        }

        SendPdfViewerInteractionMode(allowTextSelection);
    }

    private void RefreshContinuousPageInkCanvasModes()
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace || !ViewModel.IsContinuousPdfViewMode)
        {
            return;
        }

        foreach (var page in ViewModel.ContinuousPdfPages)
        {
            if (ContinuousPagesItemsControl.ItemContainerGenerator.ContainerFromItem(page) is not DependencyObject pageContainer)
            {
                continue;
            }

            var pageInkCanvas = FindDescendant<InkCanvas>(pageContainer);
            if (pageInkCanvas is null)
            {
                continue;
            }

            ApplyPageInkCanvasMode(pageInkCanvas);
        }
    }

    private void ApplyPageInkCanvasMode(InkCanvas inkCanvas)
    {
        var allowInkEditing = ViewModel.ActiveTool is not (EditorTool.Hand or EditorTool.Text);
        var allowSelectionEditing = ViewModel.ActiveTool == EditorTool.Lasso;
        inkCanvas.DefaultDrawingAttributes = ViewModel.CreateDrawingAttributes();
        inkCanvas.EditingMode = ViewModel.ActiveTool switch
        {
            EditorTool.Eraser => InkCanvasEditingMode.EraseByStroke,
            EditorTool.Lasso => InkCanvasEditingMode.Select,
            EditorTool.Hand => InkCanvasEditingMode.None,
            EditorTool.Text => InkCanvasEditingMode.None,
            _ => InkCanvasEditingMode.Ink
        };
        inkCanvas.Visibility = Visibility.Visible;
        inkCanvas.IsHitTestVisible = allowInkEditing || allowSelectionEditing;
        inkCanvas.Cursor = ViewModel.ActiveTool == EditorTool.Hand ? InputCursors.Hand : InputCursors.Arrow;
    }

    private void UpdateEditableOverlayPlacement()
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace || PdfEditableOverlayHost.ActualWidth <= 0 || PdfEditableOverlayHost.ActualHeight <= 0)
        {
            return;
        }

        PdfEditableOverlayHost.RenderTransformOrigin = new Point(0, 0);
        var scale = ResolveEditableOverlayScale();
        PdfEditableOverlayScaleTransform.ScaleX = scale;
        PdfEditableOverlayScaleTransform.ScaleY = scale;
        PdfEditableOverlayOffsetTransform.X = _pdfViewerPageRectTopLeft.X;
        PdfEditableOverlayOffsetTransform.Y = _pdfViewerPageRectTopLeft.Y;
    }

    private double ResolveEditableOverlayScale()
    {
        if (_pdfViewerPageRectSize.Width > 0 && ViewModel.SurfaceWidth > 0)
        {
            var widthScale = _pdfViewerPageRectSize.Width / ViewModel.SurfaceWidth;
            if (widthScale > 0)
            {
                return widthScale;
            }
        }

        if (_pdfViewerPageRectSize.Height > 0 && ViewModel.SurfaceHeight > 0)
        {
            var heightScale = _pdfViewerPageRectSize.Height / ViewModel.SurfaceHeight;
            if (heightScale > 0)
            {
                return heightScale;
            }
        }

        return ViewModel.ZoomFactor > 0 ? ViewModel.ZoomFactor : 1.0;
    }

    private bool ShouldMirrorNativePdfInkPreview()
    {
        return ViewModel.IsPdfWorkspace &&
               PdfWebView.CoreWebView2 is not null &&
               ViewModel.ActiveTool is EditorTool.Pen or EditorTool.Highlighter or EditorTool.Signature;
    }

    private void ResetNativePdfInkPreviewBuffer()
    {
        _nativePdfInkPreviewPoints.Clear();
        _nativePdfInkPreviewPageNumber = -1;
        _nativePdfInkPreviewActive = false;
    }

    private void UpdateNativePdfInkPreview(StylusPointCollection? stylusPoints)
    {
        if (!ShouldMirrorNativePdfInkPreview() || stylusPoints is null || stylusPoints.Count == 0)
        {
            return;
        }

        var pageNumber = Math.Max(ViewModel.CurrentPageNumber, 1);
        if (!_nativePdfInkPreviewActive || _nativePdfInkPreviewPageNumber != pageNumber)
        {
            ResetNativePdfInkPreviewBuffer();
            _nativePdfInkPreviewActive = true;
            _nativePdfInkPreviewPageNumber = pageNumber;
        }

        foreach (var point in stylusPoints)
        {
            var inkPoint = new InkOverlayPoint(point.X, point.Y, point.PressureFactor);
            if (_nativePdfInkPreviewPoints.Count > 0)
            {
                var lastPoint = _nativePdfInkPreviewPoints[^1];
                if (Math.Abs(lastPoint.X - inkPoint.X) < 0.01 &&
                    Math.Abs(lastPoint.Y - inkPoint.Y) < 0.01 &&
                    Math.Abs(lastPoint.Pressure - inkPoint.Pressure) < 0.001)
                {
                    continue;
                }
            }

            _nativePdfInkPreviewPoints.Add(inkPoint);
        }

        SyncNativePdfInkPreview();
    }

    private void SyncNativePdfInkPreview()
    {
        if (!ShouldMirrorNativePdfInkPreview() || _nativePdfInkPreviewPoints.Count == 0)
        {
            return;
        }

        var currentState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber, ViewModel.SurfaceWidth, ViewModel.SurfaceHeight);
        var payload = BuildInkOverlayStrokePayload(_nativePdfInkPreviewPoints, ViewModel.CreateDrawingAttributes());
        SendPdfViewerMessage(new
        {
            type = "setInkPreview",
            pageNumber = ViewModel.CurrentPageNumber,
            surfaceWidth = currentState.SurfaceWidth,
            surfaceHeight = currentState.SurfaceHeight,
            stroke = payload
        });
    }

    private void SyncNativePdfInkOverlayState(bool force = false)
    {
        if (!ViewModel.IsPdfWorkspace || PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        var pageNumber = Math.Max(ViewModel.CurrentPageNumber, 1);
        var currentState = GetOrCreatePdfPageState(pageNumber, ViewModel.SurfaceWidth, ViewModel.SurfaceHeight);
        var signature = $"{pageNumber}:{currentState.SurfaceWidth:F2}:{currentState.SurfaceHeight:F2}:{currentState.Ink.Count}:{currentState.Redo.Count}";
        if (!force && string.Equals(signature, _lastNativePdfInkSignature, StringComparison.Ordinal))
        {
            return;
        }

        _lastNativePdfInkSignature = signature;
        SendPdfViewerMessage(new
        {
            type = "setInkPageState",
            pageNumber,
            surfaceWidth = currentState.SurfaceWidth,
            surfaceHeight = currentState.SurfaceHeight,
            strokes = currentState.Ink.Select(BuildInkOverlayStrokePayload).ToArray()
        });
        ResetNativePdfInkPreviewBuffer();
    }

    private void UpdateContinuousPageOverlayState()
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        NormalizeCurrentPdfPageStateSize();
        var pageSize = _pdfDocumentInspectionService.GetPageSize(ViewModel.DocumentFilePath, ViewModel.CurrentPageNumber);
        if (pageSize.Width > 0 && pageSize.Height > 0)
        {
            ViewModel.SetPdfSurfaceSize(pageSize.Width * PdfPointsToCssPixels, pageSize.Height * PdfPointsToCssPixels);
            return;
        }
    }

    private bool TryHandleZoomShortcut(int delta, Point anchorPoint)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            return false;
        }

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            return false;
        }

        if (!IsPointerOverPdfContentArea())
        {
            return false;
        }

        if (delta > 0)
        {
            HandleZoomStep(+0.1, anchorPoint, updateStatusText: false);
            return true;
        }

        if (delta < 0)
        {
            HandleZoomStep(-0.1, anchorPoint, updateStatusText: false);
            return true;
        }

        return false;
    }

    private bool ShouldHandlePdfViewerGesturesFromHost()
    {
        return ViewModel.IsPdfWorkspace && PdfEditableOverlayHost.IsHitTestVisible;
    }

    private bool TryBeginRightButtonLasso(MouseButtonEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            return false;
        }

        if (_isRightButtonLassoActive)
        {
            return true;
        }

        var targetCanvas = TryGetRightButtonLassoTargetCanvas();
        if (targetCanvas is null)
        {
            return false;
        }

        _rightButtonPreviousTool = ViewModel.ActiveTool;
        _rightButtonLassoTargetCanvas = targetCanvas;
        _rightButtonLassoPoints.Clear();

        try
        {
            _rightButtonLassoPoints.Add(e.GetPosition(targetCanvas));
        }
        catch
        {
            _rightButtonLassoTargetCanvas = null;
            _rightButtonLassoPoints.Clear();
            return false;
        }

        if (ViewModel.ActiveTool != EditorTool.Lasso)
        {
            try
            {
                SelectTool(EditorTool.Lasso);
            }
            catch
            {
                _rightButtonLassoTargetCanvas = null;
                _rightButtonLassoPoints.Clear();
                return false;
            }
        }

        _isRightButtonLassoActive = true;
        PdfWorkspaceBorder.CaptureMouse();
        return true;
    }

    private InkCanvas? TryGetRightButtonLassoTargetCanvas()
    {
        var current = Mouse.DirectlyOver as DependencyObject;
        if (current is not null)
        {
            var inkCanvas = FindAncestor<InkCanvas>(current);
            if (inkCanvas is not null)
            {
                return inkCanvas;
            }
        }

        if (ViewModel.IsPdfWorkspace && IsPointerOverPdfContentArea())
        {
            return EditorInkCanvas;
        }

        return null;
    }

    private void UpdateRightButtonLasso(MouseEventArgs e)
    {
        if (_rightButtonLassoTargetCanvas is null)
        {
            CompleteRightButtonLasso();
            return;
        }

        try
        {
            var point = e.GetPosition(_rightButtonLassoTargetCanvas);
            if (_rightButtonLassoPoints.Count == 0)
            {
                _rightButtonLassoPoints.Add(point);
                return;
            }

            var lastPoint = _rightButtonLassoPoints[^1];
            var deltaX = point.X - lastPoint.X;
            var deltaY = point.Y - lastPoint.Y;
            if ((deltaX * deltaX) + (deltaY * deltaY) >= 4.0)
            {
                _rightButtonLassoPoints.Add(point);
            }
        }
        catch
        {
        }
    }

    private void CompleteRightButtonLasso()
    {
        if (!_isRightButtonLassoActive)
        {
            return;
        }

        var targetCanvas = _rightButtonLassoTargetCanvas;
        StrokeCollection? selectedStrokes = null;

        try
        {
            if (targetCanvas is not null && HasMeaningfulRightButtonLassoPath())
            {
                var lassoPoints = new List<Point>(_rightButtonLassoPoints);
                if (lassoPoints.Count > 2 && lassoPoints[0] != lassoPoints[^1])
                {
                    lassoPoints.Add(lassoPoints[0]);
                }

                selectedStrokes = targetCanvas.Strokes.HitTest(lassoPoints, 50);
            }
        }
        catch
        {
        }
        finally
        {
            _isRightButtonLassoActive = false;
            _rightButtonLassoTargetCanvas = null;
            _rightButtonLassoPoints.Clear();
            PdfWorkspaceBorder.ReleaseMouseCapture();
        }

        if (ViewModel.ActiveTool == EditorTool.Lasso)
        {
            SelectTool(_rightButtonPreviousTool);
        }

        if (targetCanvas is not null && selectedStrokes is not null && selectedStrokes.Count > 0)
        {
            targetCanvas.Select(selectedStrokes);
        }
    }

    private bool HasMeaningfulRightButtonLassoPath()
    {
        if (_rightButtonLassoPoints.Count < 2)
        {
            return false;
        }

        var totalDistance = 0.0;
        for (var index = 1; index < _rightButtonLassoPoints.Count; index++)
        {
            var previous = _rightButtonLassoPoints[index - 1];
            var current = _rightButtonLassoPoints[index];
            var deltaX = current.X - previous.X;
            var deltaY = current.Y - previous.Y;
            totalDistance += Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
            if (totalDistance >= 12.0)
            {
                return true;
            }
        }

        return false;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (!_isRightButtonLassoActive)
        {
            ClearPdfViewerInkPointer();
            return;
        }

        _isRightButtonLassoActive = false;
        _rightButtonLassoTargetCanvas = null;
        _rightButtonLassoPoints.Clear();
        if (ViewModel.ActiveTool == EditorTool.Lasso)
        {
            SelectTool(_rightButtonPreviousTool);
        }
        PdfWorkspaceBorder.ReleaseMouseCapture();
        ResetNativePdfInkPreviewBuffer();
        ClearPdfViewerInkPointer();
    }

    private void HandleZoomStep(double delta, Point anchorPoint, bool updateStatusText)
    {
        ApplyZoomAtAnchor(ViewModel.ZoomFactor + delta, anchorPoint, updateStatusText);
    }

    private void HandleZoomReset(Point anchorPoint)
    {
        ApplyZoomAtAnchor(1.0, anchorPoint, updateStatusText: false);
        ViewModel.StatusText = "缩放已重置为 100%。";
    }

    private void ApplyZoomAtAnchor(double targetZoom, Point anchorPoint, bool updateStatusText)
    {
        var oldZoom = ViewModel.ZoomFactor;
        var newZoom = Math.Clamp(targetZoom, 0.2, 4.0);
        if (Math.Abs(newZoom - oldZoom) < 0.001)
        {
            return;
        }

        var safeAnchor = GetSafeZoomAnchor(anchorPoint);
        LogPdfViewerDiagnostic($"zoom request: target={newZoom:F3} anchor={safeAnchor.X:F1},{safeAnchor.Y:F1} tool={ViewModel.ActiveTool}");
        if (ViewModel.IsContinuousPdfViewMode)
        {
            _lastContinuousZoomAnchor = ClampAnchorToElement(safeAnchor, PdfScrollViewer);
            _isApplyingViewerCommand = true;
            try
            {
                ViewModel.SetZoomFactor(newZoom, updateStatusText);
            }
            finally
            {
                _isApplyingViewerCommand = false;
            }

            SendPdfViewerZoomAt(newZoom, safeAnchor);
            return;
        }

        _lastPdfViewerZoomAnchor = safeAnchor;
        if (ViewModel.ActiveTool == EditorTool.Pen)
        {
            _lastPdfViewerPenZoomAnchor = safeAnchor;
        }

        _isApplyingViewerCommand = true;
        try
        {
            ViewModel.SetZoomFactor(newZoom, updateStatusText);
        }
        finally
        {
            _isApplyingViewerCommand = false;
        }

        SendPdfViewerZoomAt(newZoom, safeAnchor);
    }

    private Point GetZoomButtonAnchorPoint()
    {
        if (ViewModel.IsContinuousPdfViewMode)
        {
            if (TryGetContinuousViewportCenter(out var continuousCenter))
            {
                return continuousCenter;
            }

            if (TryGetCurrentContinuousZoomAnchor(out var currentContinuous))
            {
                return currentContinuous;
            }

            if (TryGetStoredContinuousZoomAnchor(out var storedContinuous))
            {
                return storedContinuous;
            }

            return GetWindowCenterPoint();
        }

        if (TryGetPdfViewerViewportCenter(out var viewerCenter))
        {
            return viewerCenter;
        }

        if (TryGetCurrentPdfViewerZoomAnchor(out var currentViewer))
        {
            return currentViewer;
        }

        if (PdfWorkspaceBorder.ActualWidth > 0 && PdfWorkspaceBorder.ActualHeight > 0)
        {
            return new Point(PdfWorkspaceBorder.ActualWidth / 2, PdfWorkspaceBorder.ActualHeight / 2);
        }

        return GetWindowCenterPoint();
    }

    private Point GetZoomShortcutAnchorPoint()
    {
        if (ViewModel.IsContinuousPdfViewMode)
        {
            if (TryGetCurrentContinuousZoomAnchor(out var currentContinuous))
            {
                return currentContinuous;
            }

            if (TryGetStoredContinuousZoomAnchor(out var storedContinuous))
            {
                return storedContinuous;
            }

            return GetZoomButtonAnchorPoint();
        }

        if (TryGetCurrentPdfViewerZoomAnchor(out var currentViewer))
        {
            return currentViewer;
        }

        if (ViewModel.ActiveTool == EditorTool.Pen && TryGetStoredPdfViewerPenZoomAnchor(out var penAnchor))
        {
            return penAnchor;
        }

        if (TryGetStoredPdfViewerZoomAnchor(out var storedViewer))
        {
            return storedViewer;
        }

        return GetZoomButtonAnchorPoint();
    }

    private Point GetSafeZoomAnchor(Point anchorPoint)
    {
        if (ViewModel.IsContinuousPdfViewMode)
        {
            if (!TryGetContinuousViewportSize(out var width, out var height))
            {
                return anchorPoint;
            }

            var x = Math.Clamp(anchorPoint.X, 0, width);
            var y = Math.Clamp(anchorPoint.Y, 0, height);
            return new Point(x, y);
        }

        if (!TryGetPdfViewerViewportSize(out var viewerWidth, out var viewerHeight))
        {
            return anchorPoint;
        }

        var viewerX = Math.Clamp(anchorPoint.X, 0, viewerWidth);
        var viewerY = Math.Clamp(anchorPoint.Y, 0, viewerHeight);
        return new Point(viewerX, viewerY);
    }

    private bool TryGetPdfViewerViewportCenter(out Point center)
    {
        if (TryGetPdfViewerViewportSize(out var width, out var height))
        {
            center = new Point(width / 2, height / 2);
            return true;
        }

        center = default;
        return false;
    }

    private bool TryGetPdfViewerViewportSize(out double width, out double height)
    {
        if (_pdfViewerContainerWidth > 0 && _pdfViewerContainerHeight > 0)
        {
            width = _pdfViewerContainerWidth;
            height = _pdfViewerContainerHeight;
            return true;
        }

        if (PdfWebView.ActualWidth > 0 && PdfWebView.ActualHeight > 0)
        {
            width = PdfWebView.ActualWidth;
            height = PdfWebView.ActualHeight;
            return true;
        }

        if (PdfWorkspaceBorder.ActualWidth > 0 && PdfWorkspaceBorder.ActualHeight > 0)
        {
            width = PdfWorkspaceBorder.ActualWidth;
            height = PdfWorkspaceBorder.ActualHeight;
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    private bool TryGetContinuousViewportCenter(out Point center)
    {
        if (TryGetContinuousViewportSize(out var width, out var height))
        {
            center = new Point(width / 2, height / 2);
            return true;
        }

        center = default;
        return false;
    }

    private bool TryGetContinuousViewportSize(out double width, out double height)
    {
        if (PdfScrollViewer.ViewportWidth > 0 && PdfScrollViewer.ViewportHeight > 0)
        {
            width = PdfScrollViewer.ViewportWidth;
            height = PdfScrollViewer.ViewportHeight;
            return true;
        }

        if (PdfScrollViewer.ActualWidth > 0 && PdfScrollViewer.ActualHeight > 0)
        {
            width = PdfScrollViewer.ActualWidth;
            height = PdfScrollViewer.ActualHeight;
            return true;
        }

        if (PdfWorkspaceBorder.ActualWidth > 0 && PdfWorkspaceBorder.ActualHeight > 0)
        {
            width = PdfWorkspaceBorder.ActualWidth;
            height = PdfWorkspaceBorder.ActualHeight;
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    private Point GetWindowCenterPoint()
    {
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            return new Point(ActualWidth / 2, ActualHeight / 2);
        }

        if (Width > 0 && Height > 0)
        {
            return new Point(Width / 2, Height / 2);
        }

        return new Point(640, 360);
    }

    private bool TryGetStoredPdfViewerPenZoomAnchor(out Point anchor)
    {
        if (double.IsNaN(_lastPdfViewerPenZoomAnchor.X) || double.IsNaN(_lastPdfViewerPenZoomAnchor.Y))
        {
            anchor = default;
            return false;
        }

        anchor = GetSafeZoomAnchor(_lastPdfViewerPenZoomAnchor);
        return true;
    }

    private void CaptureStylusZoomAnchor(InkCanvas inkCanvas, Point inkPoint)
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace)
        {
            return;
        }

        try
        {
            if (ViewModel.IsContinuousPdfViewMode)
            {
                if (PdfScrollViewer.ActualWidth <= 0 || PdfScrollViewer.ActualHeight <= 0)
                {
                    return;
                }

                var scrollPoint = inkCanvas.TranslatePoint(inkPoint, PdfScrollViewer);
                if (IsPointWithinBounds(scrollPoint, PdfScrollViewer.ActualWidth, PdfScrollViewer.ActualHeight))
                {
                    _lastContinuousZoomAnchor = scrollPoint;
                }

                return;
            }

            if (WorkspaceOverlayLayer.ActualWidth <= 0 || WorkspaceOverlayLayer.ActualHeight <= 0)
            {
                return;
            }

            var viewerPoint = inkCanvas.TranslatePoint(inkPoint, WorkspaceOverlayLayer);
            if (IsPointWithinBounds(viewerPoint, WorkspaceOverlayLayer.ActualWidth, WorkspaceOverlayLayer.ActualHeight))
            {
                _lastPdfViewerPenZoomAnchor = GetSafeZoomAnchor(viewerPoint);
            }
        }
        catch
        {
        }
    }

    private void CaptureCurrentZoomAnchorFromMouse()
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace)
        {
            return;
        }

        if (ViewModel.IsContinuousPdfViewMode)
        {
            if (PdfScrollViewer.ActualWidth <= 0 || PdfScrollViewer.ActualHeight <= 0)
            {
                return;
            }

            if (!TryGetPointerPositionOnElement(PdfScrollViewer, out var point))
            {
                return;
            }

            _lastContinuousZoomAnchor = point;

            return;
        }

        if (TryGetCurrentPdfViewerAnchorFromOverlay(out var overlayPoint))
        {
            _lastPdfViewerZoomAnchor = overlayPoint;
            return;
        }

        if (!TryGetPointerPositionOnElement(PdfWebView, out var pdfPoint))
        {
            return;
        }

        _lastPdfViewerZoomAnchor = GetSafeZoomAnchor(pdfPoint);
    }

    private bool TryGetCurrentPdfViewerZoomAnchor(out Point anchor)
    {
        anchor = default;
        if (TryGetCurrentPdfViewerAnchorFromOverlay(out var overlayPoint))
        {
            _lastPdfViewerZoomAnchor = overlayPoint;
            anchor = overlayPoint;
            return true;
        }

        if (!TryGetPointerPositionOnElement(PdfWebView, out var point))
        {
            return false;
        }

        _lastPdfViewerZoomAnchor = GetSafeZoomAnchor(point);
        anchor = _lastPdfViewerZoomAnchor;
        return true;
    }

    private bool TryGetStoredPdfViewerZoomAnchor(out Point anchor)
    {
        if (double.IsNaN(_lastPdfViewerZoomAnchor.X) || double.IsNaN(_lastPdfViewerZoomAnchor.Y))
        {
            anchor = default;
            return false;
        }

        anchor = GetSafeZoomAnchor(_lastPdfViewerZoomAnchor);
        return true;
    }

    private bool TryGetCurrentContinuousZoomAnchor(out Point anchor)
    {
        anchor = default;
        if (!TryGetPointerPositionOnElement(PdfScrollViewer, out var point))
        {
            return false;
        }

        _lastContinuousZoomAnchor = point;
        anchor = point;
        return true;
    }

    private bool TryGetPointerPositionOnElement(FrameworkElement element, out Point point)
    {
        point = default;
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        try
        {
            var screenPoint = Forms.Cursor.Position;
            var source = PresentationSource.FromVisual(this);
            var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var viewerPoint = element.PointFromScreen(transform.Transform(new Point(screenPoint.X, screenPoint.Y)));
            if (!IsPointWithinBounds(viewerPoint, element.ActualWidth, element.ActualHeight))
            {
                return false;
            }

            point = viewerPoint;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryGetCurrentPdfViewerAnchorFromOverlay(out Point anchor)
    {
        anchor = default;
        if (ViewModel.IsContinuousPdfViewMode ||
            PdfEditableOverlayHost.Visibility != Visibility.Visible ||
            PdfEditableOverlayHost.ActualWidth <= 0 ||
            PdfEditableOverlayHost.ActualHeight <= 0 ||
            WorkspaceOverlayLayer.ActualWidth <= 0 ||
            WorkspaceOverlayLayer.ActualHeight <= 0)
        {
            return false;
        }

        var current = Mouse.DirectlyOver as DependencyObject;
        if (current is null || !IsDescendantOf(current, PdfEditableOverlayHost))
        {
            return false;
        }

        var overlayPoint = Mouse.GetPosition(PdfEditableOverlayHost);
        if (!IsPointWithinBounds(overlayPoint, PdfEditableOverlayHost.ActualWidth, PdfEditableOverlayHost.ActualHeight))
        {
            return false;
        }

        try
        {
            var transform = PdfEditableOverlayHost.TransformToAncestor(WorkspaceOverlayLayer);
            var viewerPoint = transform.Transform(overlayPoint);
            if (!IsPointWithinBounds(viewerPoint, WorkspaceOverlayLayer.ActualWidth, WorkspaceOverlayLayer.ActualHeight))
            {
                return false;
            }

            anchor = GetSafeZoomAnchor(viewerPoint);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryGetStoredContinuousZoomAnchor(out Point anchor)
    {
        if (double.IsNaN(_lastContinuousZoomAnchor.X) || double.IsNaN(_lastContinuousZoomAnchor.Y))
        {
            anchor = default;
            return false;
        }

        anchor = ClampAnchorToElement(_lastContinuousZoomAnchor, PdfScrollViewer);
        return true;
    }

    private static bool IsPointWithinBounds(Point point, double width, double height)
    {
        return point.X >= 0 && point.Y >= 0 && point.X <= width && point.Y <= height;
    }

    private static Point ClampAnchorToElement(Point anchorPoint, FrameworkElement element)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return anchorPoint;
        }

        return new Point(
            Math.Clamp(anchorPoint.X, 0, element.ActualWidth),
            Math.Clamp(anchorPoint.Y, 0, element.ActualHeight));
    }

    private void FitPdfIntoWorkspace(bool onlyShrink)
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        UpdateContinuousPageOverlayState();
        UpdateEditableOverlayPlacement();
    }

    private void PdfWorkspaceBorder_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueFitPdfIntoWorkspace(onlyShrink: false);
        QueueSnapToolPaletteToNearestEdge();
        UpdatePdfPageClip();
    }

    private void PdfTouchSurface_OnPreviewTouchDown(object sender, TouchEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace || ViewModel.IsContinuousPdfViewMode || !ShouldHandlePdfViewerGesturesFromHost())
        {
            return;
        }

        if (sender is UIElement touchElement)
        {
            touchElement.CaptureTouch(e.TouchDevice);
        }

        _activePdfTouchPoints[e.TouchDevice.Id] = e.GetTouchPoint(this).Position;

        if (_activePdfTouchPoints.Count == 2)
        {
            BeginPdfTouchZoom();
            e.Handled = true;
            return;
        }

        if (_isPdfTouchZoomActive)
        {
            e.Handled = true;
        }
    }

    private void PdfTouchSurface_OnPreviewTouchMove(object sender, TouchEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace || ViewModel.IsContinuousPdfViewMode || !ShouldHandlePdfViewerGesturesFromHost() || !_activePdfTouchPoints.ContainsKey(e.TouchDevice.Id))
        {
            return;
        }

        if (sender is UIElement touchElement)
        {
            touchElement.CaptureTouch(e.TouchDevice);
        }

        _activePdfTouchPoints[e.TouchDevice.Id] = e.GetTouchPoint(this).Position;

        if (!_isPdfTouchZoomActive || _activePdfTouchPoints.Count < 2)
        {
            return;
        }

        var distance = GetPdfTouchDistance();
        if (distance <= 0 || _pdfTouchZoomStartDistance <= 0)
        {
            return;
        }

        var zoomFactor = Math.Clamp(_pdfTouchZoomStartFactor * (distance / _pdfTouchZoomStartDistance), 0.2, 4.0);
        if (Math.Abs(zoomFactor - ViewModel.ZoomFactor) >= 0.001)
        {
            var midpoint = GetPdfTouchMidpoint();
            var viewerAnchor = TranslatePoint(midpoint, PdfWebView);
            ApplyZoomAtAnchor(zoomFactor, viewerAnchor, updateStatusText: false);
            _pdfTouchZoomStartDistance = distance;
            _pdfTouchZoomStartFactor = zoomFactor;
        }

        e.Handled = true;
    }

    private void PdfTouchSurface_OnPreviewTouchUp(object sender, TouchEventArgs e)
    {
        if (sender is UIElement touchElement)
        {
            touchElement.ReleaseTouchCapture(e.TouchDevice);
        }

        _activePdfTouchPoints.Remove(e.TouchDevice.Id);

        if (_activePdfTouchPoints.Count < 2)
        {
            ResetPdfTouchZoomState();
        }
    }

    private void BeginPdfTouchZoom()
    {
        if (_isPdfTouchZoomActive || _activePdfTouchPoints.Count < 2)
        {
            return;
        }

        _pdfTouchZoomStartDistance = GetPdfTouchDistance();
        _pdfTouchZoomStartFactor = ViewModel.ZoomFactor;
        _isPdfTouchZoomActive = true;
    }

    private double GetPdfTouchDistance()
    {
        if (_activePdfTouchPoints.Count < 2)
        {
            return 0;
        }

        var points = _activePdfTouchPoints.Values.Take(2).ToArray();
        var delta = points[0] - points[1];
        return Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y));
    }

    private Point GetPdfTouchMidpoint()
    {
        if (_activePdfTouchPoints.Count < 2)
        {
            return new Point(ActualWidth / 2, ActualHeight / 2);
        }

        var points = _activePdfTouchPoints.Values.Take(2).ToArray();
        return new Point(
            (points[0].X + points[1].X) / 2,
            (points[0].Y + points[1].Y) / 2);
    }

    private void ResetPdfTouchZoomState()
    {
        _activePdfTouchPoints.Clear();
        _isPdfTouchZoomActive = false;
        _pdfTouchZoomStartDistance = 0;
        _pdfTouchZoomStartFactor = ViewModel.ZoomFactor;
    }

    private void QueueFitPdfIntoWorkspace(bool onlyShrink)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (!onlyShrink)
        {
            _queuedPdfFitOnlyShrink = false;
        }
        else if (!_isPdfFitQueued)
        {
            _queuedPdfFitOnlyShrink = true;
        }

        if (_isPdfFitQueued)
        {
            return;
        }

        _isPdfFitQueued = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _isPdfFitQueued = false;
            var onlyShrinkQueued = _queuedPdfFitOnlyShrink;
            _queuedPdfFitOnlyShrink = false;
            FitPdfIntoWorkspace(onlyShrinkQueued);
        }, DispatcherPriority.Loaded);
    }

    private Task EnsureNativePdfViewerAsync()
    {
        _nativePdfViewerInitTask ??= EnsureNativePdfViewerAsyncCore();
        return _nativePdfViewerInitTask;
    }

    private async Task EnsureNativePdfViewerAsyncCore()
    {
        try
        {
            var assetsFolder = EnsurePdfViewerAssetsFolder();
            if (string.IsNullOrWhiteSpace(assetsFolder))
            {
                ViewModel.StatusText = "PDF viewer assets were not found.";
                LogPdfViewerDiagnostic("assets folder not found");
                return;
            }

            await PdfWebView.EnsureCoreWebView2Async();
            if (PdfWebView.CoreWebView2 is null)
            {
                ViewModel.StatusText = "PDF viewer initialization failed.";
                LogPdfViewerDiagnostic("CoreWebView2 initialization failed");
                return;
            }

            PdfWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                PdfViewerHostName,
                assetsFolder,
                CoreWebView2HostResourceAccessKind.Allow);

            PdfWebView.CoreWebView2.WebMessageReceived -= PdfWebView_WebMessageReceived;
            PdfWebView.CoreWebView2.WebMessageReceived += PdfWebView_WebMessageReceived;
            PdfWebView.CoreWebView2.NavigationStarting -= PdfWebView_NavigationStarting;
            PdfWebView.CoreWebView2.NavigationStarting += PdfWebView_NavigationStarting;
            PdfWebView.CoreWebView2.NavigationCompleted -= PdfWebView_NavigationCompleted;
            PdfWebView.CoreWebView2.NavigationCompleted += PdfWebView_NavigationCompleted;
            PdfWebView.CoreWebView2.SourceChanged -= PdfWebView_SourceChanged;
            PdfWebView.CoreWebView2.SourceChanged += PdfWebView_SourceChanged;
            PdfWebView.CoreWebView2.ContentLoading -= PdfWebView_ContentLoading;
            PdfWebView.CoreWebView2.ContentLoading += PdfWebView_ContentLoading;
            PdfWebView.CoreWebView2.DOMContentLoaded -= PdfWebView_DomContentLoaded;
            PdfWebView.CoreWebView2.DOMContentLoaded += PdfWebView_DomContentLoaded;
            PdfWebView.CoreWebView2.ProcessFailed -= PdfWebView_ProcessFailed;
            PdfWebView.CoreWebView2.ProcessFailed += PdfWebView_ProcessFailed;
            PdfWebView.CoreWebView2.WebResourceRequested -= PdfWebView_WebResourceRequested;
            PdfWebView.CoreWebView2.WebResourceRequested += PdfWebView_WebResourceRequested;
            PdfWebView.CoreWebView2.WebResourceResponseReceived -= PdfWebView_WebResourceResponseReceived;
            PdfWebView.CoreWebView2.WebResourceResponseReceived += PdfWebView_WebResourceResponseReceived;

            PdfWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            PdfWebView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            PdfWebView.CoreWebView2.Settings.IsZoomControlEnabled = false;
            LogPdfViewerDiagnostic("CoreWebView2 ready");
        }
        catch (Exception exception)
        {
            ViewModel.StatusText = $"PDF viewer initialization failed: {exception.Message}";
            LogPdfViewerDiagnostic($"init exception: {exception}");
        }
    }

    private async Task UpdateNativePdfViewerAsync(bool forceReload = false, bool preserveScrollPosition = false)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            _currentPdfDocumentPath = null;
            _isPdfViewerNavigating = false;
            _restorePdfViewerScrollAfterReload = false;
            StopPdfViewerLoadWatchdog();
            return;
        }

        var documentPath = ViewModel.DocumentFilePath;
        if (string.IsNullOrWhiteSpace(documentPath) || !File.Exists(documentPath))
        {
            _currentPdfDocumentPath = null;
            _isPdfViewerNavigating = false;
            _restorePdfViewerScrollAfterReload = false;
            StopPdfViewerLoadWatchdog();
            return;
        }

        await EnsureNativePdfViewerAsync();
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        var assetsFolder = EnsurePdfViewerAssetsFolder();
        if (string.IsNullOrWhiteSpace(assetsFolder))
        {
            ViewModel.StatusText = "PDF viewer assets were not found.";
            StopPdfViewerLoadWatchdog();
            return;
        }

        var viewerDocumentPath = Path.Combine(assetsFolder, "document.pdf");
        try
        {
            File.Copy(documentPath, viewerDocumentPath, true);
            LogPdfViewerDiagnostic($"copied document to {viewerDocumentPath}");
        }
        catch (Exception exception)
        {
            ViewModel.StatusText = $"PDF viewer document copy failed: {exception.Message}";
            StopPdfViewerLoadWatchdog();
            LogPdfViewerDiagnostic($"copy exception: {exception}");
            return;
        }

        var documentChanged = !string.Equals(_currentPdfDocumentPath, documentPath, StringComparison.OrdinalIgnoreCase);
        _currentPdfDocumentPath = documentPath;
        _isPdfViewerReady = false;

        if (preserveScrollPosition)
        {
            _restorePdfViewerScrollLeft = _pdfViewerScrollLeft;
            _restorePdfViewerScrollTop = _pdfViewerScrollTop;
            _restorePdfViewerScrollAfterReload = true;
        }
        else
        {
            _restorePdfViewerScrollAfterReload = false;
        }

        if (!IsPdfViewerPageLoaded(PdfWebView.Source))
        {
            _isPdfViewerNavigating = true;
            BeginPdfViewerLoadWatchdog();
            LogPdfViewerDiagnostic($"navigate {documentPath} -> viewer html");
            PdfWebView.Source = new Uri($"https://{PdfViewerHostName}/pdf-viewer.html?v={PdfViewerCacheBuster}&theme={ThemeService.EffectiveThemeToken}", UriKind.Absolute);
            return;
        }

        if (forceReload || documentChanged)
        {
            _isPdfViewerNavigating = true;
            BeginPdfViewerLoadWatchdog();
            LogPdfViewerDiagnostic($"reload viewer for {documentPath}, force={forceReload}, changed={documentChanged}");
            SendPdfViewerReload();
        }
    }

    private static bool IsPdfViewerPageLoaded(Uri? source)
    {
        if (source is null || !source.IsAbsoluteUri)
        {
            return false;
        }

        return source.AbsoluteUri.StartsWith($"https://{PdfViewerHostName}/pdf-viewer.html", StringComparison.OrdinalIgnoreCase);
    }

    private void BeginPdfViewerLoadWatchdog()
    {
        _pdfViewerLoadTimeoutTimer.Stop();
        _pdfViewerLoadTimeoutTimer.Start();
    }

    private void StopPdfViewerLoadWatchdog()
    {
        _pdfViewerLoadTimeoutTimer.Stop();
    }

    private void PdfViewerLoadTimeoutTimer_OnTick(object? sender, EventArgs e)
    {
        _pdfViewerLoadTimeoutTimer.Stop();

        if (_isPdfViewerReady || !_isPdfViewerNavigating)
        {
            return;
        }

        _isPdfViewerNavigating = false;
        ViewModel.StatusText = "PDF 视图加载超时，请确认本地 pdfjs 资源已复制完成。";
        LogPdfViewerDiagnostic("load timeout");
    }

    private void UpdatePdfPageClip()
    {
        if (WorkspaceOverlayLayer.ActualWidth <= 0 || WorkspaceOverlayLayer.ActualHeight <= 0)
        {
            WorkspaceOverlayLayer.Clip = null;
            return;
        }

        WorkspaceOverlayLayer.Clip = new RectangleGeometry(new Rect(0, 0, WorkspaceOverlayLayer.ActualWidth, WorkspaceOverlayLayer.ActualHeight));
    }

    private string? EnsurePdfViewerAssetsFolder()
    {
        if (_pdfViewerAssetsFolder is not null && Directory.Exists(_pdfViewerAssetsFolder))
        {
            return _pdfViewerAssetsFolder;
        }

        var sourceFolder = Path.Combine(AppContext.BaseDirectory, "PdfViewer");
        if (!Directory.Exists(sourceFolder))
        {
            return null;
        }

        var rootFolder = Path.Combine(Path.GetTempPath(), "InkboardPdfStudio", "PdfViewerHost");
        Directory.CreateDirectory(rootFolder);
        CopyDirectoryContents(sourceFolder, rootFolder);
        _pdfViewerAssetsFolder = rootFolder;
        return _pdfViewerAssetsFolder;
    }

    private static void CopyDirectoryContents(string sourceFolder, string destinationFolder)
    {
        foreach (var directory in Directory.EnumerateDirectories(sourceFolder, "*", SearchOption.AllDirectories))
        {
            var relativeDirectory = Path.GetRelativePath(sourceFolder, directory);
            Directory.CreateDirectory(Path.Combine(destinationFolder, relativeDirectory));
        }

        foreach (var file in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
        {
            var relativeFile = Path.GetRelativePath(sourceFolder, file);
            var destinationFile = Path.Combine(destinationFolder, relativeFile);
            var destinationDirectory = Path.GetDirectoryName(destinationFile);
            if (!string.IsNullOrWhiteSpace(destinationDirectory))
            {
                Directory.CreateDirectory(destinationDirectory);
            }

            File.Copy(file, destinationFile, true);
        }
    }

    private void PdfWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var payload = JsonDocument.Parse(e.WebMessageAsJson);
            var root = payload.RootElement;

            if (root.TryGetProperty("kind", out var kindElement))
            {
                var kind = kindElement.GetString();
                switch (kind)
                {
                    case "ready":
                        LogPdfViewerDiagnostic("message ready");
                        HandlePdfViewerReady();
                        return;
                    case "state":
                        HandlePdfViewerState(root);
                        return;
                    case "zoomShortcut":
                        HandlePdfViewerZoomShortcut(root);
                        return;
                    case "saveShortcut":
                        SaveCurrentPdfToSource(showStatusText: true);
                        return;
                    case "boot":
                        LogPdfViewerDiagnostic($"message boot: {ShortenJson(root)}");
                        return;
                    case "load-start":
                        LogPdfViewerDiagnostic($"message load-start: {ShortenJson(root)}");
                        return;
                    case "load-success":
                        LogPdfViewerDiagnostic($"message load-success: {ShortenJson(root)}");
                        return;
                    case "error":
                        StopPdfViewerLoadWatchdog();
                        _isPdfViewerNavigating = false;
                        _isPdfViewerReady = false;
                        if (root.TryGetProperty("message", out var messageElement))
                        {
                            ViewModel.StatusText = $"PDF viewer: {messageElement.GetString()}";
                        }
                        LogPdfViewerDiagnostic($"message error: {ShortenJson(root)}");
                        return;
                }
            }
        }
        catch
        {
        }
    }

    private void PdfWebView_OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            return;
        }

        if (ViewModel.IsPdfWorkspace && IsPointerOverPdfContentArea())
        {
            if (e.Key == Key.D0 || e.Key == Key.NumPad0)
            {
                HandleZoomReset(GetZoomShortcutAnchorPoint());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Add || e.Key == Key.OemPlus)
            {
                HandleZoomStep(+0.1, GetZoomShortcutAnchorPoint(), updateStatusText: true);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Subtract || e.Key == Key.OemMinus)
            {
                HandleZoomStep(-0.1, GetZoomShortcutAnchorPoint(), updateStatusText: true);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.S)
        {
            SaveCurrentPdfToSource(showStatusText: true);
            e.Handled = true;
        }
    }

    private void HandlePdfViewerReady()
    {
        if (_isPdfViewerReady && !_isPdfViewerNavigating)
        {
            return;
        }

        _isPdfViewerReady = true;
        StopPdfViewerLoadWatchdog();
        SyncPdfViewerToViewModel();
        SyncWorkspaceOverlayState();
        ApplyPdfViewerTheme();
        LogPdfViewerDiagnostic($"viewer ready page={_pdfViewerPageNumber} scale={_pdfViewerScale:F3}");
    }

    private void HandlePdfViewerState(JsonElement root)
    {
        _pdfViewerVersion++;

        _pdfViewerPageNumber = GetIntProperty(root, "pageNumber", _pdfViewerPageNumber);
        _pdfViewerPageCount = GetIntProperty(root, "pageCount", _pdfViewerPageCount);
        _pdfViewerScale = GetDoubleProperty(root, "scale", _pdfViewerScale);
        _pdfViewerScrollTop = GetDoubleProperty(root, "scrollTop", _pdfViewerScrollTop);
        _pdfViewerScrollLeft = GetDoubleProperty(root, "scrollLeft", _pdfViewerScrollLeft);
        _pdfViewerContainerWidth = GetDoubleProperty(root, "containerWidth", _pdfViewerContainerWidth);
        _pdfViewerContainerHeight = GetDoubleProperty(root, "containerHeight", _pdfViewerContainerHeight);

        if (root.TryGetProperty("pageRect", out var pageRect) && pageRect.ValueKind == JsonValueKind.Object)
        {
            var left = GetDoubleProperty(pageRect, "left", _pdfViewerPageRectTopLeft.X);
            var top = GetDoubleProperty(pageRect, "top", _pdfViewerPageRectTopLeft.Y);
            var width = GetDoubleProperty(pageRect, "width", _pdfViewerPageRectSize.Width);
            var height = GetDoubleProperty(pageRect, "height", _pdfViewerPageRectSize.Height);
            _pdfViewerPageRectTopLeft = new Point(left, top);
            _pdfViewerPageRectSize = width > 0 && height > 0 ? new Size(width, height) : Size.Empty;
        }

        if (!_isPdfViewerReady || _isPdfViewerNavigating)
        {
            _isPdfViewerReady = true;
            _isPdfViewerNavigating = false;
            StopPdfViewerLoadWatchdog();
            SyncPdfViewerToViewModel();
            return;
        }

        _isUpdatingFromViewerState = true;
        try
        {
            if (_pdfViewerPageNumber > 0 && ViewModel.CurrentPageNumber != _pdfViewerPageNumber)
            {
                ViewModel.SetCurrentPdfPage(_pdfViewerPageNumber, refreshPreview: false, updateStatusText: false);
            }

            if (_pdfViewerScale > 0 && Math.Abs(ViewModel.ZoomFactor - _pdfViewerScale) > 0.001)
            {
                ViewModel.SetZoomFactor(_pdfViewerScale, updateStatusText: false);
            }
        }
        finally
        {
            _isUpdatingFromViewerState = false;
        }

        UpdateEditableOverlayPlacement();
        TryRestorePdfViewerScrollPosition();
        LogPdfViewerDiagnostic(
            $"viewer state: page={_pdfViewerPageNumber}/{_pdfViewerPageCount} scale={_pdfViewerScale:F3} rect={_pdfViewerPageRectSize.Width:F1}x{_pdfViewerPageRectSize.Height:F1} scroll={_pdfViewerScrollLeft:F1},{_pdfViewerScrollTop:F1}");
    }

    private void PdfWebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        LogPdfViewerDiagnostic($"navigation starting: {e.Uri}");
    }

    private void PdfWebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        LogPdfViewerDiagnostic($"navigation completed: success={e.IsSuccess} status={e.WebErrorStatus}");
    }

    private void PdfWebView_SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        LogPdfViewerDiagnostic($"source changed: is_new_document={e.IsNewDocument}");
    }

    private void PdfWebView_ContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs e)
    {
        LogPdfViewerDiagnostic($"content loading: nav={e.NavigationId} error_page={e.IsErrorPage}");
    }

    private void PdfWebView_DomContentLoaded(object? sender, CoreWebView2DOMContentLoadedEventArgs e)
    {
        LogPdfViewerDiagnostic($"dom content loaded: nav={e.NavigationId}");
        ApplyPdfViewerTheme();
    }

    private void PdfWebView_ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        LogPdfViewerDiagnostic($"process failed: kind={e.ProcessFailedKind} exit={e.ExitCode}");
    }

    private void PdfWebView_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        LogPdfViewerDiagnostic($"resource requested: {e.Request.Uri}");
    }

    private void PdfWebView_WebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            LogPdfViewerDiagnostic($"resource response: {e.Request.Uri} status={e.Response.StatusCode} reason={e.Response.ReasonPhrase}");
        }
        catch
        {
        }
    }

    private void HandlePdfViewerZoomShortcut(JsonElement root)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            return;
        }

        var source = GetStringProperty(root, "source");
        var isReset = GetBooleanProperty(root, "reset", false) || string.Equals(source, "key-reset", StringComparison.OrdinalIgnoreCase);
        var anchorX = GetDoubleProperty(root, "anchorX", double.NaN);
        var anchorY = GetDoubleProperty(root, "anchorY", double.NaN);
        var anchorPoint = double.IsNaN(anchorX) || double.IsNaN(anchorY)
            ? GetZoomShortcutAnchorPoint()
            : new Point(anchorX, anchorY);

        if (isReset)
        {
            HandleZoomReset(anchorPoint);
            return;
        }

        var delta = GetDoubleProperty(root, "delta", 0);
        HandleZoomStep(delta, anchorPoint, updateStatusText: string.Equals(source, "key", StringComparison.OrdinalIgnoreCase));
    }

    private void SyncPdfViewerToViewModel()
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        _isUpdatingFromViewerState = true;
        try
        {
            if (ViewModel.CurrentPageNumber > 0)
            {
                SendPdfViewerPage(ViewModel.CurrentPageNumber);
            }

            if (ViewModel.ZoomFactor > 0)
            {
                SendPdfViewerScale(ViewModel.ZoomFactor);
            }

            if (!_isPdfViewerNavigating)
            {
                TryRestorePdfViewerScrollPosition();
            }
        }
        finally
        {
            _isUpdatingFromViewerState = false;
        }
    }

    private bool CanRestorePdfViewerScrollPosition()
    {
        return _restorePdfViewerScrollAfterReload &&
               _pdfViewerContainerWidth > 0 &&
               _pdfViewerContainerHeight > 0 &&
               _pdfViewerPageRectSize.Width > 0 &&
               _pdfViewerPageRectSize.Height > 0;
    }

    private bool TryRestorePdfViewerScrollPosition()
    {
        if (!CanRestorePdfViewerScrollPosition())
        {
            return false;
        }

        SendPdfViewerScrollTo(_restorePdfViewerScrollLeft, _restorePdfViewerScrollTop);
        _restorePdfViewerScrollAfterReload = false;
        return true;
    }

    private static double GetDoubleProperty(JsonElement element, string propertyName, double fallbackValue)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return fallbackValue;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var number))
        {
            return number;
        }

        if (property.ValueKind == JsonValueKind.String && double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return fallbackValue;
    }

    private static string? GetStringProperty(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        if (property.ValueKind == JsonValueKind.String)
        {
            return property.GetString();
        }

        return property.ToString();
    }

    private static bool GetBooleanProperty(JsonElement element, string propertyName, bool fallbackValue)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return fallbackValue;
        }

        if (property.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (property.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (property.ValueKind == JsonValueKind.String && bool.TryParse(property.GetString(), out var parsed))
        {
            return parsed;
        }

        return fallbackValue;
    }

    private static int GetIntProperty(JsonElement element, string propertyName, int fallbackValue)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return fallbackValue;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number))
        {
            return number;
        }

        if (property.ValueKind == JsonValueKind.String && int.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return fallbackValue;
    }

    private void SendPdfViewerMessage(object message)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        PdfWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    private void SendPdfViewerScroll(double topDelta, double leftDelta)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "scrollBy",
            topDelta,
            leftDelta
        });
    }

    private void SendPdfViewerScrollTo(double left, double top)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "scrollTo",
            left,
            top
        });
    }

    private void SendPdfViewerScale(double scale)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "setScale",
            scale
        });
    }

    private void SendPdfViewerPage(int pageNumber)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "setPage",
            pageNumber
        });
    }

    private void SendPdfViewerZoomAt(double targetScale, Point anchorPoint)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "zoomAt",
            targetScale,
            anchorX = anchorPoint.X,
            anchorY = anchorPoint.Y
        });
    }

    private void SendPdfViewerReload()
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "reload"
        });
    }

    private void SendPdfViewerTheme(string theme)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "setTheme",
            theme
        });
    }

    private void SendPdfViewerInteractionMode(bool allowTextSelection)
    {
        if (PdfWebView.CoreWebView2 is null)
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "setInteractionMode",
            allowTextSelection
        });
    }

    private void LogPdfViewerDiagnostic(string message)
    {
        try
        {
            lock (PdfViewerDiagnosticsLock)
            {
                var directory = Path.GetDirectoryName(PdfViewerDiagnosticsPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(PdfViewerDiagnosticsPath, $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
        }
    }

    private static string ShortenJson(JsonElement root)
    {
        var json = root.GetRawText();
        return json.Length <= 512 ? json : json[..512] + "...";
    }

    private void FloatingOverlayCanvas_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueSnapToolPaletteToNearestEdge();
        PositionToolSettingsPanel();
    }

    private void FocusTopHotspot_OnMouseEnter(object sender, MouseEventArgs e)
    {
        ShowFocusRibbonOverlay();
    }

    private void FocusRibbonOverlay_OnMouseEnter(object sender, MouseEventArgs e)
    {
        _focusRibbonHideTimer.Stop();
    }

    private void FocusRibbonOverlay_OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!ViewModel.IsFocusMode)
        {
            return;
        }

        _focusRibbonHideTimer.Stop();
        _focusRibbonHideTimer.Start();
    }

    private void FocusRibbonHideTimer_OnTick(object? sender, EventArgs e)
    {
        _focusRibbonHideTimer.Stop();
        HideFocusRibbonOverlay();
    }

    private void ContinuousPageInkCanvas_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is InkCanvas inkCanvas)
        {
            ApplyPageInkCanvasMode(inkCanvas);
        }
    }

    private void EditorInkCanvas_OnStrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        if (sender is not InkCanvas inkCanvas || inkCanvas.DataContext is not ContinuousPdfPageItem pageItem)
        {
            if (ViewModel.IsPdfWorkspace)
            {
                NormalizeCapturedStroke(e.Stroke);
                var currentPageState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber, ViewModel.SurfaceWidth, ViewModel.SurfaceHeight);
                currentPageState.Redo.Clear();
                ViewModel.RegisterInkStroke(e.Stroke.StylusPoints);
                _hasPendingSourcePdfEdits = true;
                ScheduleAutoPersistence();
            }

            return;
        }

        NormalizeCapturedStroke(e.Stroke);

        var targetPageState = GetOrCreatePdfPageState(pageItem.PageNumber, pageItem.Width, pageItem.Height);
        targetPageState.Redo.Clear();
        if (ViewModel.CurrentPageNumber != pageItem.PageNumber)
        {
            ViewModel.SetCurrentPdfPage(pageItem.PageNumber, refreshPreview: false, updateStatusText: false);
        }

        ViewModel.RegisterInkStroke(e.Stroke.StylusPoints);
        _hasPendingSourcePdfEdits = true;
        ScheduleAutoPersistence();
        ResetNativePdfInkPreviewBuffer();
        SyncNativePdfInkOverlayState(force: true);
    }

    private void EditorInkCanvas_OnStylusDown(object sender, StylusDownEventArgs e)
    {
        if (sender is not InkCanvas inkCanvas)
        {
            return;
        }

        CaptureStylusZoomAnchor(inkCanvas, e.GetPosition(inkCanvas));
        RefreshPointerUi(inkCanvas, e.GetPosition(inkCanvas), true, e.GetStylusPoints(inkCanvas), force: true);
    }

    private void EditorInkCanvas_OnStylusMove(object sender, StylusEventArgs e)
    {
        if (sender is not InkCanvas inkCanvas)
        {
            return;
        }

        CaptureStylusZoomAnchor(inkCanvas, e.GetPosition(inkCanvas));
        RefreshPointerUi(inkCanvas, e.GetPosition(inkCanvas), true, e.GetStylusPoints(inkCanvas), force: false);
    }

    private void EditorInkCanvas_OnStylusUp(object sender, StylusEventArgs e)
    {
        if (sender is not InkCanvas inkCanvas)
        {
            return;
        }

        CaptureStylusZoomAnchor(inkCanvas, e.GetPosition(inkCanvas));
        RefreshPointerUi(inkCanvas, e.GetPosition(inkCanvas), true, e.GetStylusPoints(inkCanvas), force: true);
    }

    private void EditorInkCanvas_OnStylusInAirMove(object sender, StylusEventArgs e)
    {
        if (sender is not InkCanvas inkCanvas)
        {
            return;
        }

        CaptureStylusZoomAnchor(inkCanvas, e.GetPosition(inkCanvas));
        RefreshPointerUi(inkCanvas, e.GetPosition(inkCanvas), false, null, force: false);
    }

    private void EditorInkCanvas_OnStylusLeave(object sender, StylusEventArgs e)
    {
        ClearPdfViewerInkPointer();
    }

    private void EditorInkCanvas_OnMouseLeave(object sender, MouseEventArgs e)
    {
        ClearPdfViewerInkPointer();
    }

    private void AutoPersistTimer_OnTick(object? sender, EventArgs e)
    {
        _autoPersistTimer.Stop();
        CaptureCurrentWorkspaceState();

        if (_hasPendingRecoverySave)
        {
            _hasPendingRecoverySave = false;
            AutoSaveRecovery();
        }

        var shouldSaveDocumentCache = _hasPendingDocumentCacheSave;
        _hasPendingDocumentCacheSave = false;

        if (!shouldSaveDocumentCache)
        {
            return;
        }

        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        var documentPath = ViewModel.DocumentFilePath;
        var pageStatesSnapshot = ClonePdfPageStates();
        var syncedToSource = !ViewModel.HasUnsavedChanges;
        _ = Task.Run(() => PersistPdfSnapshotInBackground(documentPath, pageStatesSnapshot, syncedToSource));
    }

    private void UndoButton_OnClick(object sender, RoutedEventArgs e) => PerformUndo();

    private void RedoButton_OnClick(object sender, RoutedEventArgs e) => PerformRedo();

    private void ToolsMenuButton_OnClick(object sender, RoutedEventArgs e) => OpenContextMenu((Button)sender);

    private void NavigationMenuButton_OnClick(object sender, RoutedEventArgs e) => OpenContextMenu((Button)sender);

    private void ZoomOutButton_OnClick(object sender, RoutedEventArgs e)
    {
        HandleZoomStep(-0.1, GetZoomButtonAnchorPoint(), updateStatusText: true);
    }

    private void ZoomInButton_OnClick(object sender, RoutedEventArgs e)
    {
        HandleZoomStep(+0.1, GetZoomButtonAnchorPoint(), updateStatusText: true);
    }

    private void ResetZoomButton_OnClick(object sender, RoutedEventArgs e)
    {
        HandleZoomReset(GetZoomButtonAnchorPoint());
    }

    private void HandMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Hand);

    private void PenMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Pen);

    private void HighlighterMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Highlighter);

    private void EraserMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Eraser);

    private void LassoMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Lasso);

    private void TextMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Text);

    private void SignatureMenuItem_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Signature);

    private void HandToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Hand);

    private void PenToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Pen);

    private void HighlighterToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Highlighter);

    private void EraserToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Eraser);

    private void LassoToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Lasso);

    private void TextToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Text);

    private void SignatureToolButton_OnClick(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Signature);

    private void DocumentTabButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DocumentSession document)
        {
            return;
        }

        ViewModel.ActivateDocument(document);
    }

    private void SaveSourceButton_OnClick(object sender, RoutedEventArgs e)
    {
        SaveCurrentPdfToSource(showStatusText: true);
    }

    private void PropertiesButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (SettingsPropertiesPanel.Visibility == Visibility.Visible)
        {
            SettingsPropertiesPanel.Visibility = Visibility.Collapsed;
            return;
        }

        SettingsPropertiesPanel.Visibility = Visibility.Visible;
    }

    private void PreviousPageButton_OnClick(object sender, RoutedEventArgs e)
    {
        MovePdfPage(forward: false, alignForContinuousScroll: false);
    }

    private void NextPageButton_OnClick(object sender, RoutedEventArgs e)
    {
        MovePdfPage(forward: true, alignForContinuousScroll: false);
    }

    private void SaveSessionButton_OnClick(object sender, RoutedEventArgs e)
    {
        SaveCurrentPdfToSource(showStatusText: true);
    }

    private void LoadSessionButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = ViewModel.OpenEditableDialogTitle,
            Filter = "Inkboard session (*.inkboard.json)|*.inkboard.json|JSON files (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
        {
            ViewModel.StatusText = ViewModel.LoadCancelledText;
            return;
        }

        var session = _sessionPersistenceService.Load(dialog.FileName);
        RestoreSession(session, dialog.FileName, false);
    }

    private void ExportPdfButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            ViewModel.StatusText = ViewModel.ExportUnavailableText;
            return;
        }

        CaptureCurrentWorkspaceState();
        var dialog = new SaveFileDialog
        {
            Title = ViewModel.ExportDialogTitle,
            Filter = "PDF files (*.pdf)|*.pdf",
            AddExtension = true,
            DefaultExt = ".pdf",
            FileName = $"{Path.GetFileNameWithoutExtension(ViewModel.DocumentTitleForExport)}-annotated.pdf"
        };

        if (dialog.ShowDialog() != true)
        {
            ViewModel.StatusText = ViewModel.ExportCancelledText;
            return;
        }

        var exportResult = _pdfExportService.ExportPdfWithInk(ViewModel.DocumentFilePath, _pdfPageStates, dialog.FileName);
        ViewModel.StatusText = exportResult.Success
            ? string.Format(ViewModel.ExportFinishedFormat, exportResult.OutputPath)
            : string.Format(ViewModel.ExportFailedFormat, exportResult.Message);
    }

    private void CommitPdfButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            ViewModel.StatusText = ViewModel.CommitUnavailableText;
            return;
        }

        CaptureCurrentWorkspaceState();
        var dialog = new SaveFileDialog
        {
            Title = ViewModel.CommitDialogTitle,
            Filter = "PDF files (*.pdf)|*.pdf",
            AddExtension = true,
            DefaultExt = ".pdf",
            FileName = $"{Path.GetFileNameWithoutExtension(ViewModel.DocumentTitleForExport)}-committed.pdf"
        };

        if (dialog.ShowDialog() != true)
        {
            ViewModel.StatusText = ViewModel.CommitCancelledText;
            return;
        }

        var exportResult = _pdfExportService.ExportPdfWithInk(ViewModel.DocumentFilePath, _pdfPageStates, dialog.FileName);
        if (!exportResult.Success || string.IsNullOrWhiteSpace(exportResult.OutputPath))
        {
            ViewModel.StatusText = string.Format(ViewModel.CommitFailedFormat, exportResult.Message);
            return;
        }

        var metadataPath = Path.ChangeExtension(dialog.FileName, ".inkcommit.json");
        var metadata = new CommitPackageMetadata
        {
            SourcePdfPath = ViewModel.DocumentFilePath,
            OutputPdfPath = exportResult.OutputPath,
            ExportMode = "FlattenedAnnotatedPdf",
            PageCount = ViewModel.TotalPageCount,
            StrokeCount = _pdfPageStates.Values.Sum(state => state.Ink.Count),
            CommittedAt = DateTimeOffset.Now,
            PageInkPayloads = SerializePageInkPayloads()
        };

        _commitPackageService.WriteMetadata(metadataPath, metadata);
        ViewModel.NotifyCommittedPdfCreated();
        ViewModel.StatusText = string.Format(ViewModel.CommitFinishedFormat, exportResult.OutputPath, metadataPath);
        AutoSaveRecovery();
    }

    private void PdfScrollViewer_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.ActiveTool != EditorTool.Hand)
        {
            return;
        }

        _isHandPanning = true;
        _handPanStartPoint = e.GetPosition(PdfScrollViewer);
        _handPanStartHorizontalOffset = PdfScrollViewer.HorizontalOffset;
        _handPanStartVerticalOffset = PdfScrollViewer.VerticalOffset;
        PdfScrollViewer.Cursor = InputCursors.ScrollAll;
        PdfScrollViewer.CaptureMouse();
        e.Handled = true;
    }

    private void PdfScrollViewer_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isHandPanning)
        {
            return;
        }

        var currentPoint = e.GetPosition(PdfScrollViewer);
        var delta = currentPoint - _handPanStartPoint;
        PdfScrollViewer.ScrollToHorizontalOffset(Math.Max(0, _handPanStartHorizontalOffset - delta.X));
        PdfScrollViewer.ScrollToVerticalOffset(Math.Max(0, _handPanStartVerticalOffset - delta.Y));
    }

    private void PdfScrollViewer_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        StopHandPanning();
    }

    private void PdfScrollViewer_OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_isHandPanning)
        {
            StopHandPanning();
        }
    }

    private void StopHandPanning()
    {
        _isHandPanning = false;
        PdfScrollViewer.ReleaseMouseCapture();
        UpdatePdfInteractionMode();
    }

    private void PdfScrollViewer_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ViewModel.IsPdfWorkspace || !ViewModel.IsContinuousPdfViewMode || _isContinuousScrollTransition)
        {
            return;
        }

        SyncCurrentPageFromContinuousScroll();
        UpdateEditableOverlayPlacement();
    }

    private void PdfScrollViewer_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_isRightButtonLassoActive)
        {
            e.Handled = true;
            return;
        }

        if (TryHandleZoomShortcut(e.Delta, GetZoomShortcutAnchorPoint()))
        {
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.Key == Key.Z)
        {
            PerformUndo();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.Key == Key.Y)
        {
            PerformRedo();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.Key == Key.O)
        {
            ViewModel.OpenPdfCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.Key == Key.S)
        {
            SaveCurrentPdfToSource(showStatusText: true);
            e.Handled = true;
            return;
        }

        if (ViewModel.IsPdfWorkspace && IsPointerOverPdfContentArea() && !PdfWebView.IsKeyboardFocusWithin)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && (e.Key == Key.D0 || e.Key == Key.NumPad0))
            {
                HandleZoomReset(GetZoomShortcutAnchorPoint());
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && (e.Key == Key.Add || e.Key == Key.OemPlus))
            {
                HandleZoomStep(+0.1, GetZoomShortcutAnchorPoint(), updateStatusText: true);
                e.Handled = true;
                return;
            }

            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && (e.Key == Key.Subtract || e.Key == Key.OemMinus))
            {
                HandleZoomStep(-0.1, GetZoomShortcutAnchorPoint(), updateStatusText: true);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F11)
        {
            ViewModel.ToggleShellModeCommand.Execute(null);
            ApplyShellMode();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void PerformUndo()
    {
        var currentState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber);
        if (currentState.Ink.Count == 0)
        {
            ViewModel.SyncUndoRedo(false, currentState.Redo.Count > 0);
            return;
        }

        var stroke = currentState.Ink[^1];
        currentState.Ink.Remove(stroke);
        currentState.Redo.Add(stroke.Clone());
        CaptureCurrentWorkspaceState();
        ViewModel.NotifyUndoPerformed(currentState.Ink.Count, currentState.Redo.Count);
        _hasPendingSourcePdfEdits = true;
        ViewModel.SyncUndoRedo(currentState.Ink.Count > 0, currentState.Redo.Count > 0);
        ScheduleAutoPersistence();
        SyncNativePdfInkOverlayState(force: true);
    }

    private void PerformRedo()
    {
        var currentState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber);
        if (currentState.Redo.Count == 0)
        {
            ViewModel.SyncUndoRedo(currentState.Ink.Count > 0, false);
            return;
        }

        var stroke = currentState.Redo[^1];
        currentState.Redo.Remove(stroke);
        currentState.Ink.Add(stroke.Clone());
        CaptureCurrentWorkspaceState();
        ViewModel.NotifyRedoPerformed(currentState.Ink.Count, currentState.Redo.Count);
        _hasPendingSourcePdfEdits = true;
        ViewModel.SyncUndoRedo(currentState.Ink.Count > 0, currentState.Redo.Count > 0);
        ScheduleAutoPersistence();
        SyncNativePdfInkOverlayState(force: true);
    }

    private void CaptureCurrentWorkspaceState(bool allowHiddenPdfCanvas = false)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            _whiteboardState.SurfaceWidth = ViewModel.SurfaceWidth;
            _whiteboardState.SurfaceHeight = ViewModel.SurfaceHeight;
            return;
        }

        if (string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        var currentState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber);
        if (ViewModel.SurfaceWidth > 0 && ViewModel.SurfaceHeight > 0)
        {
            currentState.SurfaceWidth = ViewModel.SurfaceWidth;
            currentState.SurfaceHeight = ViewModel.SurfaceHeight;
        }
    }

    private void LoadActiveWorkspaceState()
    {
        if (_isLoadingWorkspaceState)
        {
            return;
        }

        _isLoadingWorkspaceState = true;
        try
        {
            if (ViewModel.IsPdfWorkspace)
            {
                NormalizeCurrentPdfPageStateSize();
                var pdfState = GetOrCreatePdfPageState(ViewModel.CurrentPageNumber);
            if (pdfState.SurfaceWidth > 0 && pdfState.SurfaceHeight > 0)
            {
                ViewModel.SetPdfSurfaceSize(pdfState.SurfaceWidth, pdfState.SurfaceHeight);
            }

            ViewModel.NotifyVisibleStrokeCountChanged(pdfState.Ink.Count);
            ViewModel.SyncUndoRedo(pdfState.Ink.Count > 0, pdfState.Redo.Count > 0);
            ResetNativePdfInkPreviewBuffer();
            SyncNativePdfInkOverlayState(force: true);
        }
        else
        {
            ViewModel.NotifyVisibleStrokeCountChanged(_whiteboardState.Ink.Count);
            ViewModel.SyncUndoRedo(_whiteboardState.Ink.Count > 0, _whiteboardState.Redo.Count > 0);
            }
        }
        finally
        {
            _isLoadingWorkspaceState = false;
        }
    }

    private void HandleActiveDocumentChanged()
    {
        var previousDocument = _loadedDocumentSession;
        if (previousDocument is not null && !ReferenceEquals(previousDocument, ViewModel.ActiveDocument))
        {
            previousDocument.PdfPageStates = _pdfPageStates.ToDictionary(
                pair => pair.Key,
                pair => ToCanvasStateData(pair.Value));
            previousDocument.WhiteboardState = ToCanvasStateData(_whiteboardState);
            previousDocument.HasPendingSourcePdfEdits = _hasPendingSourcePdfEdits;

            if (!string.IsNullOrWhiteSpace(previousDocument.FilePath))
            {
                var previousSnapshot = ClonePdfPageStates();
                var syncedToSource = !(previousDocument.HasUnsavedChanges || previousDocument.HasPendingSourcePdfEdits);
                _ = Task.Run(() => PersistPdfSnapshotInBackground(previousDocument.FilePath, previousSnapshot, syncedToSource));
            }
        }

        _loadedDocumentSession = ViewModel.ActiveDocument;
        _lastDocumentPath = _loadedDocumentSession?.FilePath;

        if (_loadedDocumentSession is null || string.IsNullOrWhiteSpace(_loadedDocumentSession.FilePath))
        {
            _pdfPageStates = new Dictionary<int, CanvasWorkspaceState>();
            _whiteboardState = new CanvasWorkspaceState
            {
                SurfaceWidth = 2200,
                SurfaceHeight = 1600
            };
            _hasPendingSourcePdfEdits = false;
            ViewModel.SetZoomFactor(1.0, updateStatusText: false);
            ViewModel.ClearContinuousPdfPages();
            ViewModel.ClearRenderedPagePreview();
            ViewModel.SyncUndoRedo(false, false);
            return;
        }

        _pdfPageStates = _loadedDocumentSession.RuntimePdfPageStates;
        _whiteboardState = _loadedDocumentSession.RuntimeWhiteboardState;

        _isSwitchingDocument = true;
        try
        {
            ViewModel.SetZoomFactor(_loadedDocumentSession.ZoomFactor <= 0 ? 1.0 : _loadedDocumentSession.ZoomFactor, updateStatusText: false);
            TryRestoreDocumentEditableState();
            ViewModel.ReloadCurrentPdfPreview();
            RefreshContinuousPdfPages();
            _ = UpdateNativePdfViewerAsync();
            QueueFitPdfIntoWorkspace(onlyShrink: false);
            UpdatePdfInteractionMode();
            AutoSaveRecovery();
            AutoSaveDocumentWorkspaceCache();
        }
        finally
        {
            _isSwitchingDocument = false;
        }
    }

    private void RefreshContinuousPdfPages()
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            ViewModel.ClearContinuousPdfPages();
            return;
        }

        if (!ViewModel.IsContinuousPdfViewMode)
        {
            ViewModel.ClearContinuousPdfPages();
            ViewModel.ReloadCurrentPdfPreview();
            LoadActiveWorkspaceState();
            return;
        }

        CaptureCurrentWorkspaceState(allowHiddenPdfCanvas: true);

        var pages = new List<ContinuousPdfPageItem>();
        var totalPages = Math.Max(ViewModel.TotalPageCount, 1);
        for (var pageNumber = 1; pageNumber <= totalPages; pageNumber++)
        {
            var pageSize = _pdfDocumentInspectionService.GetPageSize(ViewModel.DocumentFilePath, pageNumber);
            var width = pageSize.Width > 0 ? pageSize.Width * PdfPointsToCssPixels : ViewModel.SurfaceWidth;
            var height = pageSize.Height > 0 ? pageSize.Height * PdfPointsToCssPixels : ViewModel.SurfaceHeight;
            var renderResult = _pdfPreviewRenderService.RenderPagePreview(ViewModel.DocumentFilePath, pageNumber);
            ImageSource? preview = null;

            if (renderResult.Success && !string.IsNullOrWhiteSpace(renderResult.OutputImagePath) && File.Exists(renderResult.OutputImagePath))
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(renderResult.OutputImagePath, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();

                preview = bitmap;
            }

            var pageState = GetOrCreatePdfPageState(pageNumber, width, height);
            pages.Add(new ContinuousPdfPageItem
            {
                PageNumber = pageNumber,
                Preview = preview,
                Width = width,
                Height = height,
                Ink = pageState.Ink
            });
        }

        ViewModel.SetContinuousPdfPages(pages);
        UpdateContinuousPageOverlayState();
        LoadActiveWorkspaceState();
        SyncWorkspaceOverlayState();
        Dispatcher.BeginInvoke(RefreshContinuousPageInkCanvasModes, DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(() => ScrollToContinuousPage(ViewModel.CurrentPageNumber), DispatcherPriority.Loaded);
    }

    private CanvasWorkspaceState GetOrCreatePdfPageState(int pageNumber, double width = 0, double height = 0)
    {
        if (!_pdfPageStates.TryGetValue(pageNumber, out var pageState))
        {
            pageState = new CanvasWorkspaceState();
            _pdfPageStates[pageNumber] = pageState;
        }

        if (width > 0 && height > 0)
        {
            ResizeWorkspaceState(pageState, width, height);
        }

        return pageState;
    }

    private void NormalizeCurrentPdfPageStateSize()
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        var pageSize = _pdfDocumentInspectionService.GetPageSize(ViewModel.DocumentFilePath, ViewModel.CurrentPageNumber);
        if (pageSize.Width <= 0 || pageSize.Height <= 0)
        {
            return;
        }

        ResizeWorkspaceState(GetOrCreatePdfPageState(ViewModel.CurrentPageNumber), pageSize.Width * PdfPointsToCssPixels, pageSize.Height * PdfPointsToCssPixels);
    }

    private static void ResizeWorkspaceState(CanvasWorkspaceState state, double targetWidth, double targetHeight)
    {
        if (targetWidth <= 0 || targetHeight <= 0)
        {
            return;
        }

        if (state.SurfaceWidth > 0 && state.SurfaceHeight > 0)
        {
            if (Math.Abs(state.SurfaceWidth - targetWidth) < 0.01 && Math.Abs(state.SurfaceHeight - targetHeight) < 0.01)
            {
                return;
            }

            var scaleX = targetWidth / state.SurfaceWidth;
            var scaleY = targetHeight / state.SurfaceHeight;
            if (state.Ink.Count > 0)
            {
                state.Ink.Transform(new Matrix(scaleX, 0, 0, scaleY, 0, 0), true);
            }

            if (state.Redo.Count > 0)
            {
                state.Redo.Transform(new Matrix(scaleX, 0, 0, scaleY, 0, 0), true);
            }
        }

        state.SurfaceWidth = targetWidth;
        state.SurfaceHeight = targetHeight;
    }

    private void ScrollToContinuousPage(int pageNumber)
    {
        if (!ViewModel.IsContinuousPdfViewMode || ViewModel.ContinuousPdfPages.Count == 0)
        {
            return;
        }

        var clampedPage = Math.Clamp(pageNumber, 1, ViewModel.ContinuousPdfPages.Count);
        var offset = 0d;
        for (var index = 0; index < clampedPage - 1; index++)
        {
            offset += (ViewModel.ContinuousPdfPages[index].Height * ViewModel.ZoomFactor) + 10;
        }

        PdfScrollViewer.ScrollToVerticalOffset(Math.Max(0, offset));
    }

    private void SyncCurrentPageFromContinuousScroll()
    {
        if (!ViewModel.IsContinuousPdfViewMode || ViewModel.ContinuousPdfPages.Count == 0)
        {
            return;
        }

        var probe = PdfScrollViewer.VerticalOffset + (PdfScrollViewer.ViewportHeight * 0.35);
        var accumulated = 0d;
        var targetPage = 1;

        foreach (var page in ViewModel.ContinuousPdfPages)
        {
            accumulated += (page.Height * ViewModel.ZoomFactor) + 10;
            if (probe <= accumulated)
            {
                targetPage = page.PageNumber;
                break;
            }

            targetPage = page.PageNumber;
        }

        if (targetPage == ViewModel.CurrentPageNumber)
        {
            return;
        }

        CaptureCurrentWorkspaceState();
        ViewModel.SetCurrentPdfPage(targetPage, refreshPreview: false, updateStatusText: false);
        LoadActiveWorkspaceState();
    }

    private void SelectTool(EditorTool tool)
    {
        switch (tool)
        {
            case EditorTool.Hand:
                ViewModel.SelectHandToolCommand.Execute(null);
                break;
            case EditorTool.Pen:
                ViewModel.SelectPenToolCommand.Execute(null);
                break;
            case EditorTool.Highlighter:
                ViewModel.SelectHighlighterToolCommand.Execute(null);
                break;
            case EditorTool.Eraser:
                ViewModel.SelectEraserToolCommand.Execute(null);
                break;
            case EditorTool.Lasso:
                ViewModel.SelectLassoToolCommand.Execute(null);
                break;
            case EditorTool.Text:
                ViewModel.SelectTextToolCommand.Execute(null);
                break;
            case EditorTool.Signature:
                ViewModel.SelectSignatureToolCommand.Execute(null);
                break;
        }

        ApplyWorkspaceMode();
        RefreshToolPaletteSelection();
        SyncToolSettingsControls();
    }

    private void RefreshToolPaletteSelection()
    {
        ApplyToolButtonState(HandToolButton, EditorTool.Hand);
        ApplyToolButtonState(PenToolButton, EditorTool.Pen);
        ApplyToolButtonState(HighlighterToolButton, EditorTool.Highlighter);
        ApplyToolButtonState(EraserToolButton, EditorTool.Eraser);
        ApplyToolButtonState(LassoToolButton, EditorTool.Lasso);
        ApplyToolButtonState(TextToolButton, EditorTool.Text);
        ApplyToolButtonState(SignatureToolButton, EditorTool.Signature);
    }

    private void ApplyToolButtonState(Button button, EditorTool tool)
    {
        button.Background = ViewModel.GetToolSelectionBrush(tool);
        button.Foreground = ViewModel.GetToolForegroundBrush(tool);
        button.BorderBrush = tool == ViewModel.ActiveTool
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("AccentSoftBrush");
    }

    private void OnThemeServiceChanged(object? sender, EventArgs e)
    {
        RefreshToolPaletteSelection();
        if (ToolSettingsPanel.Visibility == Visibility.Visible)
        {
            PositionToolSettingsPanel();
        }

        ApplyPdfViewerTheme();
    }

    private void ApplyPdfViewerTheme()
    {
        SendPdfViewerTheme(ThemeService.EffectiveThemeToken);
    }

    private void SyncToolSettingsControls()
    {
        _isUpdatingToolControls = true;
        ThicknessSlider.Value = ViewModel.SelectedToolThickness;
        OpacitySlider.Value = ViewModel.SelectedToolOpacity;
        _isUpdatingToolControls = false;
    }

    private void ToolOptionsButton_OnClick(object sender, RoutedEventArgs e)
    {
        SyncToolSettingsControls();
        if (ToolSettingsPanel.Visibility == Visibility.Visible)
        {
            ToolSettingsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        ToolSettingsPanel.Visibility = Visibility.Visible;
        PositionToolSettingsPanel();
    }

    private void ColorSwatchButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string colorCode)
        {
            return;
        }

        var color = (Color)ColorConverter.ConvertFromString(colorCode);
        ViewModel.SetActiveToolColor(color);
        ApplyWorkspaceMode();
        ViewModel.MarkDirty(true);
        ScheduleAutoPersistence();
    }

    private void ColorWheelButton_OnClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true
        };

        if (dialog.ShowDialog() != Forms.DialogResult.OK)
        {
            return;
        }

        var selectedColor = Color.FromArgb(dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
        ViewModel.SetActiveToolColor(selectedColor);
        ApplyWorkspaceMode();
        ViewModel.MarkDirty(true);
        ScheduleAutoPersistence();
    }

    private void ThicknessSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingToolControls || !IsLoaded)
        {
            return;
        }

        ViewModel.SetActiveToolThickness(e.NewValue);
        ApplyWorkspaceMode();
        ViewModel.MarkDirty(true);
        ScheduleAutoPersistence();
    }

    private void OpacitySlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingToolControls || !IsLoaded)
        {
            return;
        }

        ViewModel.SetActiveToolOpacity(e.NewValue);
        ApplyWorkspaceMode();
        ViewModel.MarkDirty(true);
        ScheduleAutoPersistence();
    }

    private void ApplyToolPaletteDockLayout(string? edge)
    {
        var isVertical = edge is "Left" or "Right";
        FloatingToolPalettePanel.Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal;
        PdfNavigationClusterPanel.Orientation = isVertical ? Orientation.Vertical : Orientation.Horizontal;
        PdfNavigationClusterBorder.Margin = isVertical ? new Thickness(0, 4, 0, 0) : new Thickness(4, 0, 0, 0);
        ToolPaletteDragThumb.Margin = isVertical ? new Thickness(0, 0, 0, 3) : new Thickness(0, 0, 3, 0);
        PositionToolSettingsPanel();
    }

    private void PositionToolSettingsPanel()
    {
        if (ToolSettingsPanel.Visibility != Visibility.Visible || FloatingOverlayCanvas.ActualWidth <= 0 || FloatingOverlayCanvas.ActualHeight <= 0 || FloatingToolPalette.ActualWidth <= 0 || FloatingToolPalette.ActualHeight <= 0)
        {
            return;
        }

        var panelWidth = ToolSettingsPanel.ActualWidth > 0 ? ToolSettingsPanel.ActualWidth : ToolSettingsPanel.Width;
        var panelHeight = ToolSettingsPanel.ActualHeight > 0 ? ToolSettingsPanel.ActualHeight : 420;
        var paletteLeft = double.IsNaN(Canvas.GetLeft(FloatingToolPalette)) ? 0 : Canvas.GetLeft(FloatingToolPalette);
        var paletteTop = double.IsNaN(Canvas.GetTop(FloatingToolPalette)) ? 0 : Canvas.GetTop(FloatingToolPalette);
        var paletteRight = paletteLeft + FloatingToolPalette.ActualWidth;
        var preferredLeft = paletteRight + 8;
        var left = preferredLeft;
        if (left + panelWidth > FloatingOverlayCanvas.ActualWidth)
        {
            left = Math.Max(0, paletteLeft - panelWidth - 8);
        }

        var top = Clamp(paletteTop, 0, Math.Max(0, FloatingOverlayCanvas.ActualHeight - panelHeight));
        Canvas.SetLeft(ToolSettingsPanel, left);
        Canvas.SetTop(ToolSettingsPanel, top);
    }

    private void ToolPaletteDragThumb_OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        const double edgeInset = 0;
        var left = double.IsNaN(Canvas.GetLeft(FloatingToolPalette)) ? 0 : Canvas.GetLeft(FloatingToolPalette);
        var top = double.IsNaN(Canvas.GetTop(FloatingToolPalette)) ? 0 : Canvas.GetTop(FloatingToolPalette);
        Canvas.SetLeft(FloatingToolPalette, Clamp(left + e.HorizontalChange, edgeInset, Math.Max(edgeInset, FloatingOverlayCanvas.ActualWidth - FloatingToolPalette.ActualWidth - edgeInset)));
        Canvas.SetTop(FloatingToolPalette, Clamp(top + e.VerticalChange, edgeInset, Math.Max(edgeInset, FloatingOverlayCanvas.ActualHeight - FloatingToolPalette.ActualHeight - edgeInset)));
        PositionToolSettingsPanel();
    }

    private void ToolPaletteDragThumb_OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        QueueSnapToolPaletteToNearestEdge();
    }

    private void QueueSnapToolPaletteToNearestEdge()
    {
        if (!IsLoaded || _isToolPaletteSnapQueued)
        {
            return;
        }

        _isToolPaletteSnapQueued = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _isToolPaletteSnapQueued = false;
            SnapToolPaletteToNearestEdge();
        }, DispatcherPriority.Loaded);
    }

    private void SnapToolPaletteToNearestEdge()
    {
        if (_isSnappingToolPalette)
        {
            return;
        }

        if (FloatingOverlayCanvas.ActualWidth <= 0 || FloatingOverlayCanvas.ActualHeight <= 0 || FloatingToolPalette.ActualWidth <= 0 || FloatingToolPalette.ActualHeight <= 0)
        {
            return;
        }

        _isSnappingToolPalette = true;
        try
        {
            const double edgeInset = 0;
            const double dockThreshold = 72;
            var left = double.IsNaN(Canvas.GetLeft(FloatingToolPalette)) ? Math.Max(edgeInset, FloatingOverlayCanvas.ActualWidth - FloatingToolPalette.ActualWidth - edgeInset) : Canvas.GetLeft(FloatingToolPalette);
            var top = double.IsNaN(Canvas.GetTop(FloatingToolPalette)) ? 0 : Canvas.GetTop(FloatingToolPalette);
            var rightDistance = Math.Max(0, FloatingOverlayCanvas.ActualWidth - left - FloatingToolPalette.ActualWidth);
            var bottomDistance = Math.Max(0, FloatingOverlayCanvas.ActualHeight - top - FloatingToolPalette.ActualHeight);
            var candidates = new Dictionary<string, double>();
            if (left <= dockThreshold) candidates["Left"] = left;
            if (rightDistance <= dockThreshold) candidates["Right"] = rightDistance;
            if (top <= dockThreshold) candidates["Top"] = top;
            if (bottomDistance <= dockThreshold) candidates["Bottom"] = bottomDistance;

            if (candidates.Count == 0)
            {
                _dockedToolEdge = null;
                ApplyToolPaletteDockLayout(null);
                return;
            }

            var edge = candidates.OrderBy(pair => pair.Value).First().Key;
            _dockedToolEdge = edge;
            ApplyToolPaletteDockLayout(edge);
            FloatingToolPalette.UpdateLayout();
            left = Clamp(left, edgeInset, Math.Max(edgeInset, FloatingOverlayCanvas.ActualWidth - FloatingToolPalette.ActualWidth - edgeInset));
            top = Clamp(top, edgeInset, Math.Max(edgeInset, FloatingOverlayCanvas.ActualHeight - FloatingToolPalette.ActualHeight - edgeInset));

            switch (edge)
            {
                case "Left":
                    Canvas.SetLeft(FloatingToolPalette, edgeInset);
                    Canvas.SetTop(FloatingToolPalette, top);
                    break;
                case "Right":
                    Canvas.SetLeft(FloatingToolPalette, Math.Max(edgeInset, FloatingOverlayCanvas.ActualWidth - FloatingToolPalette.ActualWidth - edgeInset));
                    Canvas.SetTop(FloatingToolPalette, top);
                    break;
                case "Bottom":
                    Canvas.SetTop(FloatingToolPalette, Math.Max(edgeInset, FloatingOverlayCanvas.ActualHeight - FloatingToolPalette.ActualHeight - edgeInset));
                    Canvas.SetLeft(FloatingToolPalette, left);
                    break;
                default:
                    Canvas.SetTop(FloatingToolPalette, edgeInset);
                    Canvas.SetLeft(FloatingToolPalette, left);
                    break;
            }

            PositionToolSettingsPanel();
        }
        finally
        {
            _isSnappingToolPalette = false;
        }
    }

    private bool MovePdfPage(bool forward, bool alignForContinuousScroll)
    {
        if (!ViewModel.IsPdfWorkspace)
        {
            return false;
        }

        if (ViewModel.IsContinuousPdfViewMode)
        {
            var targetPage = ViewModel.CurrentPageNumber + (forward ? 1 : -1);
            if (targetPage < 1 || targetPage > Math.Max(ViewModel.TotalPageCount, 1))
            {
                return false;
            }

            CaptureCurrentWorkspaceState();
            ViewModel.SetCurrentPdfPage(targetPage, refreshPreview: false, updateStatusText: true);
            LoadActiveWorkspaceState();
            Dispatcher.BeginInvoke(() => ScrollToContinuousPage(ViewModel.CurrentPageNumber), DispatcherPriority.Loaded);
            ScheduleAutoPersistence();
            return true;
        }

        CaptureCurrentWorkspaceState();
        var moved = forward ? ViewModel.TryMoveToNextPage() : ViewModel.TryMoveToPreviousPage();
        if (!moved)
        {
            return false;
        }

        _isContinuousScrollTransition = alignForContinuousScroll;
        _lastContinuousPageSwitchUtc = DateTime.UtcNow;
        LoadActiveWorkspaceState();
        Dispatcher.BeginInvoke(() =>
        {
            if (alignForContinuousScroll)
            {
                if (forward)
                {
                    PdfScrollViewer.ScrollToHome();
                }
                else
                {
                    PdfScrollViewer.ScrollToVerticalOffset(PdfScrollViewer.ScrollableHeight);
                }
            }
            else
            {
                PdfScrollViewer.ScrollToHome();
            }

            Dispatcher.BeginInvoke(() =>
            {
                _isContinuousScrollTransition = false;
            }, DispatcherPriority.Background);
        }, DispatcherPriority.Loaded);
        ScheduleAutoPersistence();
        return true;
    }

    private bool TrySaveManualSession(bool forceChoosePath)
    {
        var targetPath = ViewModel.CurrentSessionPath;
        if (forceChoosePath || string.IsNullOrWhiteSpace(targetPath))
        {
            var dialog = new SaveFileDialog
            {
                Title = ViewModel.SaveEditableDialogTitle,
                Filter = "Inkboard session (*.inkboard.json)|*.inkboard.json|JSON files (*.json)|*.json",
                AddExtension = true,
                DefaultExt = ".inkboard.json",
                FileName = "session.inkboard.json"
            };

            if (dialog.ShowDialog() != true)
            {
                ViewModel.StatusText = ViewModel.SaveCancelledText;
                return false;
            }

            targetPath = dialog.FileName;
        }

        CaptureCurrentWorkspaceState();
        var session = CreateSessionSnapshot();
        _sessionPersistenceService.Save(targetPath!, session);
        ViewModel.SetSessionPath(targetPath);
        ViewModel.MarkSaved(false);
        ViewModel.StatusText = string.Format(ViewModel.SaveFinishedFormat, targetPath);
        AutoSaveRecovery();
        return true;
    }

    private EditorSessionData CreateSessionSnapshot()
    {
        var pageStates = _pdfPageStates.ToDictionary(
            pair => pair.Key,
            pair => ToCanvasStateData(pair.Value));

        return ViewModel.CreateSessionData(pageStates, ToCanvasStateData(_whiteboardState));
    }

    private WorkspaceRecoveryData? CreateWorkspaceRecoverySnapshot()
    {
        var recoveryDocuments = new List<EditorSessionData>();
        var activeDocument = ViewModel.ActiveDocument;

        foreach (var document in ViewModel.OpenDocuments)
        {
            recoveryDocuments.Add(CreateDocumentSnapshot(document, ReferenceEquals(document, activeDocument)));
        }

        if (recoveryDocuments.Count == 0)
        {
            var fallbackSession = CreateSessionSnapshot();
            if (!HasMeaningfulSession(fallbackSession))
            {
                return null;
            }

            recoveryDocuments.Add(fallbackSession);
        }

        return new WorkspaceRecoveryData
        {
            ShellMode = ViewModel.IsFocusMode ? ShellMode.Focus : ShellMode.Professional,
            ActiveDocumentPath = activeDocument.FilePath,
            OpenDocuments = recoveryDocuments
        };
    }

    private EditorSessionData CreateDocumentSnapshot(DocumentSession document, bool preferRuntimeState)
    {
        var useRuntimeState = preferRuntimeState
            || document.RuntimePdfPageStates.Count > 0
            || document.RuntimeWhiteboardState.Ink.Count > 0
            || document.RuntimeWhiteboardState.Redo.Count > 0;

        var pageStates = useRuntimeState
            ? document.RuntimePdfPageStates.ToDictionary(
                pair => pair.Key,
                pair => ToCanvasStateData(pair.Value))
            : document.PdfPageStates.ToDictionary(
                pair => pair.Key,
                pair => CloneCanvasStateData(pair.Value));

        var whiteboardState = useRuntimeState
            ? ToCanvasStateData(document.RuntimeWhiteboardState)
            : CloneCanvasStateData(document.WhiteboardState);

        return new EditorSessionData
        {
            DocumentPath = document.FilePath,
            DocumentTitle = document.Title,
            WorkspaceMode = document.WorkspaceMode,
            ShellMode = document.ShellMode,
            HasCommittedInk = document.HasCommittedInk,
            HasUnsavedChanges = document.HasUnsavedChanges,
            HasPendingSourcePdfEdits = document.HasPendingSourcePdfEdits,
            ZoomFactor = document.ZoomFactor,
            CurrentPage = document.CurrentPage,
            PageCount = document.PageCount,
            CurrentSessionPath = document.CurrentSessionPath,
            WhiteboardState = whiteboardState,
            PdfPageStates = pageStates
        };
    }

    private static CanvasStateData CloneCanvasStateData(CanvasStateData state) => new()
    {
        InkPayload = state.InkPayload,
        RedoPayload = state.RedoPayload,
        SurfaceWidth = state.SurfaceWidth,
        SurfaceHeight = state.SurfaceHeight
    };

    private static bool HasMeaningfulSession(EditorSessionData session)
    {
        return !string.IsNullOrWhiteSpace(session.DocumentPath)
            || !string.IsNullOrWhiteSpace(session.CurrentSessionPath)
            || session.PageCount > 0
            || session.HasCommittedInk
            || session.HasUnsavedChanges
            || session.HasPendingSourcePdfEdits
            || session.PdfPageStates.Count > 0
            || !string.IsNullOrWhiteSpace(session.WhiteboardState.InkPayload)
            || !string.IsNullOrWhiteSpace(session.WhiteboardState.RedoPayload);
    }

    private static CanvasStateData ToCanvasStateData(CanvasWorkspaceState state) => new()
    {
        InkPayload = SerializeStrokeCollection(state.Ink),
        RedoPayload = SerializeStrokeCollection(state.Redo),
        SurfaceWidth = state.SurfaceWidth,
        SurfaceHeight = state.SurfaceHeight
    };

    private static CanvasWorkspaceState ToWorkspaceState(CanvasStateData? stateData, double fallbackWidth, double fallbackHeight)
    {
        return new CanvasWorkspaceState
        {
            Ink = DeserializeStrokeCollection(stateData?.InkPayload),
            Redo = DeserializeStrokeCollection(stateData?.RedoPayload),
            SurfaceWidth = stateData?.SurfaceWidth > 0 ? stateData.SurfaceWidth : fallbackWidth,
            SurfaceHeight = stateData?.SurfaceHeight > 0 ? stateData.SurfaceHeight : fallbackHeight
        };
    }

    private void RestoreSession(EditorSessionData session, string? sessionPath, bool isRecoveryRestore)
    {
        _pdfPageStates.Clear();
        foreach (var pair in session.PdfPageStates)
        {
            _pdfPageStates[pair.Key] = ToWorkspaceState(pair.Value, 900, 1270);
        }

        var restoredWhiteboard = ToWorkspaceState(session.WhiteboardState, 2200, 1600);
        _whiteboardState.Ink = restoredWhiteboard.Ink;
        _whiteboardState.Redo = restoredWhiteboard.Redo;
        _whiteboardState.SurfaceWidth = restoredWhiteboard.SurfaceWidth;
        _whiteboardState.SurfaceHeight = restoredWhiteboard.SurfaceHeight;

        ViewModel.RestoreSession(session, 0);
        ViewModel.SetSessionPath(sessionPath ?? session.CurrentSessionPath);
        _lastDocumentPath = ViewModel.DocumentFilePath;
        _hasPendingSourcePdfEdits = session.HasPendingSourcePdfEdits;

        if (ViewModel.IsPdfWorkspace && !string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            var result = _pdfPreviewRenderService.RenderPagePreview(ViewModel.DocumentFilePath, ViewModel.CurrentPageNumber);
            if (result.Success)
            {
                ViewModel.ApplyRenderedPreview(result);
            }
        }

        LoadActiveWorkspaceState();
        RefreshContinuousPdfPages();
        _ = UpdateNativePdfViewerAsync();
        QueueFitPdfIntoWorkspace(onlyShrink: false);
        ApplyShellMode();
        ViewModel.StatusText = isRecoveryRestore ? ViewModel.RecoveryRestoredText : ViewModel.StatusText;
        AutoSaveRecovery();
    }

    private void TryRestoreRecoverySnapshot()
    {
        var recovery = _sessionPersistenceService.LoadRecovery();
        if (recovery is null)
        {
            ViewModel.StatusText = ViewModel.RecoveryUnavailableText;
            return;
        }

        if (recovery.OpenDocuments.Count == 0)
        {
            ViewModel.StatusText = ViewModel.RecoveryUnavailableText;
            return;
        }

        ViewModel.LoadWorkspaceRecovery(recovery);
        ApplyShellMode();
    }

    private void TryRestoreDocumentEditableState()
    {
        var document = _loadedDocumentSession;
        if (document is null || string.IsNullOrWhiteSpace(document.FilePath))
        {
            return;
        }

        var pendingSourceSaveApplied = TryApplyPendingSourceSave(showStatusText: false);

        if (document.RuntimePdfPageStates.Count > 0)
        {
            _hasPendingSourcePdfEdits = document.HasPendingSourcePdfEdits && !pendingSourceSaveApplied;
            if (document.HasUnsavedChanges || _hasPendingSourcePdfEdits)
            {
                ViewModel.MarkDirty(false);
            }
            else
            {
                ViewModel.MarkSaved(false);
            }

            document.HasPendingSourcePdfEdits = _hasPendingSourcePdfEdits;
            LoadActiveWorkspaceState();
            return;
        }

        _pdfPageStates.Clear();
        if (document.PdfPageStates.Count > 0)
        {
            foreach (var pair in document.PdfPageStates)
            {
                var pageSize = _pdfDocumentInspectionService.GetPageSize(document.FilePath, pair.Key);
                var fallbackWidth = pageSize.Width > 0 ? pageSize.Width * PdfPointsToCssPixels : 900;
                var fallbackHeight = pageSize.Height > 0 ? pageSize.Height * PdfPointsToCssPixels : 1270;
                _pdfPageStates[pair.Key] = ToWorkspaceState(pair.Value, fallbackWidth, fallbackHeight);
            }

            var restoredWhiteboard = ToWorkspaceState(document.WhiteboardState, 2200, 1600);
            _whiteboardState.Ink = restoredWhiteboard.Ink;
            _whiteboardState.Redo = restoredWhiteboard.Redo;
            _whiteboardState.SurfaceWidth = restoredWhiteboard.SurfaceWidth;
            _whiteboardState.SurfaceHeight = restoredWhiteboard.SurfaceHeight;

            _hasPendingSourcePdfEdits = document.HasPendingSourcePdfEdits && !pendingSourceSaveApplied;
            if (document.HasUnsavedChanges || _hasPendingSourcePdfEdits)
            {
                ViewModel.MarkDirty(false);
            }
            else
            {
                ViewModel.MarkSaved(false);
            }

            if (_pdfPageStates.Count > 0)
            {
                ViewModel.StatusText = "Editable ink was restored from the active document snapshot.";
            }

            LoadActiveWorkspaceState();
            return;
        }

        var restoredCache = _documentWorkspaceCacheService.Load(document.FilePath);
        if (restoredCache is not null)
        {
            foreach (var pair in restoredCache.PdfPageStates)
            {
                var pageSize = _pdfDocumentInspectionService.GetPageSize(document.FilePath, pair.Key);
                var fallbackWidth = pageSize.Width > 0 ? pageSize.Width * PdfPointsToCssPixels : 900;
                var fallbackHeight = pageSize.Height > 0 ? pageSize.Height * PdfPointsToCssPixels : 1270;
                _pdfPageStates[pair.Key] = ToWorkspaceState(pair.Value, fallbackWidth, fallbackHeight);
            }

            if (restoredCache.IsSyncedToSource || pendingSourceSaveApplied)
            {
                ViewModel.MarkSaved(false);
                _hasPendingSourcePdfEdits = false;
                if (_pdfPageStates.Count > 0)
                {
                    ViewModel.StatusText = "Editable ink was restored from the local document cache.";
                }
            }
            else
            {
                ViewModel.MarkDirty(false);
                _hasPendingSourcePdfEdits = true;
                if (_pdfPageStates.Count > 0)
                {
                    ViewModel.StatusText = "Editable ink was restored from the local document cache and is still unsaved.";
                }
            }
        }
        else
        {
            var restoredPageStates = _nativePdfInkAnnotationService.LoadPageStates(document.FilePath);
            foreach (var pair in restoredPageStates)
            {
                _pdfPageStates[pair.Key] = pair.Value;
            }

            ViewModel.MarkSaved(false);
            _hasPendingSourcePdfEdits = false;
            if (_pdfPageStates.Count > 0)
            {
                ViewModel.StatusText = "Editable ink was restored from the source PDF.";
            }
        }

        document.PdfPageStates = _pdfPageStates.ToDictionary(
            pair => pair.Key,
            pair => ToCanvasStateData(pair.Value));
        document.WhiteboardState = ToCanvasStateData(_whiteboardState);
        document.HasPendingSourcePdfEdits = _hasPendingSourcePdfEdits;
        LoadActiveWorkspaceState();
    }

    private bool SaveCurrentPdfToSource(bool showStatusText, bool allowDeferredWriteSuccess = false)
    {
        if (_isSavingToSource || !ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return false;
        }

        if (showStatusText)
        {
            ShowSavingToast();
        }

        if (!TryApplyPendingSourceSave(showStatusText))
        {
            if (showStatusText)
            {
                ShowSaveFailedToast("源文件暂时无法写入");
            }

            return false;
        }

        if (!ViewModel.HasUnsavedChanges && !_hasPendingSourcePdfEdits)
        {
            SaveCurrentDocumentWorkspaceCache(syncedToSource: true);
            if (showStatusText)
            {
                ViewModel.StatusText = $"Source PDF is already up to date: {Path.GetFileName(ViewModel.DocumentFilePath)}";
                ShowSavedToast("已保存");
            }

            return true;
        }

        try
        {
            _isSavingToSource = true;
            CaptureCurrentWorkspaceState();
            var cacheDirectory = Path.Combine(Path.GetTempPath(), "InkboardPdfStudio", "SourceSaveCache");
            Directory.CreateDirectory(cacheDirectory);
            var tempToken = Guid.NewGuid().ToString("N");
            var tempOutputPath = Path.Combine(
                cacheDirectory,
                $"{Path.GetFileNameWithoutExtension(ViewModel.DocumentFilePath)}-{tempToken}-native-save.pdf");

            var exportResult = _nativePdfInkAnnotationService.SavePageStates(
                ViewModel.DocumentFilePath,
                _pdfPageStates,
                tempOutputPath);
            if (!exportResult.Success || !File.Exists(tempOutputPath))
            {
                if (showStatusText)
                {
                    ViewModel.StatusText = $"Save to source PDF failed: {exportResult.Message}";
                    ShowSaveFailedToast("保存失败");
                }

                return false;
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            try
            {
                WriteSourceFileWithRetries(tempOutputPath, ViewModel.DocumentFilePath);
            }
            catch (IOException exception)
            {
                _pendingSourceSaveService.Stage(ViewModel.DocumentFilePath, tempOutputPath);
                SaveCurrentDocumentWorkspaceCache(syncedToSource: false);
                if (showStatusText)
                {
                    ViewModel.StatusText = allowDeferredWriteSuccess
                        ? $"Source PDF is locked by another app. Changes were cached and will be applied later: {exception.Message}"
                        : $"Save to source PDF failed: {exception.Message}";
                    ShowSaveFailedToast(allowDeferredWriteSuccess ? "已缓存，待写回" : "保存失败");
                }

                return allowDeferredWriteSuccess;
            }

            SaveCurrentDocumentWorkspaceCache(syncedToSource: true);

            ViewModel.MarkSaved(false);
            _hasPendingSourcePdfEdits = false;
            _ = UpdateNativePdfViewerAsync(forceReload: true, preserveScrollPosition: true);
            AutoSaveRecovery();
            if (showStatusText)
            {
                ViewModel.StatusText = $"Saved to source PDF: {Path.GetFileName(ViewModel.DocumentFilePath)}";
                ShowSavedToast();
            }

            return true;
        }
        catch (Exception exception)
        {
            if (showStatusText)
            {
                ViewModel.StatusText = $"Save to source PDF failed: {exception.Message}";
                ShowSaveFailedToast("保存失败");
            }

            return false;
        }
        finally
        {
            _isSavingToSource = false;
        }
    }

    private bool TryApplyPendingSourceSave(bool showStatusText)
    {
        if (string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath) || !_pendingSourceSaveService.HasPendingSave(ViewModel.DocumentFilePath))
        {
            return true;
        }

        if (_pendingSourceSaveService.TryApply(ViewModel.DocumentFilePath, WriteSourceFileWithRetries, out var errorMessage))
        {
            _hasPendingSourcePdfEdits = false;
            if (showStatusText)
            {
                ViewModel.StatusText = $"Previously cached changes were written back to the source PDF: {Path.GetFileName(ViewModel.DocumentFilePath)}";
            }

            _ = UpdateNativePdfViewerAsync(forceReload: true, preserveScrollPosition: true);
            return true;
        }

        if (showStatusText && !string.IsNullOrWhiteSpace(errorMessage))
        {
            ViewModel.StatusText = $"Source PDF is still locked by another app. Cached changes are safe and waiting to be written back: {errorMessage}";
        }

        return false;
    }

    private void ShowSavingToast()
    {
        _saveToastTimer.Stop();
        ViewModel.ShowSavingToast();
        AnimateSaveToastIn();
        UpdateSaveToastSpinnerAnimation();
    }

    private void ShowSavedToast(string? message = null)
    {
        ViewModel.ShowSavedToast(message);
        AnimateSaveToastIn();
        UpdateSaveToastSpinnerAnimation();
        RestartSaveToastTimer();
    }

    private void ShowSaveFailedToast(string? message = null)
    {
        ViewModel.ShowSaveFailedToast(message);
        AnimateSaveToastIn();
        UpdateSaveToastSpinnerAnimation();
        RestartSaveToastTimer();
    }

    private void RestartSaveToastTimer()
    {
        _saveToastTimer.Stop();
        _saveToastTimer.Start();
    }

    private void SaveToastTimer_OnTick(object? sender, EventArgs e)
    {
        _saveToastTimer.Stop();
        AnimateSaveToastOut();
    }

    private void EnsureWindowFitsScreen()
    {
        if (!IsLoaded || WindowState != WindowState.Normal)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var screen = Forms.Screen.FromHandle(handle);
        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = transform.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
        var bottomRight = transform.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
        var availableWidth = Math.Max(0, bottomRight.X - topLeft.X);
        var availableHeight = Math.Max(0, bottomRight.Y - topLeft.Y);
        if (availableWidth <= 0 || availableHeight <= 0)
        {
            return;
        }

        const double edgePadding = 12.0;
        var maxWidth = Math.Max(0, availableWidth - (edgePadding * 2));
        var maxHeight = Math.Max(0, availableHeight - (edgePadding * 2));

        MinWidth = Math.Min(MinWidth, maxWidth);
        MinHeight = Math.Min(MinHeight, maxHeight);
        Width = Math.Min(Width, maxWidth);
        Height = Math.Min(Height, maxHeight);

        var minLeft = topLeft.X + edgePadding;
        var minTop = topLeft.Y + edgePadding;
        var maxLeft = Math.Max(minLeft, bottomRight.X - Width - edgePadding);
        var maxTop = Math.Max(minTop, bottomRight.Y - Height - edgePadding);

        Left = Clamp(Left, minLeft, maxLeft);
        Top = Clamp(Top, minTop, maxTop);
    }

    private bool IsPointerOverPdfContentArea()
    {
        if (!IsLoaded || !ViewModel.IsPdfWorkspace || PdfWorkspaceBorder.ActualWidth <= 0 || PdfWorkspaceBorder.ActualHeight <= 0)
        {
            return false;
        }

        var current = Mouse.DirectlyOver as DependencyObject;
        if (current is not null)
        {
            if (IsDescendantOf(current, FloatingOverlayCanvas) ||
                IsDescendantOf(current, FocusRibbonOverlay) ||
                IsDescendantOf(current, StandardCompactRibbon) ||
                IsDescendantOf(current, StandardRibbonDetails))
            {
                return false;
            }

            if (IsDescendantOf(current, PdfEditableOverlayHost) || IsDescendantOf(current, PdfWebView))
            {
                return true;
            }
        }

        return TryGetPointerPositionOnElement(PdfWebView, out _) || TryGetPointerPositionOnElement(PdfEditableOverlayHost, out _);
    }

    private bool IsPointInsideElement(FrameworkElement element, Point position)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        try
        {
            var transform = element.TransformToAncestor(PdfWorkspaceBorder);
            var topLeft = transform.Transform(new Point(0, 0));
            var bottomRight = transform.Transform(new Point(element.ActualWidth, element.ActualHeight));
            var left = Math.Min(topLeft.X, bottomRight.X);
            var top = Math.Min(topLeft.Y, bottomRight.Y);
            var right = Math.Max(topLeft.X, bottomRight.X);
            var bottom = Math.Max(topLeft.Y, bottomRight.Y);
            return position.X >= left && position.X <= right && position.Y >= top && position.Y <= bottom;
        }
        catch
        {
            return false;
        }
    }

    private void ShowFocusRibbonOverlay()
    {
        if (!ViewModel.IsFocusMode)
        {
            return;
        }

        _focusRibbonHideTimer.Stop();
        FocusRibbonOverlay.Visibility = Visibility.Visible;
        AnimateDouble(FocusRibbonOverlay, OpacityProperty, FocusRibbonOverlay.Opacity, 1.0, 180);
        AnimateDouble(FocusRibbonTranslate, TranslateTransform.YProperty, FocusRibbonTranslate.Y, 0.0, 220);
    }

    private void HideFocusRibbonOverlay(bool immediate = false)
    {
        if (immediate)
        {
            FocusRibbonOverlay.Visibility = Visibility.Collapsed;
            FocusRibbonOverlay.Opacity = 0;
            FocusRibbonTranslate.Y = -22;
            return;
        }

        var opacityAnimation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170));
        opacityAnimation.Completed += (_, _) =>
        {
            if (!FocusRibbonOverlay.IsMouseOver)
            {
                FocusRibbonOverlay.Visibility = Visibility.Collapsed;
            }
        };

        FocusRibbonOverlay.BeginAnimation(OpacityProperty, opacityAnimation);
        AnimateDouble(FocusRibbonTranslate, TranslateTransform.YProperty, FocusRibbonTranslate.Y, -22.0, 170);
    }

    private void AnimateSaveToastIn()
    {
        SaveToastBorder.Visibility = Visibility.Visible;
        AnimateDouble(SaveToastBorder, OpacityProperty, SaveToastBorder.Opacity, 1.0, 170);
        AnimateDouble(SaveToastTranslate, TranslateTransform.YProperty, SaveToastTranslate.Y, 0.0, 210);
        UpdateSaveToastSpinnerAnimation();
    }

    private void AnimateSaveToastOut()
    {
        var opacityAnimation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(170));
        opacityAnimation.Completed += (_, _) =>
        {
            SaveToastTranslate.Y = -18;
            StopSaveToastSpinnerAnimation();
            ViewModel.HideSaveToast();
        };

        SaveToastBorder.BeginAnimation(OpacityProperty, opacityAnimation);
        AnimateDouble(SaveToastTranslate, TranslateTransform.YProperty, SaveToastTranslate.Y, -18.0, 170);
    }

    private void UpdateSaveToastSpinnerAnimation()
    {
        if (SaveToastSpinnerRotate is null)
        {
            return;
        }

        if (ViewModel.IsSaveToastInProgress)
        {
            var animation = new DoubleAnimation
            {
                From = 0,
                To = 360,
                Duration = TimeSpan.FromMilliseconds(760),
                RepeatBehavior = RepeatBehavior.Forever
            };
            SaveToastSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, animation);
            return;
        }

        StopSaveToastSpinnerAnimation();
    }

    private void StopSaveToastSpinnerAnimation()
    {
        if (SaveToastSpinnerRotate is null)
        {
            return;
        }

        SaveToastSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        SaveToastSpinnerRotate.Angle = 0;
    }

    private static void AnimateDouble(DependencyObject target, DependencyProperty property, double from, double to, int durationMs)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        if (target is Animatable animatable)
        {
            animatable.BeginAnimation(property, animation);
        }
    }


    private void AutoSaveRecovery()
    {
        try
        {
            CaptureCurrentWorkspaceState();
            var recovery = CreateWorkspaceRecoverySnapshot();
            if (recovery is null)
            {
                _sessionPersistenceService.DeleteRecovery();
                return;
            }

            _sessionPersistenceService.SaveRecovery(recovery);
        }
        catch
        {
        }
    }

    private void AutoSaveDocumentWorkspaceCache()
    {
        try
        {
            SaveCurrentDocumentWorkspaceCache(syncedToSource: !(ViewModel.HasUnsavedChanges || _hasPendingSourcePdfEdits));
        }
        catch
        {
        }
    }

    private void SaveCurrentDocumentWorkspaceCache(bool syncedToSource)
    {
        if (!ViewModel.IsPdfWorkspace || string.IsNullOrWhiteSpace(ViewModel.DocumentFilePath))
        {
            return;
        }

        CaptureCurrentWorkspaceState();
        _documentWorkspaceCacheService.Save(ViewModel.DocumentFilePath, _pdfPageStates, syncedToSource);
    }

    private void OnClosingWindow(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        CaptureCurrentWorkspaceState();
        AutoSaveDocumentWorkspaceCache();

        if (!ViewModel.HasUnsavedChanges && !_hasPendingSourcePdfEdits)
        {
            AutoSaveRecovery();
            return;
        }

        e.Cancel = true;
        AutoSaveRecovery();

        var dialog = new UnsavedChangesDialog(
            ViewModel.ClosePromptTitle,
            ViewModel.ClosePromptMessage,
            ViewModel.ClosePromptSaveLabel,
            ViewModel.ClosePromptCancelLabel,
            ViewModel.ClosePromptCloseOnlyLabel)
        {
            Owner = this
        };

        var result = dialog.ShowDialog();
        if (result == true && dialog.Choice == UnsavedChangesChoice.Save)
        {
            if (!SaveCurrentPdfToSource(showStatusText: true, allowDeferredWriteSuccess: false))
            {
                return;
            }

            _allowClose = true;
            Dispatcher.BeginInvoke(Close);
            return;
        }

        if (result == true && dialog.Choice == UnsavedChangesChoice.CloseOnly)
        {
            _allowClose = true;
            Dispatcher.BeginInvoke(Close);
            return;
        }

        e.Cancel = true;
    }

    private Dictionary<int, string> SerializePageInkPayloads()
    {
        return _pdfPageStates.ToDictionary(
            pair => pair.Key,
            pair => SerializeStrokeCollection(pair.Value.Ink));
    }

    private static string SerializeStrokeCollection(StrokeCollection strokes)
    {
        if (strokes.Count == 0)
        {
            return string.Empty;
        }

        using var memoryStream = new MemoryStream();
        strokes.Save(memoryStream);
        return Convert.ToBase64String(memoryStream.ToArray());
    }

    private static StrokeCollection DeserializeStrokeCollection(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return [];
        }

        using var memoryStream = new MemoryStream(Convert.FromBase64String(payload));
        return new StrokeCollection(memoryStream);
    }

    private static InkOverlayStroke BuildInkOverlayStrokePayload(Stroke stroke)
    {
        return new InkOverlayStroke(
            stroke.StylusPoints.Select(point => new InkOverlayPoint(point.X, point.Y, point.PressureFactor)).ToArray(),
            BuildInkOverlayStylePayload(stroke.DrawingAttributes));
    }

    private static InkOverlayStroke BuildInkOverlayStrokePayload(IReadOnlyList<InkOverlayPoint> points, DrawingAttributes drawingAttributes)
    {
        return new InkOverlayStroke(points.ToArray(), BuildInkOverlayStylePayload(drawingAttributes));
    }

    private static InkOverlayStyle BuildInkOverlayStylePayload(DrawingAttributes drawingAttributes)
    {
        var color = drawingAttributes.Color;
        return new InkOverlayStyle(
            color.R,
            color.G,
            color.B,
            color.A,
            drawingAttributes.Width,
            drawingAttributes.Height,
            drawingAttributes.IsHighlighter,
            drawingAttributes.IgnorePressure);
    }

    private void OpenContextMenu(Button button)
    {
        if (button.ContextMenu is null)
        {
            return;
        }

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.IsOpen = true;
    }

    private static void WriteSourceFileWithRetries(string sourcePath, string destinationPath)
    {
        var sourceBytes = File.ReadAllBytes(sourcePath);
        IOException? lastIoException = null;
        for (var attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                if (!File.Exists(destinationPath))
                {
                    using var createStream = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                    createStream.Write(sourceBytes, 0, sourceBytes.Length);
                    createStream.Flush(true);
                }
                else
                {
                    using var destinationStream = new FileStream(destinationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                    destinationStream.SetLength(0);
                    destinationStream.Write(sourceBytes, 0, sourceBytes.Length);
                    destinationStream.Flush(true);
                }

                return;
            }
            catch (IOException exception)
            {
                lastIoException = exception;
                Thread.Sleep(90);
            }
        }

        if (lastIoException is not null)
        {
            throw lastIoException;
        }
    }

    private static double Clamp(double value, double minimum, double maximum)
    {
        if (maximum < minimum)
        {
            return minimum;
        }

        return Math.Max(minimum, Math.Min(maximum, value));
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static T? FindDescendant<T>(DependencyObject current) where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(current);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(current, index);
            if (child is T match)
            {
                return match;
            }

            var descendant = FindDescendant<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private static bool IsDescendantOf(DependencyObject? current, DependencyObject target)
    {
        while (current is not null)
        {
            if (ReferenceEquals(current, target))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private bool ShouldMirrorNativePdfInkPointer()
    {
        return ViewModel.IsPdfWorkspace &&
               PdfWebView.CoreWebView2 is not null;
    }

    private void ClearPdfViewerInkPointer()
    {
        if (!ShouldMirrorNativePdfInkPointer())
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "clearInkPointer"
        });
    }

    private bool TryGetPdfInkPointerContext(InkCanvas inkCanvas, out int pageNumber, out double surfaceWidth, out double surfaceHeight)
    {
        pageNumber = Math.Max(ViewModel.CurrentPageNumber, 1);
        surfaceWidth = ViewModel.SurfaceWidth;
        surfaceHeight = ViewModel.SurfaceHeight;

        if (inkCanvas.DataContext is ContinuousPdfPageItem pageItem)
        {
            pageNumber = Math.Max(pageItem.PageNumber, 1);
            if (pageItem.Width > 0)
            {
                surfaceWidth = pageItem.Width;
            }

            if (pageItem.Height > 0)
            {
                surfaceHeight = pageItem.Height;
            }
        }

        return surfaceWidth > 0 && surfaceHeight > 0;
    }

    private void SyncPdfViewerInkPointer(InkCanvas inkCanvas, Point position, bool isContact)
    {
        if (!ShouldMirrorNativePdfInkPointer() ||
            double.IsNaN(position.X) ||
            double.IsNaN(position.Y) ||
            !TryGetPdfInkPointerContext(inkCanvas, out var pageNumber, out var surfaceWidth, out var surfaceHeight))
        {
            return;
        }

        SendPdfViewerMessage(new
        {
            type = "setInkPointer",
            pageNumber,
            surfaceWidth,
            surfaceHeight,
            x = position.X,
            y = position.Y,
            isContact
        });
    }

    private void RefreshPointerUi(InkCanvas inkCanvas, Point position, bool isContact, StylusPointCollection? stylusPoints, bool force)
    {
        var now = Environment.TickCount64;
        var deltaX = double.IsNaN(_lastPointerUiPosition.X) ? double.MaxValue : Math.Abs(position.X - _lastPointerUiPosition.X);
        var deltaY = double.IsNaN(_lastPointerUiPosition.Y) ? double.MaxValue : Math.Abs(position.Y - _lastPointerUiPosition.Y);
        if (!force && now - _lastPointerUiTick < 16 && deltaX < 1.2 && deltaY < 1.2)
        {
            return;
        }

        _lastPointerUiTick = now;
        _lastPointerUiPosition = position;
        if (stylusPoints is not null && stylusPoints.Count > 0 && (force || now - _lastTelemetryTick >= 75))
        {
            _lastTelemetryTick = now;
            ViewModel.UpdatePenTelemetry(stylusPoints);
        }

        if (isContact)
        {
            UpdateNativePdfInkPreview(stylusPoints);
        }

        SyncPdfViewerInkPointer(inkCanvas, position, isContact);
    }

    private void ScheduleAutoPersistence()
    {
        _hasPendingRecoverySave = true;
        _hasPendingDocumentCacheSave = true;
        _autoPersistTimer.Stop();
        _autoPersistTimer.Start();
    }

    private Dictionary<int, CanvasWorkspaceState> ClonePdfPageStates()
    {
        return _pdfPageStates.ToDictionary(
            pair => pair.Key,
            pair => new CanvasWorkspaceState
            {
                Ink = pair.Value.Ink.Clone(),
                Redo = pair.Value.Redo.Clone(),
                SurfaceWidth = pair.Value.SurfaceWidth,
                SurfaceHeight = pair.Value.SurfaceHeight
            });
    }

    private async Task PersistPdfSnapshotInBackground(
        string documentPath,
        IReadOnlyDictionary<int, CanvasWorkspaceState> pageStatesSnapshot,
        bool syncedToSource)
    {
        await _backgroundPersistGate.WaitAsync();
        try
        {
            _documentWorkspaceCacheService.Save(documentPath, pageStatesSnapshot, syncedToSource);
        }
        catch
        {
        }
        finally
        {
            _backgroundPersistGate.Release();
        }
    }

    private static void NormalizeCapturedStroke(Stroke stroke)
    {
        if (stroke.StylusPoints.Count < 3 || stroke.DrawingAttributes.IgnorePressure)
        {
            return;
        }

        var sourcePoints = stroke.StylusPoints;
        var normalizedPressures = new float[sourcePoints.Count];
        var averagePressure = (float)sourcePoints.Average(point => point.PressureFactor);

        for (var index = 0; index < sourcePoints.Count; index++)
        {
            double weightedPressure = 0;
            double totalWeight = 0;

            for (var offset = -2; offset <= 2; offset++)
            {
                var pointIndex = index + offset;
                if (pointIndex < 0 || pointIndex >= sourcePoints.Count)
                {
                    continue;
                }

                var weight = offset switch
                {
                    0 => 4.0,
                    -1 or 1 => 2.5,
                    _ => 1.0
                };

                weightedPressure += sourcePoints[pointIndex].PressureFactor * weight;
                totalWeight += weight;
            }

            var smoothedPressure = totalWeight > 0 ? (float)(weightedPressure / totalWeight) : sourcePoints[index].PressureFactor;
            normalizedPressures[index] = averagePressure + ((smoothedPressure - averagePressure) * 0.55f);
        }

        for (var index = 1; index < normalizedPressures.Length; index++)
        {
            var previous = normalizedPressures[index - 1];
            var current = normalizedPressures[index];
            var maxStep = 0.055f;
            normalizedPressures[index] = Math.Clamp(current, previous - maxStep, previous + maxStep);
        }

        for (var index = 0; index < sourcePoints.Count; index++)
        {
            var stylusPoint = sourcePoints[index];
            stylusPoint.PressureFactor = Math.Clamp(normalizedPressures[index], 0.05f, 1.0f);
            sourcePoints[index] = stylusPoint;
        }
    }

    private sealed record InkOverlayPoint(double X, double Y, double Pressure);

    private sealed record InkOverlayStyle(
        byte R,
        byte G,
        byte B,
        byte A,
        double Width,
        double Height,
        bool IsHighlighter,
        bool IgnorePressure);

    private sealed record InkOverlayStroke(
        IReadOnlyList<InkOverlayPoint> Points,
        InkOverlayStyle Style);
}

