using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Views;

public partial class EditorLayout : UserControl
{
    private enum MouseGestureKind
    {
        None,
        MiddleLasso,
        RightErase,
    }

    private ViewModels.EditorViewModel? _editorViewModel;
    private bool _spaceTapPending;
    private MouseGestureKind _activeMouseGesture;
    private ContinuousPageSurface? _activeContinuousEraserSurface;
    private ContinuousPageSurface? _activeContinuousLassoSurface;
    private ContinuousPageSurface? _activeContinuousStylusEraserSurface;
    private EditorToolKind? _stylusButtonRestoreTool;
    private StylusDevice? _stylusButtonDevice;
    private Guid? _stylusButtonGuid;
    private string? _stylusButtonKey;
    private StylusDevice? _activeStylusDevice;
    private bool _stylusButtonIsDown;
    private bool _stylusKeyboardEraserIsDown;
    private bool _stylusKeyboardSelectionIsDown;
    private bool _stylusKeyboardLassoIsDown;
    private bool _stylusTipIsDown;
    private bool _restoreStylusToolAfterTipUp;
    private EditorToolKind? _stylusTemporaryTool;
    private bool _isPenButtonSelectionGesture;
    private bool _penSelectionButtonIsDown;
    private StylusDevice? _penSelectionButtonDevice;
    private Guid? _penSelectionStylusButtonGuid;
    private readonly PenButtonActionSession _penButtonActions = new();
    private readonly PenButtonEventGate _penButtonEventGate = new();
    private readonly PenGestureRecognizer _penGestureRecognizer = new();
    private readonly PenGestureGate _gestureGate = new();
    private Point? _lastPenHoverScreenPoint;
    private readonly WinTabButtonMonitor _winTabButtonMonitor = new();
    private readonly PointerButtonMonitor _pointerButtonMonitor = new();
    private readonly RawPenButtonMonitor _rawPenButtonMonitor = new();
    private bool _horizontalWheelHookAttached;
    private HwndSource? _horizontalWheelHookSource;
    private EditorToolKind? _mousePenTemporaryTool;
    private MouseButton? _mousePenTemporaryButton;
    private StylusDevice? _stylusButtonRightClickDevice;
    private Guid? _stylusButtonRightClickGuid;

    public static readonly DependencyProperty IsCompactLayoutProperty =
        DependencyProperty.Register(
            nameof(IsCompactLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsDenseLayoutProperty =
        DependencyProperty.Register(
            nameof(IsDenseLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsChromeCollapsedProperty =
        DependencyProperty.Register(
            nameof(IsChromeCollapsed),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public EditorLayout()
    {
        InitializeComponent();
        // HasDraftChanges is bound directly on the button. Re-querying the
        // visibility of the overlay here leaves the action disabled until the
        // next input event after a preview is closed.
        CommandBindings.Add(new CommandBinding(OcrProofPanel.ReviewPages, (_, e) => Proof.StartReview(e.Parameter as int[])));
        CommandBindings.Add(new CommandBinding(OcrProofPanel.Review, (_, e) => Proof.Open(e.Parameter is true)));
        CommandBindings.Add(new CommandBinding(LocalVersionsPanel.Manage, (_, _) => Versions.Open()));
        CommandBindings.Add(new CommandBinding(PdfEditBar.CompareCommand, (_, _) => Comparison.Open(Workspace)));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, HandleUndoExecuted, HandleUndoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, HandleRedoExecuted, HandleRedoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, HandleDeleteExecuted, HandleDeleteCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.IncreaseZoom, HandleSelectionScaleUpExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.DecreaseZoom, HandleSelectionScaleDownExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, HandlePasteExecuted, HandlePasteCanExecute));
        _thumbnailFollowTimer.Tick += FollowCurrentThumbnail;
        Loaded += (_, _) =>
        {
            PenTrial.Changed += RefreshPenTrace;
            PenSessionTrace.ContactChanged += ShowPenContact;
            RefreshPenTrace();
            UpdateResponsiveState();
            QueueThumbnailFollow();
        };
        Unloaded += (_, _) =>
        {
            PenTrial.Changed -= RefreshPenTrace;
            PenSessionTrace.ContactChanged -= ShowPenContact;
            _spaceTapPending = false;
            _thumbnailFollowTimer.Stop();
            _penGestureRecognizer.Cancel();
            _gestureGate.Clear();
            _pointerButtonMonitor.Stop();
            _rawPenButtonMonitor.Stop();
            _horizontalWheelHookSource?.RemoveHook(MainWindowHorizontalWheelHook);
            _horizontalWheelHookSource = null;
            _horizontalWheelHookAttached = false;
        };
        SizeChanged += (_, _) =>
        {
            UpdateResponsiveState();
            QueueThumbnailFollow();
        };
        // Only track other workspace overlays during a visible save notification.
        SaveToast.IsVisibleChanged += (_, _) =>
        {
            if (SaveToast.IsVisible) SaveToast.LayoutUpdated += PositionSaveToast;
            else SaveToast.LayoutUpdated -= PositionSaveToast;
        };
        RecognitionNotice.RenderTransform = new TranslateTransform();
        RecognitionNotice.IsVisibleChanged += (_, _) =>
        {
            if (RecognitionNotice.IsVisible) RecognitionNotice.LayoutUpdated += PositionRecognitionNotice;
            else RecognitionNotice.LayoutUpdated -= PositionRecognitionNotice;
        };
        WorkspaceHost.SizeChanged += (_, _) => PositionSelectionTools();
        SelectionTools.SizeChanged += (_, _) => PositionSelectionTools();
        SelectionTools.IsVisibleChanged += (_, _) => PositionSelectionTools();
        CommandBindings.Add(new CommandBinding(StudyPanel.ShowNotes,
            (_, e) =>
            {
                FindBar.Close();
                Study.OpenNotes(Workspace);
                e.Handled = true;
            },
            (_, e) => e.CanExecute = DataContext is ViewModels.EditorViewModel
                { IsPdfDocument: true, HasDocument: true, IsPdfEditing: false, IsCommentEditorOpen: false }));
        CommandBindings.Add(new CommandBinding(StudyPanel.ShowContents,
            (_, e) =>
            {
                FindBar.Close();
                Study.OpenContents(Workspace);
                e.Handled = true;
            },
            (_, e) => e.CanExecute = DataContext is ViewModels.EditorViewModel
                { IsPdfDocument: true, HasDocument: true, IsPdfEditing: false, IsCommentEditorOpen: false }));
        FindBar.AllRequested += (_, _) => ShowSearchResults();
        Study.IsVisibleChanged += (_, _) => { if (!Study.IsVisible) QueueThumbnailFollow(); };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find,
            (_,e) =>
            {
                if (Study.IsVisible) ShowSearchResults();
                else FindBar.Open(Workspace);
                e.Handled = true;
            },
            (_,e) => e.CanExecute = DataContext is ViewModels.EditorViewModel
                { IsPdfDocument:true, HasDocument:true, IsPdfEditing:false, IsCommentEditorOpen:false }));
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnToolButtonClick));
        LostKeyboardFocus += (_, _) => _spaceTapPending = false;
        DataContextChanged += EditorLayout_DataContextChanged;
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusButtonDownEvent,
            new StylusButtonEventHandler(WorkspaceHost_PreviewStylusButtonDown),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusButtonUpEvent,
            new StylusButtonEventHandler(WorkspaceHost_PreviewStylusButtonUp),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusDownEvent,
            new StylusDownEventHandler(WorkspaceHost_PreviewStylusDown),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(WorkspaceHost_PreviewMouseLeftButtonDownForPenGesture),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusMoveEvent,
            new StylusEventHandler(WorkspaceHost_PreviewStylusMove),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusInAirMoveEvent,
            new StylusEventHandler(WorkspaceHost_PreviewStylusInAirMove),
            handledEventsToo: true);
        WorkspaceHost.AddHandler(
            Stylus.PreviewStylusUpEvent,
            new StylusEventHandler(WorkspaceHost_PreviewStylusUp),
            handledEventsToo: true);

        // 事件目标可能落在工作区外层或设置覆盖层。布局根节点保留完整监听：
        // 面板打开时只识别；面板关闭时对未经过 WorkspaceHost 的事件执行同一分发链。
        AddHandler(
            Stylus.PreviewStylusButtonDownEvent,
            new StylusButtonEventHandler(EditorLayout_PreviewStylusButtonDownDetect),
            handledEventsToo: true);
        AddHandler(
            Stylus.PreviewStylusButtonUpEvent,
            new StylusButtonEventHandler(EditorLayout_PreviewStylusButtonUpDetect),
            handledEventsToo: true);
        _winTabButtonMonitor.ButtonChanged += WinTabButtonMonitor_ButtonChanged;
        _pointerButtonMonitor.ButtonChanged += PointerButtonMonitor_ButtonChanged;
        _rawPenButtonMonitor.ButtonChanged += RawPenButtonMonitor_ButtonChanged;
        Loaded += (_, _) => StartWinTabButtonMonitor();
    }

    private void ShowPenContact(bool contact)
        => PenContactLamp.Fill = contact ? Brushes.DodgerBlue : Brushes.SlateGray;

    private void RefreshPenTrace()
    {
        ShowPenContact(false);
        PenTraceBanner.Visibility = PenTrial.Recording || (RemotePenMode.Trial && PenTrial.HasResult)
            ? Visibility.Visible : Visibility.Collapsed;
        PenTraceHint.Text = PenTrial.Recording
            ? RemotePenMode.Label + " · 双击两次，轻捏一次"
            : RemotePenMode.Label + " · 测量已结束";
    }

    // Manual controls verify the editor actions without incrementing gesture counts.
    private void TryEraser_Click(object sender, RoutedEventArgs e) => TogglePenDoubleTapEraser();
    private void TryToolSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsAtPenPosition(useHover: false);

    private void RestartPenTrace_Click(object sender, RoutedEventArgs e) => PenTrial.Start();
    private void ViewPenTrace_Click(object sender, RoutedEventArgs e) => PenTrial.ShowReport(Window.GetWindow(this));

    /// <summary>
    /// 只在编辑器挂载时观察当前窗口的 WM_POINTER 和 WM_INPUT。
    /// 旧的 WinTab 侧车仍遵守原有开关。
    /// </summary>
    private void StartWinTabButtonMonitor()
    {
        if (Application.Current?.MainWindow is { } mainWindow &&
            PresentationSource.FromVisual(mainWindow) is HwndSource hwndSource)
        {
            if (!_horizontalWheelHookAttached || !ReferenceEquals(_horizontalWheelHookSource, hwndSource))
            {
                _horizontalWheelHookSource?.RemoveHook(MainWindowHorizontalWheelHook);
                hwndSource.AddHook(MainWindowHorizontalWheelHook);
                _horizontalWheelHookSource = hwndSource;
                _horizontalWheelHookAttached = true;
            }
            _pointerButtonMonitor.TryStart(hwndSource);
            _rawPenButtonMonitor.TryStart(hwndSource);
        }

        // WinTab 侧键通道走独立侧车进程：主进程（WPF）绝不打开任何 WinTab 上下文。
        _winTabButtonMonitor.TryStart();
    }

    private const int WmMouseHWheel = 0x020E;

    private IntPtr MainWindowHorizontalWheelHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmMouseHWheel || _editorViewModel is null ||
            !IsWorkspaceCanvasInputSource(Mouse.DirectlyOver as DependencyObject))
        {
            return IntPtr.Zero;
        }

        var delta = unchecked((short)((long)wParam >> 16));
        if (delta == 0)
        {
            return IntPtr.Zero;
        }

        // WM_MOUSEHWHEEL 正值表示向右滚动（拇指右推/双指左滑产生），
        // SmoothScrollController 的正方向同样向右；这里不能再取反。
        var scrollDelta = delta;
        if (_editorViewModel.IsWhiteboardDocument)
        {
            WhiteboardWorkspace.ScrollHorizontalBy(scrollDelta);
        }
        else
        {
            Workspace.ScrollHorizontalBy(scrollDelta);
        }

        handled = true;
        return IntPtr.Zero;
    }

    public bool IsCompactLayout
    {
        get => (bool)GetValue(IsCompactLayoutProperty);
        private set => SetValue(IsCompactLayoutProperty, value);
    }

    public bool IsDenseLayout
    {
        get => (bool)GetValue(IsDenseLayoutProperty);
        private set => SetValue(IsDenseLayoutProperty, value);
    }

    public bool IsChromeCollapsed
    {
        get => (bool)GetValue(IsChromeCollapsedProperty);
        private set => SetValue(IsChromeCollapsedProperty, value);
    }

    private void UpdateResponsiveState()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        var isCompact = width > 0 && width < 1320;
        var isDense = !isCompact && width > 0 && (width < 1520 || (height > 0 && height < 940));

        if (IsCompactLayout != isCompact)
        {
            IsCompactLayout = isCompact;
        }

        if (IsDenseLayout != isDense)
        {
            IsDenseLayout = isDense;
        }
    }

    private void EditorLayout_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _spaceTapPending = false;
        if (_activeMouseGesture == MouseGestureKind.RightErase)
        {
            EndRightButtonEraser();
        }
        else if (_activeMouseGesture == MouseGestureKind.MiddleLasso)
        {
            EndMiddleButtonLasso();
        }

        if (_stylusButtonRestoreTool is not null)
        {
            RestoreStylusButtonTool();
        }

        // 切换文档时清除侧键手势的锁存状态：任何一次释放事件丢失（驱动吞掉、
        // 焦点切换、标签切换）都会让下一次普通落笔被当成侧键套索手势。
        _penSelectionButtonIsDown = false;
        _isPenButtonSelectionGesture = false;
        _penSelectionButtonDevice = null;
        _penSelectionStylusButtonGuid = null;
        _stylusTipIsDown = false;

        if (_mousePenTemporaryTool is EditorToolKind pendingTool)
        {
            // 数据上下文切换前结束按键启动的临时工具，避免状态跨文档残留。
            _mousePenTemporaryTool = null;
            _mousePenTemporaryButton = null;
            if (pendingTool == EditorToolKind.Select)
            {
                _editorViewModel?.EndTemporarySelection();
            }
            else if (pendingTool == EditorToolKind.Lasso)
            {
                _editorViewModel?.EndTemporaryLasso();
            }
        }

        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged -= EditorViewModel_PropertyChanged;
        }

        _penButtonActions.Clear();
        _penButtonEventGate.Clear();
        _penGestureRecognizer.Cancel();
        _gestureGate.Clear();
        _lastPenHoverScreenPoint = null;

        _editorViewModel = e.NewValue as ViewModels.EditorViewModel;

        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged += EditorViewModel_PropertyChanged;
            IsChromeCollapsed = _editorViewModel.IsChromeCollapsed;
            QueueThumbnailFollow();
        }
        else
        {
            IsChromeCollapsed = false;
        }
    }

    // Waiting for a short pause avoids re-laying out the thumbnail list on every wheel tick.
    private readonly DispatcherTimer _thumbnailFollowTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(125),
    };

    private void QueueThumbnailFollow()
    {
        _thumbnailFollowTimer.Stop();
        if (IsLoaded && _editorViewModel is { IsThumbnailSidebarVisible: true, CurrentPageNumber: > 0 })
        {
            _thumbnailFollowTimer.Start();
        }
    }

    private void FollowCurrentThumbnail(object? sender, EventArgs e)
    {
        _thumbnailFollowTimer.Stop();
        if (!IsLoaded || !ThumbnailList.IsVisible || _editorViewModel is not { } editor)
        {
            return;
        }

        var index = editor.CurrentPageNumber - 1;
        if ((uint)index < (uint)editor.Thumbnails.Count)
        {
            ThumbnailList.ScrollIntoView(editor.Thumbnails[index]);
        }
    }

    private void PositionSaveToast(object? sender, EventArgs e)
    {
        if (!SaveToast.IsVisible || SaveToast.ActualHeight <= 0) return;

        var slot = new Rect((WorkspaceHost.ActualWidth - SaveToast.ActualWidth) / 2, 14,
            SaveToast.ActualWidth, SaveToast.ActualHeight);
        void ClearOverlay(FrameworkElement overlay)
        {
            if (!overlay.IsVisible || overlay.ActualHeight <= 0) return;
            var bounds = overlay.TransformToAncestor(WorkspaceHost).TransformBounds(new Rect(overlay.RenderSize));
            if (slot.IntersectsWith(Rect.Inflate(bounds, 8, 8)))
                slot.Y = Math.Ceiling(bounds.Bottom + 10);
        }

        ClearOverlay(FindBar);
        ClearOverlay(RecognitionNotice);
        ClearOverlay(WhiteboardWorkspace.BoardHeader);
        ClearOverlay(WorkspaceToolbar);
        AvoidReviewTarget(ref slot);
        if (SaveToast.Margin.Top != slot.Top)
            SaveToast.Margin = new Thickness(0, slot.Top, 0, 0);
    }

    private void AvoidReviewTarget(ref Rect message)
    {
        if (!Workspace.ReviewCue.IsVisible || Workspace.ReviewFocus.Data is not { } focus ||
            focus.IsEmpty() || !Workspace.ReviewCue.IsDescendantOf(WorkspaceHost)) return;
        var target = Workspace.ReviewCue.TransformToAncestor(WorkspaceHost).TransformBounds(focus.Bounds);
        if (message.IntersectsWith(Rect.Inflate(target, 6, 6)) &&
            target.Bottom + 10 + message.Height < WorkspaceHost.ActualHeight)
            message.Y = Math.Ceiling(target.Bottom + 10);
    }

    private void PositionRecognitionNotice(object? sender, EventArgs e)
    {
        if (!RecognitionNotice.IsVisible || RecognitionNotice.ActualHeight <= 0 ||
            RecognitionNotice.RenderTransform is not TranslateTransform shift) return;
        Rect Bounds(FrameworkElement element) =>
            element.TransformToAncestor(WorkspaceHost).TransformBounds(new Rect(element.RenderSize));
        var notice = Bounds(RecognitionNotice);
        notice.Offset(0, -shift.Y);
        var result = notice;
        if (FindBar.IsVisible && result.IntersectsWith(Bounds(FindBar)))
            result.Y = Bounds(FindBar).Bottom + 8;
        if (SelectionTools.IsVisible && result.IntersectsWith(Bounds(SelectionTools)))
            result.Y = Math.Max(8, Bounds(SelectionTools).Top - result.Height - 8);
        AvoidReviewTarget(ref result);
        if (Math.Abs(result.Top - notice.Top - shift.Y) > .5) shift.Y = result.Top - notice.Top;
    }

    private void PositionSelectionTools()
    {
        var width = WorkspaceHost.ActualWidth;
        var height = WorkspaceHost.ActualHeight;
        // The copy and conversion commands make an OCR selection wider
        // than ordinary text. Leave room for the page and zoom controls.
        var travel = Workspace.TravelTools.IsVisible ? Workspace.TravelTools.ActualWidth : 0;
        var bottom = width < Math.Max(865, SelectionTools.ActualWidth + 370 + travel) ? 80d : 23d;
        if (SelectionTools.IsVisible && SelectionTools.ActualHeight > 0)
        {
            // Keep the document stationary. Lift the overlay only when its normal
            // bottom position would hide the selection and there is space above.
            var bounds = Workspace.TextSelectionBounds(WorkspaceHost);
            var bar = new Rect((width - SelectionTools.ActualWidth) / 2, height - bottom - SelectionTools.ActualHeight,
                SelectionTools.ActualWidth, SelectionTools.ActualHeight);
            if (bar.IntersectsWith(bounds) && bounds.Top > bar.Height + 24)
                bottom = Math.Ceiling(height - bounds.Top + 12);
        }
        SelectionTools.Margin = new Thickness(0, 0, 0, bottom);
    }

    private void ShowSearchResults()
    {
        if (_editorViewModel is not { IsPdfDocument: true, HasDocument: true, IsPdfEditing: false,
                IsCommentEditorOpen: false } editor) return;
        var query = FindBar.IsVisible ? FindBar.Query.Text :
            editor.ActiveTextRange is { Text.Length: > 0 and <= 120 } range ? range.Text.ReplaceLineEndings(" ") : "";
        FindBar.Close();
        Study.OpenSearch(Workspace, query);
    }

    private void EditorViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.EditorViewModel.ActiveTextRange))
            Dispatcher.InvokeAsync(PositionSelectionTools, DispatcherPriority.Loaded);
        // Page refresh also raises HasDocument. Close only on an actual transition.
        if (e.PropertyName == nameof(ViewModels.EditorViewModel.DocumentPath) ||
            e.PropertyName == nameof(ViewModels.EditorViewModel.CurrentPageNumber) && _editorViewModel?.CurrentPageNumber == 0 ||
            e.PropertyName == nameof(ViewModels.EditorViewModel.HasDocument) && _editorViewModel?.HasDocument != true ||
            e.PropertyName == nameof(ViewModels.EditorViewModel.IsPdfEditing) && _editorViewModel?.IsPdfEditing == true)
        {
            FindBar.Close();
            Study.Close();
        }
        if (e.PropertyName == nameof(ViewModels.EditorViewModel.IsThumbnailSidebarVisible)) Study.Close();
        if (e.PropertyName is nameof(ViewModels.EditorViewModel.CurrentPageNumber) or
            nameof(ViewModels.EditorViewModel.IsThumbnailSidebarVisible))
        {
            Study.FollowPage();
            QueueThumbnailFollow();
            return;
        }

        if (e.PropertyName is not nameof(ViewModels.EditorViewModel.IsChromeCollapsed) and
            not nameof(ViewModels.EditorViewModel.IsFullscreenToolbarExpanded))
        {
            return;
        }

        if (_editorViewModel is not null)
        {
            IsChromeCollapsed = _editorViewModel.IsChromeCollapsed;
        }

        InvalidateVisual();
        InvalidateMeasure();
        InvalidateArrange();
        UpdateLayout();
    }

    private void HandleUndoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus() && !Workspace.BlockEditor.IsKeyboardFocusWithin)
        {
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.Undo() == true)
        {
            e.Handled = true;
            return;
        }

        if (vm?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.Undo();
        }
        else
        {
            Workspace.Undo();
        }

        e.Handled = true;
    }

    private void HandleRedoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus() && !Workspace.BlockEditor.IsKeyboardFocusWithin)
        {
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.Redo() == true)
        {
            e.Handled = true;
            return;
        }

        if (vm?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.Redo();
        }
        else
        {
            Workspace.Redo();
        }

        e.Handled = true;
    }

    private void HandleUndoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus() && !Workspace.BlockEditor.IsKeyboardFocusWithin)
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        e.CanExecute = CanUndoActiveHistory();
        e.Handled = true;
    }

    private void HandleRedoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus() && !Workspace.BlockEditor.IsKeyboardFocusWithin)
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        e.CanExecute = CanRedoActiveHistory();
        e.Handled = true;
    }

    private void HandleDeleteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            return;
        }

        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } &&
            WhiteboardWorkspace.CanDeleteSelection)
        {
            WhiteboardWorkspace.DeleteSelection();
        }
        else if (Workspace.CanDeleteSelection)
        {
            Workspace.DeleteSelection();
        }

        e.Handled = true;
    }

    private void HandleDeleteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsTextEditingFocus())
        {
            e.CanExecute = false;
            e.Handled = true;
            return;
        }

        e.CanExecute = DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true }
            ? WhiteboardWorkspace.CanDeleteSelection
            : Workspace.CanDeleteSelection;
        e.Handled = true;
    }

    private void HandleSelectionScaleUpExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } whiteboard)
        {
            if (WhiteboardWorkspace.HasLassoSelection)
            {
                WhiteboardWorkspace.ScaleSelection(1.05);
            }
            else
            {
                whiteboard.ZoomIn();
            }
        }
        else
        {
            if (Workspace.HasLassoSelection)
            {
                Workspace.ScaleSelection(1.05);
            }
            else
            {
                (DataContext as ViewModels.EditorViewModel)?.ZoomIn();
            }
        }
        e.Handled = true;
    }

    private void HandleSelectionScaleDownExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true } whiteboard)
        {
            if (WhiteboardWorkspace.HasLassoSelection)
            {
                WhiteboardWorkspace.ScaleSelection(0.95);
            }
            else
            {
                whiteboard.ZoomOut();
            }
        }
        else
        {
            if (Workspace.HasLassoSelection)
            {
                Workspace.ScaleSelection(0.95);
            }
            else
            {
                (DataContext as ViewModels.EditorViewModel)?.ZoomOut();
            }
        }
        e.Handled = true;
    }

    private void HandleSelectionScaleCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is ViewModels.EditorViewModel { HasDocument: true };
        e.Handled = true;
    }

    private void CancelRecognition(object sender, RoutedEventArgs e)
    {
        if (_editorViewModel?.IsExporting == true) _editorViewModel.CancelExport();
        else _editorViewModel?.CancelRecognition();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_editorViewModel is { IsPageOperationInProgress:true } or { IsVersionBusy:true })
        {
            e.Handled = true;
            return;
        }
        if (Versions.IsVisible) { Versions.HandleKey(e); return; }
        if (Proof.IsVisible) { Proof.HandleKey(e); return; }
        if (Comparison.IsVisible) { Comparison.HandleKey(e); return; }
        if (Study.RouteStudyKey(e, Keyboard.Modifiers)) return;
        if (TryHandlePenShortcutFromHost(e))
        {
            return;
        }

        if (TryBeginStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F11 && DataContext is ViewModels.EditorViewModel fullscreenEditor)
        {
            fullscreenEditor.ToggleFullscreen();
            e.Handled = true;
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        if (e.Key == Key.Escape && vm is not null && (vm.IsAnyPopupOpen || vm.IsCommentEditorOpen || vm.IsSettingsOpen || vm.IsCommentSettingsOpen || vm.IsPenSettingsOpen))
        {
            if (vm.IsPenSettingsOpen)
            {
                vm.ClosePenSettings();
            }
            else if (vm.IsSettingsOpen || vm.IsCommentSettingsOpen)
            {
                vm.CloseSettings();
            }
            else if (vm.IsCommentActionOpen)
            {
                // Cancel just the pending comment; closing every popup inside a child layer
                // would leave the layer being edited.
                vm.CancelCommentAction();
            }
            else
            {
                vm.CloseAllPopups();
            }
            e.Handled = true;
            return;
        }

        var isTextInputFocused = IsTextEditingFocus();
        if (TryPdfHistoryShortcut(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && vm?.IsExporting == true && !isTextInputFocused)
        {
            vm.CancelExport();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Mouse.Captured is ScanSelectionDrag drag)
        {
            drag.Cancel();
            e.Handled = true;
            return;
        }
        if (vm?.IsPdfEditing == true && e.Key == Key.Escape && Workspace.BlockEditor.CancelBlockDrag())
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Alt && (e.Key == Key.System ? e.SystemKey : e.Key) is Key.Left or Key.Right &&
            (!isTextInputFocused || Study.IsKeyboardFocusWithin || FindBar.IsKeyboardFocusWithin) &&
            Workspace.Travel((e.Key == Key.System ? e.SystemKey : e.Key) == Key.Right))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
            vm is { IsPdfDocument: true, HasDocument: true, IsPdfEditing: false, IsCommentEditorOpen: false })
        {
            ShowSearchResults();
            e.Handled = true;
            return;
        }
        if (Study.IsVisible && e.Key == Key.Escape && (Study.IsKeyboardFocusWithin || !isTextInputFocused))
        {
            if (!Study.CloseRound() && !Study.CloseHandout()) Study.Close();
            e.Handled = true;
            return;
        }
        if (Study.ShowingNotes && e.Key == Key.F3 && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
            (!isTextInputFocused || Study.IsKeyboardFocusWithin))
        {
            Study.NavigateNote(Keyboard.Modifiers == ModifierKeys.Shift);
            e.Handled = true;
            return;
        }
        if (Study.ShowingSearch && e.Key == Key.F3)
        {
            Study.Navigate(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
            return;
        }
        if (FindBar.IsVisible && e.Key == Key.Escape && (!isTextInputFocused || FindBar.IsKeyboardFocusWithin))
        {
            FindBar.Close();
            e.Handled = true;
            return;
        }
        if (FindBar.IsVisible && e.Key == Key.F3)
        {
            _ = FindBar.SearchAsync(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
            return;
        }
        if (!isTextInputFocused && vm is not null && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.Escape)
            {
                if (vm.ShowTextBar) { vm.ClearTextRange(); e.Handled = true; return; }
                if (vm.IsChoosingOcrArea || vm.IsOcrBusy) { vm.CancelRecognition(); e.Handled = true; return; }
                if (vm.IsPdfEditing) { vm.CancelEditStep(); e.Handled = true; return; }
            }
            if (e.Key == Key.Delete && vm.HasActiveMark) { vm.DeleteTextMark(); e.Handled = true; return; }
        }

        // Do not steal text-editing shortcuts from comment editors.
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !isTextInputFocused)
        {
            if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument)
            {
                // 不用格式探测做前置拦截：探测注定列不全各家软件的格式名，
                // 误判“无图像”时整条粘贴会静默落空。统一交给提取逻辑，
                // 提不到图像时会弹出剪贴板实际格式清单——粘贴必定有反馈。
                DebugLog.Write("[Paste] Ctrl+V routed to PasteContentClipboard.");
                editor.PasteContentClipboard();
                e.Handled = true;
                return;
            }
        }

        if (isTextInputFocused || ShouldPreserveControlNavigation(e.Key))
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && TrySelectToolShortcut(e.Key))
        {
            e.Handled = true;
            return;
        }

        var isWhiteboard = DataContext is ViewModels.EditorViewModel { IsWhiteboardDocument: true };
        var hasLassoSelection = isWhiteboard
            ? WhiteboardWorkspace.HasLassoSelection
            : Workspace.HasLassoSelection;

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.A)
        {
            if (isWhiteboard) WhiteboardWorkspace.SelectAllEditableContent(); else Workspace.SelectAllEditableContent();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && hasLassoSelection)
        {
            if (isWhiteboard) WhiteboardWorkspace.ClearEditableSelection(); else Workspace.ClearEditableSelection();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            switch (e.Key)
            {
                case Key.OemPlus:
                case Key.Add:
                    if (hasLassoSelection)
                    {
                        if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.05); else Workspace.ScaleSelection(1.05);
                    }
                    else
                    {
                        vm?.ZoomIn();
                    }
                    e.Handled = true;
                    return;
                case Key.OemMinus:
                case Key.Subtract:
                    if (hasLassoSelection)
                    {
                        if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(0.95); else Workspace.ScaleSelection(0.95);
                    }
                    else
                    {
                        vm?.ZoomOut();
                    }
                    e.Handled = true;
                    return;
                case Key.D0 when !hasLassoSelection:
                    vm?.ResetZoom();
                    e.Handled = true;
                    return;
            }
        }

        if (!hasLassoSelection)
        {
            return;
        }

        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10d : 2d;
        switch (e.Key)
        {
            case Key.Left:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(-step, 0); else Workspace.NudgeSelection(-step, 0);
                e.Handled = true;
                break;
            case Key.Right:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(step, 0); else Workspace.NudgeSelection(step, 0);
                e.Handled = true;
                break;
            case Key.Up:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(0, -step); else Workspace.NudgeSelection(0, -step);
                e.Handled = true;
                break;
            case Key.Down:
                if (isWhiteboard) WhiteboardWorkspace.NudgeSelection(0, step); else Workspace.NudgeSelection(0, step);
                e.Handled = true;
                break;
            case Key.R when vm?.HasSelectedImageAnnotations == true &&
                            !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) &&
                            !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt):
                vm.BeginHistoryTransaction();
                vm.RotateSelectedImageAnnotations(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -15 : 15);
                vm.EndHistoryTransaction();
                e.Handled = true;
                break;
            case Key.OemPlus:
            case Key.Add:
                if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.1); else Workspace.ScaleSelection(1.1);
                e.Handled = true;
                break;
            case Key.OemMinus:
            case Key.Subtract:
                if (isWhiteboard) WhiteboardWorkspace.ScaleSelection(1.0 / 1.1); else Workspace.ScaleSelection(1.0 / 1.1);
                e.Handled = true;
                break;
            case Key.Delete:
            case Key.Back:
                if (isWhiteboard) WhiteboardWorkspace.DeleteSelection(); else Workspace.DeleteSelection();
                e.Handled = true;
                break;
        }
    }

    private void ScrimBorder_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AddPagePopup.IsOperationInProgress || WhiteMarginPopup.IsOperationInProgress)
        {
            return;
        }

        if (DataContext is ViewModels.EditorViewModel editor)
        {
            if (editor.IsCommentActionOpen
                || editor.IsDeleteConfirmationOpen
                || editor.IsLayerNameOpen
                || editor.IsLayerEditorOpen)
            {
                e.Handled = true;
                return;
            }

            editor.CloseAllPopups();
        }

        e.Handled = true;
    }

    private void CommentEditorLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor)
        {
            editor.CloseCommentEditor();
        }

        e.Handled = true;
    }

    private void CommentEditorOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void CommentSettingsBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor)
        {
            editor.CloseSettings();
        }

        e.Handled = true;
    }

    private void CommentSettingsPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    /// <summary>
    /// 面板外的任何点击都关闭“数位笔按键设置”：用隧道事件在布局层收口，
    /// 不依赖遮罩是否可命中，也不依赖面板内部任何绑定是否成功。
    /// </summary>
    private void PenSettingsLayer_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsWithinPenSettingsCard(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (DataContext is ViewModels.EditorViewModel editor)
        {
            editor.ClosePenSettings();
        }

        e.Handled = true;
    }

    private static bool IsWithinPenSettingsCard(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is PenSettingsOverlay)
            {
                return true;
            }

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (Comparison.IsVisible || Proof.IsVisible || Versions.IsVisible) return;
        if (TryEndStylusKeyboardShortcut(e))
        {
            e.Handled = true;
        }
    }

    private void OnToolButtonClick(object sender, RoutedEventArgs e)
    {
        // Pointer selection should return Space to the canvas. Tab navigation keeps
        // focus on the button so Space still activates it normally.
        if (e.OriginalSource is ButtonBase button && _editorViewModel is { } editor &&
            button.Command == editor.SelectToolCommand &&
            InputManager.Current.MostRecentInputDevice is MouseDevice or StylusDevice)
        {
            RestoreWorkspaceKeyboardFocus();
        }
    }

    internal bool TryHandleSpaceShortcut(KeyEventArgs e)
    {
        // The window forwards both preview events, including when it has focus.
        // Commit on release so Space + drag keeps the whiteboard's temporary pan.
        var down = e.RoutedEvent == Keyboard.PreviewKeyDownEvent;
        if (e.Key != Key.Space)
        {
            if (down) _spaceTapPending = false;
            return false;
        }

        if (down && e.IsRepeat)
        {
            e.Handled = _spaceTapPending;
            return e.Handled;
        }

        var pending = _spaceTapPending;
        _spaceTapPending = false;
        if ((!down && !pending) || Keyboard.Modifiers != ModifierKeys.None || IsTextEditingFocus() ||
            e.OriginalSource is TextBoxBase or PasswordBox or ButtonBase or Selector or
                Slider or ScrollBar or MenuItem or ListBoxItem or TreeViewItem or TabItem ||
            _editorViewModel is not { HasDocument: true } editor ||
            editor.IsAnyPopupOpen || editor.IsCommentEditorOpen || editor.IsInlineCommentSettingsOpen || editor.IsSettingsOpen ||
            editor.IsCommentSettingsOpen || editor.IsPenSettingsOpen || editor.PenSettings.IsCapturingShortcut ||
            editor.PenSettings.MatchesDoubleTapShortcut(Key.Space, ModifierKeys.None) ||
            editor.PenSettings.MatchesSqueezeShortcut(Key.Space, ModifierKeys.None) ||
            _stylusTipIsDown || _activeMouseGesture != MouseGestureKind.None || Mouse.Captured is not null ||
            editor.IsTemporaryEraserActive || editor.IsTemporarySelectionActive || editor.IsTemporaryLassoActive)
        {
            return false;
        }

        _spaceTapPending = down;
        if (!down)
        {
            editor.ToggleSelectionTool();
            FocusActiveWorkspace();
        }

        e.Handled = true;
        return true;
    }

    private bool TrySelectToolShortcut(Key key)
    {
        if (DataContext is not ViewModels.EditorViewModel editor || !editor.HasDocument)
        {
            return false;
        }

        var tool = key switch
        {
            Key.V => EditorToolKind.Select,
            Key.P => EditorToolKind.Pen,
            Key.H => EditorToolKind.Highlighter,
            Key.E => EditorToolKind.Eraser,
            Key.L => EditorToolKind.Lasso,
            Key.S => EditorToolKind.Shape,
            Key.C => EditorToolKind.Comment,
            _ => (EditorToolKind?)null,
        };
        if (tool is not EditorToolKind selectedTool)
        {
            return false;
        }

        editor.SelectTool(selectedTool);
        FocusActiveWorkspace();
        return true;
    }

    public bool TrySelectToolShortcutFromHost(Key key)
        => TrySelectToolShortcut(key);

    public bool TryHandleStylusShortcutFromHost(KeyEventArgs e)
    {
        if (TryBeginStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return true;
        }

        return false;
    }

    public bool TryHandleStylusShortcutKeyUpFromHost(KeyEventArgs e)
    {
        if (TryEndStylusKeyboardShortcut(e))
        {
            e.Handled = true;
            return true;
        }

        return false;
    }

    private bool HasEditableSelection()
        => _editorViewModel?.HasEditableSelection == true
            || (_editorViewModel?.IsWhiteboardDocument == true ? WhiteboardWorkspace.HasLassoSelection : Workspace.HasLassoSelection);

    public bool HasActiveEditableSelection => HasEditableSelection();

    internal bool TryPdfHistoryShortcut(Key key, ModifierKeys modifiers)
    {
        if (_editorViewModel is not { IsPdfEditing: true } vm ||
            IsTextEditingFocus() && !Workspace.BlockEditor.IsKeyboardFocusWithin) return false;
        if (vm.ObjectMode && Workspace.BlockEditor.ObjectShortcut(key,modifiers))return true;
        if (key == Key.Z && modifiers == ModifierKeys.Control) vm.Undo();
        else if (key == Key.Y && modifiers == ModifierKeys.Control ||
                 key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) vm.Redo();
        else return false;
        return true;
    }

    public bool CanUndoActive => CanUndoActiveHistory();

    public bool CanRedoActive => CanRedoActiveHistory();

    public void UndoActive()
    {
        TryUndoActiveHistory();
    }

    public void RedoActive()
    {
        TryRedoActiveHistory();
    }

    private bool CanUndoActiveHistory()
    {
        if (DataContext is not ViewModels.EditorViewModel vm)
        {
            return false;
        }

        return vm.CanUndo;
    }

    private bool CanRedoActiveHistory()
    {
        if (DataContext is not ViewModels.EditorViewModel vm)
        {
            return false;
        }

        return vm.CanRedo;
    }

    private bool TryUndoActiveHistory()
    {
        if (DataContext is not ViewModels.EditorViewModel vm)
        {
            return false;
        }

        return vm.Undo();
    }

    private bool TryRedoActiveHistory()
    {
        if (DataContext is not ViewModels.EditorViewModel vm)
        {
            return false;
        }

        return vm.Redo();
    }

    public void DeleteActiveSelection() => DeleteSelectionFromUi();

    public void NudgeActiveSelection(double deltaX, double deltaY)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.NudgeSelection(deltaX, deltaY);
        }
        else
        {
            Workspace.NudgeSelection(deltaX, deltaY);
        }
    }

    public void ScaleActiveSelection(double scaleFactor)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ScaleSelection(scaleFactor);
        }
        else
        {
            Workspace.ScaleSelection(scaleFactor);
        }
    }

    public void SelectAllActiveContent()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.SelectAllEditableContent();
        }
        else
        {
            Workspace.SelectAllEditableContent();
        }
    }

    public void ClearActiveSelection()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ClearEditableSelection();
        }
        else
        {
            Workspace.ClearEditableSelection();
        }
    }

    private static bool IsTextEditingFocus()
        => Keyboard.FocusedElement is TextBoxBase or PasswordBox;

    private static bool ShouldPreserveControlNavigation(Key key)
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        var preservesNavigation = key is Key.Left or Key.Right or Key.Up or Key.Down or
            Key.Home or Key.End or Key.PageUp or Key.PageDown;
        if (!preservesNavigation)
        {
            return false;
        }

        return FindVisualAncestor<Slider>(focused) is not null
            || FindVisualAncestor<ScrollBar>(focused) is not null
            || FindVisualAncestor<ComboBox>(focused) is not null
            || FindVisualAncestor<Selector>(focused) is not null
            || FindVisualAncestor<ButtonBase>(focused) is not null;
    }

    private static T? FindVisualAncestor<T>(DependencyObject source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = InputTree.GetParent(current);
        }

        return null;
    }

    private void FocusActiveWorkspace()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.FocusWorkspaceForKeyboard();
        }
        else
        {
            Workspace.FocusWorkspaceForKeyboard();
        }
    }

    private void ApplySelectionColor(Color color)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionColor(color);
        else Workspace.ApplySelectionColor(color);
        RestoreWorkspaceKeyboardFocus();
    }

    private void ApplySelectionThickness(double thickness)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionThickness(thickness);
        else Workspace.ApplySelectionThickness(thickness);
        RestoreWorkspaceKeyboardFocus();
    }

    private void ApplySelectionFill(Color color)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.ApplySelectionFill(color);
        else Workspace.ApplySelectionFill(color);
        RestoreWorkspaceKeyboardFocus();
    }

    private void DeleteSelectionFromUi()
    {
        if (_editorViewModel?.IsWhiteboardDocument == true) WhiteboardWorkspace.DeleteSelection();
        else Workspace.DeleteSelection();
        RestoreWorkspaceKeyboardFocus();
    }

    private void RestoreWorkspaceKeyboardFocus()
    {
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(FocusActiveWorkspace));
    }

    private void WorkspaceHost_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        HandleWorkspaceMouseButtonDown(e);
    }

    private void HandleWorkspaceMouseButtonDown(MouseButtonEventArgs e)
    {
        if (HandlePenMouseButtonGesture(e, PenButtonPhase.Down))
        {
            e.Handled = true;
            return;
        }

        // 笔按键映射必须先于“非画布/批注”早退处理，否则设置里选好的动作
        // 在覆盖层、批注或工作区边缘上会被识别却永远不执行。
        var penDispatch = DispatchPenPromotedMouseButton(e);
        if (penDispatch is not null)
        {
            if (string.Equals(penDispatch.ActionId, PenButtonActionIds.RightClick, StringComparison.OrdinalIgnoreCase) && penDispatch.IsExecuted)
            {
                // 原生鼠标右键事件继续传播，由 WPF 打开与鼠标完全一致的菜单。
                return;
            }

            if (!string.Equals(penDispatch.ActionId, PenButtonActionIds.None, StringComparison.OrdinalIgnoreCase) ||
                penDispatch.Status is PenButtonDispatchStatus.IgnoredDisabled
                    or PenButtonDispatchStatus.IgnoredDuplicate)
            {
                e.Handled = penDispatch.Status != PenButtonDispatchStatus.IgnoredUnbound;
                return;
            }
        }

        if (!IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject) ||
            IsCommentAnnotationHit(Mouse.DirectlyOver as DependencyObject))
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            BeginRightButtonEraser(e);
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle)
        {
            // 中键拖动＝套索（用户确认这是预期行为）。
            BeginMiddleButtonLasso(e);
            e.Handled = true;
        }
    }

    /// <summary>
    /// 驱动把笔按键提升成鼠标右键/中键时的统一执行入口。
    /// 画布子节点和布局根节点都调用它，避免事件目标不在 WorkspaceHost 时只识别不执行。
    /// </summary>
    private PenButtonDispatchResult? DispatchPenPromotedMouseButton(
        MouseButtonEventArgs e,
        PenButtonPhase phase = PenButtonPhase.Down)
    {
        if (e.ChangedButton is not (MouseButton.Right or MouseButton.Middle) ||
            !PenButtonInputService.TryGetAction(e, _activeStylusDevice, out _))
        {
            return null;
        }

        var key = e.ChangedButton == MouseButton.Right
            ? PenButtonMapping.RightClickKey
            : PenButtonMapping.MiddleClickKey;
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice ?? _activeStylusDevice);
        // 提升鼠标事件带上了被按下的物理侧键名：绑定解析与按键识别都回到物理槽位，
        // 避免“设置面板存的是侧键行、派发查的是提升键行”导致自定义动作失效。
        var heldButtonName = PenButtonInputService.GetHeldSideButtonName(e.StylusDevice ?? _activeStylusDevice);
        var inputEvent = PenButtonInputService.CreatePromotedMouseEvent(
            key,
            phase,
            deviceId,
            heldButtonName);
        // 识别上报先于判重：设置面板必须看到每一次真实按键，即使执行被判重吞掉。
        ReportPenButtonInput(inputEvent);

        // 只有“提升自笔尖的鼠标事件”或“侧键此刻确实按着”才按笔按键执行。
        // 仅凭“笔在感应范围内”就把普通鼠标右键/中键当成笔按键，会吞掉鼠标
        // 中键平移（界面提示明确写了中键平移），也会把普通右键误判成笔手势。
        if (e.StylusDevice is null)
        {
            var heldSideButton = PenButtonInputService.GetHeldSideButtonName(e.StylusDevice)
                                 ?? PenButtonInputService.GetHeldSideButtonName(_activeStylusDevice)
                                 ?? PenButtonInputService.GetHeldSideButtonName(Stylus.CurrentStylusDevice);
            if (string.IsNullOrEmpty(heldSideButton))
            {
                DebugLog.Write(
                    $"[PenButton] deviceId={deviceId}, buttonId={key}, phase={phase}, actionId=<mouse>, status=IgnoredPlainMouse");
                return null;
            }
        }

        if (_penButtonEventGate.IsPromotedDuplicate(inputEvent))
        {
            DebugLog.Write(
                $"[PenButton] deviceId={deviceId}, buttonId={key}, phase={phase}, actionId=<duplicate>, status={PenButtonDispatchStatus.IgnoredDuplicate}, reason=stylus event already dispatched");
            return new PenButtonDispatchResult(
                PenButtonAction.None,
                PenButtonDispatchStatus.IgnoredDuplicate,
                "同一物理按键已由 Stylus 事件执行，忽略重复的提升鼠标事件。")
            {
                ActionId = PenButtonActionIds.None,
            };
        }

        var actionId = phase == PenButtonPhase.Up
            ? _penButtonActions.ResolveForRelease(
                deviceId,
                key,
                () => ResolvePenButtonActionId(key, heldButtonName, deviceId))
            : ResolvePenButtonActionId(key, heldButtonName, deviceId);
        var callbacks = CreatePenMouseButtonCallbacks(e);
        var result = DispatchPenButton(
            key,
            heldButtonName,
            actionId,
            deviceId,
            e.OriginalSource as DependencyObject,
            e.StylusDevice,
            isPromotedMouseEvent: true,
            callbacks,
            phase);
        if (phase == PenButtonPhase.Down)
        {
            _penButtonActions.Begin(deviceId, key, result);
        }
        else
        {
            _penButtonActions.End(deviceId, key);
        }

        return result;
    }

    private PenButtonActionCallbacks CreatePenMouseButtonCallbacks(MouseButtonEventArgs e)
        => new()
        {
            Undo = () => ExecuteEditorUndoRedo(undo: true),
            Redo = () => ExecuteEditorUndoRedo(undo: false),
            OpenToolSettings = () => RunPenGesture(PenGestureKind.Squeeze, "promoted", "提升按键绑定"),
            ToggleEraser = () => RunPenGesture(PenGestureKind.DoubleTap, "promoted", "提升按键绑定"),
            BeginTemporaryTool = tool =>
            {
                if (_editorViewModel is not { HasDocument: true } editor)
                {
                    return false;
                }

                if (tool == EditorToolKind.Eraser)
                {
                    BeginRightButtonEraser(e);
                    return true;
                }

                _mousePenTemporaryTool = tool;
                _mousePenTemporaryButton = e.ChangedButton;
                if (tool == EditorToolKind.Select)
                {
                    editor.BeginTemporarySelection();
                }
                else
                {
                    editor.BeginTemporaryLasso();
                }

                FocusActiveWorkspace();
                return true;
            },
            EndTemporaryTool = tool => TryEndMouseTemporaryToolAction(e, tool),
            BeginSelectionGesture = isTipDown =>
            {
                if (_editorViewModel is not { HasDocument: true })
                {
                    return false;
                }

                _penSelectionButtonIsDown = true;
                _penSelectionButtonDevice = e.StylusDevice;
                // 侧键若是在落笔之后才按下（例如握笔时误压），绝不把正在进行的
                // 书写切换成套索；只有“先按住侧键、再落笔”才在笔尖落下时启动手势
                // （WorkspaceHost_PreviewStylusDown 负责那一半）。
                _ = isTipDown;
                return true;
            },
            EndSelectionGesture = () => TryEndMouseSelectionGestureAction(e),
            OpenRightClick = useNative => useNative,
            OnError = exception =>
                DebugLog.WriteException("Promoted pen mouse button execution failed", exception),
        };

    private void EditorLayout_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Comparison.IsVisible || Proof.IsVisible || Versions.IsVisible) return;
        _spaceTapPending = false;
        if (IsPenSettingsOpen() && _editorViewModel is { } diagnosticsEditor)
        {
            diagnosticsEditor.PenSettings.RecordRawInput(
                $"鼠标：{e.ChangedButton} ×{e.ClickCount}");
        }

        // 驱动把笔按键映射成“右键单击/中键”时，这里也能识别到该按键，
        // 因此在“数位笔按键设置”面板上按下它同样会被识别并加入列表。
        var isWorkspaceSource = IsWorkspaceInputSource(e.OriginalSource as DependencyObject);
        if (!isWorkspaceSource && IsPenSettingsOpen())
        {
            ReportPenButtonInputIfPenMouse(e);
        }

        if (!isWorkspaceSource && !IsPenSettingsOpen())
        {
            var rootPenResult = DispatchPenPromotedMouseButton(e);
            if (rootPenResult is not null &&
                (rootPenResult.IsExecuted ||
                 rootPenResult.Status is PenButtonDispatchStatus.IgnoredDisabled
                     or PenButtonDispatchStatus.InvalidAction
                     or PenButtonDispatchStatus.IgnoredDuplicate))
            {
                if (!string.Equals(rootPenResult.ActionId, PenButtonActionIds.RightClick, StringComparison.OrdinalIgnoreCase))
                {
                    e.Handled = true;
                }

                return;
            }
        }

        if (_editorViewModel?.IsInlineCommentSettingsOpen == true &&
            !IsCommentInlineSettingsSource(e.OriginalSource as DependencyObject))
        {
            _editorViewModel.CloseInlineCommentSettings();
        }
    }

    /// <summary>
    /// 根节点 PreviewMouseUp 与 PreviewMouseDown 对称：事件目标不在 WorkspaceHost
    /// 内（工具栏/覆盖层上按下的提升右键/中键）时也要走到释放分发与清理，否则
    /// 按下沿启动的临时工具永远等不到释放沿，表现为“右键擦除后工具莫名切到套索”。
    /// </summary>
    private void EditorLayout_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Comparison.IsVisible || Proof.IsVisible || Versions.IsVisible) return;
        if (IsWorkspaceInputSource(e.OriginalSource as DependencyObject))
        {
            // 画布内事件由 WorkspaceHost 的处理器执行，避免重复派发。
            return;
        }

        if (IsPenSettingsOpen())
        {
            ReportPenButtonInputIfPenMouse(e, PenButtonPhase.Up);
            return;
        }

        HandleWorkspaceMouseButtonUp(e);
    }

    private void ReportPenButtonInputIfPenMouse(
        MouseButtonEventArgs e,
        PenButtonPhase phase = PenButtonPhase.Down)
    {
        if (e.ChangedButton is not (MouseButton.Right or MouseButton.Middle) ||
            !PenButtonInputService.TryGetAction(e, _activeStylusDevice, out _))
        {
            return;
        }

        var key = e.ChangedButton == MouseButton.Right ? PenButtonMapping.RightClickKey : PenButtonMapping.MiddleClickKey;
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice ?? _activeStylusDevice);
        var heldButtonName = PenButtonInputService.GetHeldSideButtonName(e.StylusDevice ?? _activeStylusDevice);
        ReportPenButtonInput(PenButtonInputService.CreatePromotedMouseEvent(key, phase, deviceId, heldButtonName));
    }

    /// <summary>
    /// Clicks inside the inline comment editor must never be treated as "clicked outside",
    /// otherwise the panel dismisses itself on the first click.
    /// </summary>
    private static bool IsCommentInlineSettingsSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is CommentInlineSettingsPopover)
            {
                return true;
            }

            if (current is FrameworkElement element && element.Name == "CommentInlineSettingsLayer")
            {
                return true;
            }

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private void WorkspaceHost_PreviewStylusButtonDown(object sender, StylusButtonEventArgs e)
    {
        var buttonName = e.StylusButton?.Name;
        var buttonKey = PenButtonMapping.BuildStylusButtonKey(e.StylusButton?.Guid, buttonName);
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice);
        if (SkipUnmappedTip(buttonKey, buttonName, deviceId)) return;
        var stylusInput = PenButtonInputService.CreateStylusButtonEvent(
            buttonKey,
            buttonName,
            PenButtonPhase.Down,
            deviceId);
        _penButtonEventGate.ObserveStylus(stylusInput);
        ReportPenButtonInput(stylusInput);
        if (_penButtonEventGate.IsRecentExternalSourceEdge(
                PenButtonPhase.Down,
                stylusInput.Timestamp))
        {
            // WinTab 通道刚执行过同一物理按下：本通道只保留识别上报，跳过重复派发。
            return;
        }

        _penButtonEventGate.ObserveSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Down,
            stylusInput.Timestamp);
        if (HandlePenGestureInput(stylusInput))
        {
            e.Handled = true;
            return;
        }

        var actionId = ResolvePenButtonActionId(buttonKey, buttonName, deviceId);

        // Some tablet drivers expose the normal pen tip as a StylusButton
        // (for example, "Tip Switch"). It is not a configurable side button;
        // allowing it into the mapping path turns every normal stroke into a
        // selection/gesture action.
        // 只有确定的“笔尖开关”才跳过派发；Tip Button 2 / Tip Switch 2 这类
        // 带序号名是侧键，必须照常派发，否则侧键配置永远不生效。
        if (PenButtonMapping.IsDefiniteTipButton(buttonName) &&
            _editorViewModel?.IsPenButtonCustomized(buttonKey, deviceId, rawName: buttonName) != true)
        {
            return;
        }

        var callbacks = CreateStylusPenButtonCallbacks(buttonKey, buttonName, e);
        var result = DispatchPenButton(
            buttonKey,
            buttonName,
            actionId,
            deviceId,
            e.OriginalSource as DependencyObject,
            e.StylusDevice,
            isPromotedMouseEvent: false,
            callbacks,
            PenButtonPhase.Down);
        _penButtonActions.Begin(deviceId, buttonKey, result);

        if (result.Status == PenButtonDispatchStatus.IgnoredUnbound)
        {
            return;
        }

        if (result.IsExecuted ||
            result.Status is PenButtonDispatchStatus.IgnoredDisabled
                or PenButtonDispatchStatus.InvalidAction)
        {
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusButtonUp(object sender, StylusButtonEventArgs e)
    {
        var rawName = e.StylusButton?.Name;
        var buttonKey = PenButtonMapping.BuildStylusButtonKey(e.StylusButton?.Guid, rawName);
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice);
        if (SkipUnmappedTip(buttonKey, rawName, deviceId)) return;
        var stylusInput = PenButtonInputService.CreateStylusButtonEvent(
            buttonKey,
            rawName,
            PenButtonPhase.Up,
            deviceId);
        _penButtonEventGate.ObserveStylus(stylusInput);
        ReportPenButtonInput(stylusInput);
        if (_penButtonEventGate.IsRecentExternalSourceEdge(
                PenButtonPhase.Up,
                stylusInput.Timestamp))
        {
            return;
        }

        _penButtonEventGate.ObserveSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Up,
            stylusInput.Timestamp);
        HandlePenGestureInput(stylusInput);

        var releaseResult = DispatchPenButton(
            buttonKey,
            rawName,
            _penButtonActions.ResolveForRelease(
                deviceId,
                buttonKey,
                () => ResolvePenButtonActionId(buttonKey, rawName, deviceId)),
            deviceId,
            e.OriginalSource as DependencyObject,
            e.StylusDevice,
            isPromotedMouseEvent: false,
            CreateStylusPenButtonCallbacks(buttonKey, rawName, e),
            PenButtonPhase.Up);
        _penButtonActions.End(deviceId, buttonKey);
        if (releaseResult.IsExecuted)
        {
            e.Handled = true;
            return;
        }

        if (_stylusButtonRightClickGuid is Guid rightClickGuid &&
            e.StylusButton?.Guid == rightClickGuid &&
            (_stylusButtonRightClickDevice is null || ReferenceEquals(_stylusButtonRightClickDevice, e.StylusDevice)))
        {
            _stylusButtonRightClickGuid = null;
            _stylusButtonRightClickDevice = null;
            EndRightButtonEraser();
            e.Handled = true;
            return;
        }

        if (_isPenButtonSelectionGesture &&
            (_penSelectionStylusButtonGuid is Guid buttonGuid
                ? e.StylusButton?.Guid == buttonGuid
                : IsSelectionGestureButton(e)) &&
            (_activeStylusDevice is null || ReferenceEquals(_activeStylusDevice, e.StylusDevice)))
        {
            _isPenButtonSelectionGesture = false;
            _penSelectionButtonIsDown = false;
            _penSelectionButtonDevice = null;
            _penSelectionStylusButtonGuid = null;
            EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            e.Handled = true;
            return;
        }

        if (_penSelectionButtonIsDown &&
            (_penSelectionStylusButtonGuid is null || e.StylusButton?.Guid == _penSelectionStylusButtonGuid) &&
            (_penSelectionButtonDevice is null || ReferenceEquals(_penSelectionButtonDevice, e.StylusDevice)))
        {
            _penSelectionButtonIsDown = false;
            _penSelectionButtonDevice = null;
            _penSelectionStylusButtonGuid = null;
            if (_isPenButtonSelectionGesture)
            {
                _isPenButtonSelectionGesture = false;
                EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            }
            e.Handled = true;
            return;
        }

        if (_stylusButtonRestoreTool is null ||
            (_stylusButtonDevice is not null && !ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            return;
        }

        // Match release to the exact side button that started the gesture.
        // Some tablet drivers also report the pen tip as a stylus button, so a
        // tip button-up must not end a still-held barrel-button gesture.
        var releasedButtonKey = PenButtonMapping.BuildStylusButtonKey(
            e.StylusButton?.Guid,
            e.StylusButton?.Name);
        if (_stylusButtonKey is null ||
            !string.Equals(_stylusButtonKey, releasedButtonKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _stylusButtonIsDown = false;
        if (_stylusTemporaryTool == EditorToolKind.Eraser)
        {
            EndStylusButtonEraser();
        }
        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
        }
        else
        {
            RestoreStylusButtonTool();
        }

        e.Handled = true;
    }

    private bool SkipUnmappedTip(string key, string? name, string deviceId)
        => !IsPenSettingsOpen() && PenButtonMapping.IsDefiniteTipButton(name) &&
           !_penButtonActions.IsActive(deviceId, key) &&
           _editorViewModel?.IsPenButtonCustomized(key, deviceId, rawName: name) != true;

    private void ReportPenButtonInput(PenButtonInputEvent inputEvent, string? source = null)
    {
        source ??= inputEvent.IsPromotedMouseEvent ? "promoted" : PenButtonEventGate.SourceStylus;
        if (inputEvent.Phase == PenButtonPhase.Down && !PenButtonMapping.IsDefiniteTipButton(inputEvent.RawName))
        {
            var name = inputEvent.RawName ?? inputEvent.ButtonId;
            PenSessionTrace.Current?.Button(source, inputEvent);
            if (IsPenSettingsOpen()) PenSettingsPanel.ObserveButton($"{source} · {name}");
        }
        if (IsPenSettingsOpen())
        {
            // 设置面板打开期间逐条记录识别到的按键（含被去重的），
            // 硬件上报差异（名称/通道）可据此定位。
            DebugLog.Write(
                $"[PenButton] detected deviceId={inputEvent.DeviceId}, buttonId={inputEvent.ButtonId}, " +
                $"name={inputEvent.RawName ?? "<null>"}, phase={inputEvent.Phase}, promoted={inputEvent.IsPromotedMouseEvent}");
            _editorViewModel?.PenSettings.RecordRawInput(
                $"笔按键：{source} · {inputEvent.RawName ?? inputEvent.ButtonId} {inputEvent.Phase}");
        }

        _editorViewModel?.PenSettings.Observe(inputEvent);
    }

    /// <summary>
    /// 查询笔按键当前生效的软件内动作；没有自定义绑定时使用与历史行为一致的默认动作。
    /// </summary>
    private string ResolvePenButtonActionId(string key, string? rawName, string? deviceId = null)
        => _editorViewModel?.PenSettings.ResolveActionId(key, rawName, deviceId)
           ?? PenButtonMapping.ResolveDefaultActionId(key, rawName);

    private static EditorToolKind? ResolvePenButtonTemporaryTool(string actionId)
        => PenButtonActionRegistry.GetTemporaryTool(actionId);

    private PenButtonDispatchResult RecordPenButtonDispatch(
        string key,
        string? rawName,
        string? deviceId,
        PenButtonPhase phase,
        PenButtonDispatchResult result)
    {
        // Most pens also report an ordinary tip release as a button. No action
        // was pressed. Don't invalidate the hidden settings panel or open a log file.
        if (result.Status == PenButtonDispatchStatus.IgnoredRelease &&
            result.ActionId == PenButtonActionIds.None && PenButtonMapping.IsDefiniteTipButton(rawName))
            return result;
        _editorViewModel?.PenSettings.RecordExecution(key, result, rawName);
        DebugLog.Write(
            $"[PenButton] deviceId={deviceId ?? PenButtonBindingIdentity.AnyDevice}, buttonId={key}, rawName={rawName ?? "<null>"}, phase={phase}, actionId={result.ActionId}, status={result.Status}, message={result.Message}");
        return result;
    }

    private bool CanResolvePenCanvasSource(DependencyObject? eventSource, StylusDevice? stylusDevice)
        => IsWorkspaceCanvasInputSource(eventSource) ||
           IsWorkspaceCanvasInputSource(stylusDevice?.DirectlyOver as DependencyObject) ||
           IsWorkspaceCanvasInputSource(_activeStylusDevice?.DirectlyOver as DependencyObject) ||
           IsWorkspaceCanvasInputSource(Mouse.DirectlyOver as DependencyObject);

    private bool IsPenCommentSource(DependencyObject? eventSource)
        => IsCommentAnnotationHit(eventSource) ||
           IsCommentAnnotationHit(Mouse.DirectlyOver as DependencyObject);

    private bool IsPenSettingsOpen()
        => _editorViewModel?.IsPenSettingsOpen == true;

    private bool IsPenEditorContext()
        => _editorViewModel is not null;

    private bool HasPenDocument()
        => _editorViewModel is { HasDocument: true };

    private bool TryBeginStylusTemporaryToolAction(
        string key,
        string? buttonName,
        EditorToolKind temporaryTool,
        StylusButtonEventArgs e)
        => TryBeginStylusTemporaryToolAction(
            key,
            buttonName,
            temporaryTool,
            e.OriginalSource as DependencyObject,
            e.GetPosition(WorkspaceHost),
            e.StylusButton?.Guid,
            e.StylusDevice);

    /// <summary>
    /// 启动按住式临时工具。事件参数被拆成显式入参，WinTab 通道（无 StylusButtonEventArgs）
    /// 与 WPF StylusButton 通道共用同一条状态机。
    /// </summary>
    private bool TryBeginStylusTemporaryToolAction(
        string key,
        string? buttonName,
        EditorToolKind temporaryTool,
        DependencyObject? source,
        Point workspacePoint,
        Guid? buttonGuid,
        StylusDevice? stylusDevice)
    {
        var editor = _editorViewModel;
        if (editor is not { HasDocument: true } ||
            !CanResolvePenCanvasSource(source, stylusDevice) ||
            _activeMouseGesture != MouseGestureKind.None ||
            _stylusButtonRestoreTool is not null)
        {
            return false;
        }

        FinalizeActiveInkGesture(discardInFlightInk: temporaryTool == EditorToolKind.Eraser);

        _stylusButtonRestoreTool = editor.SelectedTool;
        _stylusButtonDevice = stylusDevice;
        _stylusButtonGuid = buttonGuid;
        _stylusButtonKey = key;
        _stylusButtonIsDown = true;
        _stylusTemporaryTool = temporaryTool;
        _restoreStylusToolAfterTipUp = false;

        switch (temporaryTool)
        {
            case EditorToolKind.Eraser:
                editor.BeginTemporaryEraser();
                break;
            case EditorToolKind.Select:
                editor.BeginTemporarySelection();
                break;
            default:
                editor.BeginTemporaryLasso();
                break;
        }

        FocusActiveWorkspace();
        if (_stylusTipIsDown && temporaryTool == EditorToolKind.Eraser)
        {
            BeginStylusButtonEraser(source, workspacePoint);
        }

        _ = buttonName;
        return true;
    }

    private bool TryBeginStylusSelectionGestureAction(bool isTipDown, StylusButtonEventArgs e)
        => TryBeginStylusSelectionGestureAction(
            isTipDown,
            e.OriginalSource as DependencyObject,
            e.GetPosition(WorkspaceHost),
            e.StylusButton?.Guid,
            e.StylusDevice);

    private bool TryBeginStylusSelectionGestureAction(
        bool isTipDown,
        DependencyObject? source,
        Point workspacePoint,
        Guid? buttonGuid,
        StylusDevice? stylusDevice)
    {
        if (_editorViewModel is not { HasDocument: true } ||
            !CanResolvePenCanvasSource(source, stylusDevice) ||
            IsPenCommentSource(source) ||
            _activeMouseGesture != MouseGestureKind.None)
        {
            return false;
        }

        FinalizeActiveInkGesture();

        _penSelectionButtonIsDown = true;
        _penSelectionButtonDevice = stylusDevice;
        _penSelectionStylusButtonGuid = buttonGuid;
        // 同上：侧键在书写中途按下时不劫持当前笔迹；手势只在“侧键已按住时笔尖落下”
        // 的那一刻启动，由 WorkspaceHost_PreviewStylusDown 完成。
        _ = isTipDown;
        _ = source;
        _ = workspacePoint;
        return true;
    }

    private bool TryEndStylusTemporaryToolAction(
        string key,
        string? buttonName,
        EditorToolKind temporaryTool,
        StylusButtonEventArgs e)
        => TryEndStylusTemporaryToolAction(key, buttonName, temporaryTool, e.StylusDevice);

    private bool TryEndStylusTemporaryToolAction(
        string key,
        string? buttonName,
        EditorToolKind temporaryTool,
        StylusDevice? stylusDevice)
    {
        // 调用方的 key 均由 BuildStylusButtonKey(同一按键) 构造，
        // 原先对 e.StylusButton 的二次比对与 key 比对等价，收敛为单次比较。
        if (_stylusButtonRestoreTool is null ||
            !_stylusButtonIsDown ||
            !string.Equals(_stylusButtonKey, key, StringComparison.OrdinalIgnoreCase) ||
            (_stylusButtonDevice is not null && !ReferenceEquals(_stylusButtonDevice, stylusDevice)))
        {
            return false;
        }

        _ = buttonName;
        _stylusButtonIsDown = false;
        if (temporaryTool == EditorToolKind.Eraser)
        {
            EndStylusButtonEraser();
        }

        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
        }
        else
        {
            RestoreStylusButtonTool();
        }

        return true;
    }

    private bool TryEndStylusSelectionGestureAction(StylusButtonEventArgs e)
        => TryEndStylusSelectionGestureAction(
            e.StylusDevice,
            e.StylusButton?.Guid,
            e.GetPosition(WorkspaceHost));

    private bool TryEndStylusSelectionGestureAction(
        StylusDevice? stylusDevice,
        Guid? buttonGuid,
        Point workspacePoint)
    {
        if (!_penSelectionButtonIsDown ||
            (_penSelectionButtonDevice is not null && !ReferenceEquals(_penSelectionButtonDevice, stylusDevice)) ||
            (_penSelectionStylusButtonGuid is Guid heldGuid && buttonGuid != heldGuid))
        {
            return false;
        }

        _isPenButtonSelectionGesture = false;
        _penSelectionButtonIsDown = false;
        _penSelectionButtonDevice = null;
        _penSelectionStylusButtonGuid = null;
        EndMiddleButtonLasso(workspacePoint);
        return true;
    }

    private bool TryEndMouseTemporaryToolAction(MouseButtonEventArgs e, EditorToolKind temporaryTool)
    {
        if (temporaryTool == EditorToolKind.Eraser)
        {
            if (_activeMouseGesture != MouseGestureKind.RightErase)
            {
                return false;
            }

            EndRightButtonEraser();
            return true;
        }

        if (_mousePenTemporaryTool != temporaryTool ||
            _mousePenTemporaryButton != e.ChangedButton)
        {
            return false;
        }

        _mousePenTemporaryTool = null;
        _mousePenTemporaryButton = null;
        if (temporaryTool == EditorToolKind.Select)
        {
            _editorViewModel?.EndTemporarySelection();
        }
        else
        {
            _editorViewModel?.EndTemporaryLasso();
        }

        return true;
    }

    private bool TryEndMouseSelectionGestureAction(MouseButtonEventArgs e)
    {
        if (!_penSelectionButtonIsDown && !_isPenButtonSelectionGesture)
        {
            return false;
        }

        _isPenButtonSelectionGesture = false;
        _penSelectionButtonIsDown = false;
        _penSelectionButtonDevice = null;
        _penSelectionStylusButtonGuid = null;
        EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
        return true;
    }

    private bool TryOpenPenButtonContextMenu(DependencyObject? source, Point position, bool useNativeMouseEvent)
    {
        if (useNativeMouseEvent)
        {
            // 虚拟鼠标右键/中键由 WPF 原生右键路径打开菜单；这里只确认动作已派发。
            return true;
        }

        DependencyObject? current = source;
        ContextMenu? menu = null;
        while (current is not null)
        {
            menu = current.GetValue(ContextMenu.ContextMenuProperty) as ContextMenu;
            if (menu is not null)
            {
                break;
            }

            current = InputTree.GetParent(current);
        }

        menu ??= SelectionContextMenu;
        menu.PlacementTarget = source as UIElement ?? WorkspaceHost;
        menu.Placement = PlacementMode.MousePoint;
        menu.HorizontalOffset = position.X;
        menu.VerticalOffset = position.Y;
        menu.IsOpen = true;
        return menu.IsOpen;
    }

    /// <summary>
    /// WinTab（驱动原生通道）侧键事件：与 StylusButton 走同一条解析/分发链。
    /// 跨源去重保证同一物理按键只由其中一个通道执行一次。
    /// </summary>
    private void WinTabButtonMonitor_ButtonChanged(WinTabButtonInput input)
        => DispatchDriverChannelButton(
            input,
            PenButtonEventGate.SourceWinTab,
            "WinTab",
            PenButtonEventGate.SourceStylus,
            PenButtonEventGate.SourcePointer,
            PenButtonEventGate.SourceRaw);

    private void PointerButtonMonitor_ButtonChanged(WinTabButtonInput input)
        => DispatchDriverChannelButton(
            input,
            PenButtonEventGate.SourcePointer,
            "Pointer",
            PenButtonEventGate.SourceStylus,
            PenButtonEventGate.SourceWinTab,
            PenButtonEventGate.SourceRaw);

    private void RawPenButtonMonitor_ButtonChanged(WinTabButtonInput input)
        => DispatchDriverChannelButton(
            input,
            PenButtonEventGate.SourceRaw,
            "RawHID",
            PenButtonEventGate.SourceStylus,
            PenButtonEventGate.SourceWinTab,
            PenButtonEventGate.SourcePointer);

    /// <summary>
    /// 驱动原生通道（WinTab / WM_POINTER / Raw HID）的按键事件统一入口：
    /// 与其它通道跨源去重后，走同一条解析/分发链。
    /// </summary>
    private void DispatchDriverChannelButton(
        WinTabButtonInput input,
        string ownSource,
        string logTag,
        params string[] otherSources)
    {
        // Raw Input may arrive while a different window is active. Only unwind
        // an action this editor actually started when focus is elsewhere.
        if ((!IsVisible || Window.GetWindow(this)?.IsActive != true) &&
            (input.Phase != PenButtonPhase.Up || !_penButtonActions.IsActive(input.DeviceId, input.Key)))
            return;
        var stylusInput = PenButtonInputService.CreateStylusButtonEvent(
            input.Key,
            input.RawName,
            input.Phase,
            input.DeviceId);
        // 识别上报先于跨源去重：设置面板必须看到每一次真实按键，
        // 即使本次执行因“另一通道已派发”被去重吞掉。否则侧键永远识别不到、无法绑定。
        ReportPenButtonInput(stylusInput, ownSource);

        foreach (var otherSource in otherSources)
        {
            if (_penButtonEventGate.IsRecentSourceEdge(otherSource, input.Phase, input.Timestamp))
            {
                DebugLog.Write(
                    $"[{logTag}] duplicate suppressed: key={input.Key}, phase={input.Phase}, reason=another channel already dispatched");
                return;
            }
        }

        _penButtonEventGate.ObserveSourceEdge(ownSource, input.Phase, input.Timestamp);
        if (input.Phase == PenButtonPhase.Down)
        {
            // 驱动通道没有 WPF StylusDevice 时，用当前指针位置兜底锚点；
            // 否则轻捏打开设置会退回工具栏默认位置。
            var pointerInHost = WinTabEventPoint();
            if (WorkspaceHost.IsVisible)
            {
                _lastPenHoverScreenPoint = WorkspaceHost.PointToScreen(pointerInHost);
            }
        }

        // 只有按下沿可以截断动作：抬起沿必须继续走释放清理，
        // 否则临时工具/动作会话会残留。
        var gestureHandled = HandlePenGestureInput(stylusInput);
        if (gestureHandled && input.Phase == PenButtonPhase.Down)
        {
            return;
        }

        var actionId = input.Phase == PenButtonPhase.Up
            ? _penButtonActions.ResolveForRelease(
                input.DeviceId,
                input.Key,
                () => ResolvePenButtonActionId(input.Key, input.RawName, input.DeviceId))
            : ResolvePenButtonActionId(input.Key, input.RawName, input.DeviceId);
        var result = DispatchPenButton(
            input.Key,
            input.RawName,
            actionId,
            input.DeviceId,
            WinTabEventSource(),
            _activeStylusDevice ?? Stylus.CurrentStylusDevice,
            isPromotedMouseEvent: false,
            CreateWinTabPenButtonCallbacks(input.Key, input.RawName),
            input.Phase);
        if (input.Phase == PenButtonPhase.Down)
        {
            _penButtonActions.Begin(input.DeviceId, input.Key, result);
        }
        else
        {
            _penButtonActions.End(input.DeviceId, input.Key);
        }
    }

    private DependencyObject? WinTabEventSource()
        => Stylus.CurrentStylusDevice?.DirectlyOver as DependencyObject
           ?? Mouse.DirectlyOver as DependencyObject;

    private Point WinTabEventPoint()
        => Stylus.CurrentStylusDevice?.GetPosition(WorkspaceHost)
           ?? Mouse.GetPosition(WorkspaceHost);

    private PenButtonActionCallbacks CreateWinTabPenButtonCallbacks(string key, string? rawName)
    {
        var source = WinTabEventSource();
        var point = WinTabEventPoint();
        var device = _activeStylusDevice ?? Stylus.CurrentStylusDevice;
        return new()
        {
            Undo = () => ExecuteEditorUndoRedo(undo: true),
            Redo = () => ExecuteEditorUndoRedo(undo: false),
            OpenToolSettings = () => RunPenGesture(PenGestureKind.Squeeze, "button", "笔按钮绑定"),
            ToggleEraser = () => RunPenGesture(PenGestureKind.DoubleTap, "button", "笔按钮绑定"),
            BeginTemporaryTool = tool =>
                TryBeginStylusTemporaryToolAction(key, rawName, tool, source, point, buttonGuid: null, device),
            EndTemporaryTool = tool =>
                TryEndStylusTemporaryToolAction(key, rawName, tool, device),
            BeginSelectionGesture = tipDown =>
                TryBeginStylusSelectionGestureAction(tipDown, source, point, buttonGuid: null, device),
            EndSelectionGesture = () => TryEndStylusSelectionGestureAction(device, buttonGuid: null, point),
            OpenRightClick = useNative => TryOpenPenButtonContextMenu(source, point, useNative),
            OnError = exception =>
                DebugLog.WriteException($"WinTab pen button execution failed: key={key}", exception),
        };
    }

    private PenButtonActionCallbacks CreateStylusPenButtonCallbacks(
        string key,
        string? buttonName,
        StylusButtonEventArgs e)
        => new()
        {
            Undo = () => ExecuteEditorUndoRedo(undo: true),
            Redo = () => ExecuteEditorUndoRedo(undo: false),
            OpenToolSettings = () => RunPenGesture(PenGestureKind.Squeeze, "button", "笔按钮绑定"),
            ToggleEraser = () => RunPenGesture(PenGestureKind.DoubleTap, "button", "笔按钮绑定"),
            BeginTemporaryTool = tool =>
                TryBeginStylusTemporaryToolAction(key, buttonName, tool, e),
            EndTemporaryTool = tool =>
                TryEndStylusTemporaryToolAction(key, buttonName, tool, e),
            BeginSelectionGesture = tipDown =>
                TryBeginStylusSelectionGestureAction(tipDown, e),
            EndSelectionGesture = () => TryEndStylusSelectionGestureAction(e),
            OpenRightClick = useNative =>
                TryOpenPenButtonContextMenu(
                    e.OriginalSource as DependencyObject,
                    e.GetPosition(WorkspaceHost),
                    useNative),
            OnError = exception =>
                DebugLog.WriteException($"Pen button execution failed: key={key}", exception),
        };

    /// <summary>
    /// 输入仲裁：冲突手势（临时橡皮擦/选择/套索、右键擦除、中键套索、撤销重做）启动前，
    /// 先让正在进行的“停顿成形”会话收尾；手写层随后抑制该笔剩余数据包直到抬笔。
    /// 这样同一支笔不会同时属于成形会话和另一个工具，从结构上避免成形后 Pen 变成 Select/Lasso。
    /// discardInFlightInk=true 用于擦除类冲突工具：擦除意图明确，进行中的笔迹直接丢弃，
    /// 不做“安全提交”，否则表现为“擦除的同时又写了一笔”。
    /// </summary>
    private void FinalizeActiveInkGesture(bool discardInFlightInk = false)
    {
        if (_editorViewModel is null)
        {
            return;
        }

        try
        {
            if (_editorViewModel.IsWhiteboardDocument)
            {
                WhiteboardWorkspace.FinalizeActiveInkGesture(discardInFlightInk);
            }
            else
            {
                // 单页 PDF 与连续页共用 PdfWorkspace 的活动手写层解析。
                Workspace.FinalizeActiveInkGesture(discardInFlightInk);
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Active ink finalization failed during input arbitration", exception);
        }
    }

    private bool ExecuteEditorUndoRedo(bool undo)
    {
        if (_editorViewModel is not { HasDocument: true } editor ||
            _activeMouseGesture != MouseGestureKind.None)
        {
            return false;
        }

        FinalizeActiveInkGesture();

        if (undo)
        {
            editor.Undo();
        }
        else
        {
            editor.Redo();
        }

        return true;
    }

    private PenButtonActionRequest CreatePenButtonRequest(
        string key,
        string? rawName,
        string actionId,
        string? deviceId,
        DependencyObject? eventSource,
        StylusDevice? stylusDevice,
        bool isPromotedMouseEvent,
        bool explicitlyDisabled,
        PenButtonPhase phase)
        => new(
            key,
            rawName,
            PenButtonActionRegistry.GetLegacyAction(actionId),
            IsPenEditorContext(),
            HasPenDocument(),
            CanResolvePenCanvasSource(eventSource, stylusDevice),
            IsPenCommentSource(eventSource),
            _activeMouseGesture == MouseGestureKind.None,
            _stylusTipIsDown,
            explicitlyDisabled,
            IsPenSettingsOpen(),
            isPromotedMouseEvent,
            actionId,
            deviceId,
            phase);

    private PenButtonDispatchResult DispatchPenButton(
        string key,
        string? rawName,
        string actionId,
        string? deviceId,
        DependencyObject? eventSource,
        StylusDevice? stylusDevice,
        bool isPromotedMouseEvent,
        PenButtonActionCallbacks callbacks,
        PenButtonPhase phase = PenButtonPhase.Down)
    {
        if (phase == PenButtonPhase.Down && _penButtonActions.IsActive(deviceId, key) &&
            actionId is PenButtonActionIds.ToggleEraser or PenButtonActionIds.OpenToolSettings)
            phase = PenButtonPhase.Repeat;
        var explicitlyDisabled = _editorViewModel?.IsPenButtonExplicitlyDisabled(key, deviceId, rawName: rawName) == true;
        var request = CreatePenButtonRequest(
            key,
            rawName,
            actionId,
            deviceId,
            eventSource,
            stylusDevice,
            isPromotedMouseEvent,
            explicitlyDisabled,
            phase);
        return RecordPenButtonDispatch(
            key,
            rawName,
            deviceId,
            phase,
            PenButtonActionDispatcher.Dispatch(request, callbacks));
    }

    private bool IsSelectionGestureButton(StylusButtonEventArgs e)
        => string.Equals(
               ResolvePenButtonActionId(
                   PenButtonMapping.BuildStylusButtonKey(e.StylusButton?.Guid, e.StylusButton?.Name),
                   e.StylusButton?.Name),
               PenButtonActionIds.SelectionGesture,
               StringComparison.OrdinalIgnoreCase);

    private void UpdatePenHoverAnchor(StylusDevice? device)
    {
        if (device is not { InRange: true, TabletDevice.Type: TabletDeviceType.Stylus }) return;
        RememberPenPosition(device.GetPosition(WorkspaceHost));
    }

    internal void RememberPenPosition(Point point)
    {
        if (!WorkspaceHost.IsVisible || !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
            !new Rect(WorkspaceHost.RenderSize).Contains(point)) return;
        _lastPenHoverScreenPoint = WorkspaceHost.PointToScreen(point);
    }

    private void TogglePenDoubleTapEraser()
    {
        if (_editorViewModel is not { HasDocument: true } editor || IsPenSettingsOpen())
        {
            return;
        }

        FinalizeActiveInkGesture();
        editor.ToggleTipEraser();
    }

    private bool OpenSettingsAtPenPosition(bool useHover = true)
    {
        if (_editorViewModel is not { HasDocument: true } editor || IsPenSettingsOpen())
        {
            return false;
        }

        // 使用此刻的悬停位置；驱动通道没有 StylusButton 事件时也尽量取实时笔位。
        if (useHover && Stylus.CurrentStylusDevice is { InRange: true } livePen)
        {
            UpdatePenHoverAnchor(livePen);
        }

        // A remote pen may send contact only. When there is no prior sample
        // either, use the cursor only if it is over this canvas.
        if (_lastPenHoverScreenPoint is null && useHover)
            RememberPenPosition(Mouse.GetPosition(WorkspaceHost));
        editor.OpenTipToolSettings(_lastPenHoverScreenPoint);
        return editor.IsSettingsOpen;
    }

    internal bool ProcessPenFunctionKey(int message, int virtualKey, long flags, ModifierKeys modifiers, int? messageTime = null)
    {
        if (message is not (0x100 or 0x101 or 0x104 or 0x105) || virtualKey is not (0x78 or 0x79 or 0x7c or 0x7d))
            return false;
        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        bool down = message is 0x100 or 0x104;
        bool repeat = down && (flags & (1L << 30)) != 0;
        var trace = PenSessionTrace.Current;
        trace?.NativeFunctionKey(key, down, repeat, modifiers, messageTime);
        if (!down) return false;
        if (IsTextEditingFocus() ||
            _editorViewModel is not { HasDocument:true, IsPdfEditing:false, IsPenSettingsOpen:false } editor)
        {
            if (!repeat) trace?.KeySkipped("编辑文字、无文档或正在设置按键");
            return false;
        }
        var kind = editor.PenSettings.ResolveGesture(key, modifiers);
        if (kind == PenGestureKind.None)
        {
            if (!repeat) trace?.KeySkipped("当前按键组合未绑定");
            return false;
        }
        return RunPenGesture(kind, "keyboard", $"Windows {new PenGestureShortcut(key, modifiers)}", repeat);
    }

    // Return true to stop editor commands, leaving standard control navigation
    // available when a settings panel is open. A successful action consumes the tunnel.
    internal bool TryHandlePenShortcutFromHost(KeyEventArgs e, bool fromWindow = false)
    {
        if (_editorViewModel is not { } editor) return false;
        if (editor.IsPenSettingsOpen)
        {
            if (editor.PenSettings.IsCapturingShortcut)
            {
                PenSettingsPanel.CaptureKey(e);
            }
            else if (e.Key == Key.Escape)
            {
                editor.ClosePenSettings();
                e.Handled = true;
            }
            else if (!e.IsRepeat && PenGestureShortcut.TryCreate(PenGestureShortcut.MainKey(e), Keyboard.Modifiers, out var observed))
            {
                editor.PenSettings.RecordRawInput($"键盘：{observed}");
            }
            return true;
        }

        if (!editor.HasDocument || IsTextEditingFocus() || e.OriginalSource is TextBoxBase or PasswordBox ||
            editor.IsCommentEditorOpen || editor.IsPageOperationInProgress || editor.IsVersionBusy) return false;

        var key = PenGestureShortcut.MainKey(e);
        var modifiers = Keyboard.Modifiers;
        var kind = editor.PenSettings.ResolveGesture(key, modifiers);
        if (kind == PenGestureKind.None)
        {
            if (!e.IsRepeat && fromWindow)
                PenSessionTrace.Current?.UnknownKey(key, modifiers);
            return false;
        }
        e.Handled = true;
        RunPenGesture(kind, "keyboard", new PenGestureShortcut(key, modifiers).ToString(), e.IsRepeat);
        return true;
    }

    private bool RunPenGesture(PenGestureKind kind, string source, string description, bool repeat = false)
    {
        var trace = PenSessionTrace.Current;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_editorViewModel is not { HasDocument: true } editor || editor.IsPenSettingsOpen ||
            editor.IsPageOperationInProgress || editor.IsVersionBusy || editor.IsCommentEditorOpen ||
            Proof.IsVisible || Comparison.IsVisible || Versions.IsVisible)
        {
            trace?.KeySkipped("当前编辑器正在执行其他操作");
            return false;
        }
        if (!_gestureGate.Accept(kind, source, started, repeat))
        {
            if (!repeat) trace?.KeySkipped("同一动作从两个通道重复到达");
            return true;
        }
        var closingTip = kind == PenGestureKind.Squeeze && editor.IsSettingsOpen && editor.IsTipToolSettings;
        switch (kind)
        {
            case PenGestureKind.DoubleTap:
                TogglePenDoubleTapEraser();
                break;
            case PenGestureKind.Squeeze:
                if (closingTip) editor.CloseSettings();
                else if (!OpenSettingsAtPenPosition()) return false;
                break;
            default:
                return false;
        }
        var executed = kind == PenGestureKind.DoubleTap
            ? $"双击 · {description} → {editor.ActiveToolSettings?.QuickTitle}"
            : closingTip ? $"轻捏 · {description} → 收起笔尖设置"
                         : $"轻捏 · {description} → {editor.ActiveToolSettings?.QuickTitle}设置";
        editor.PenSettings.RecordRawInput(executed);
        var effect = kind == PenGestureKind.DoubleTap ? editor.ActiveToolSettings?.QuickTitle :
            closingTip ? "收起笔尖设置" : "打开笔尖设置";
        trace?.Gesture(kind, source, description, started, effect);
        if (trace is not null) PenTraceHint.Text = $"{trace.GestureCounts} · {effect}";
        return true;
    }

    private void WorkspaceHost_PreviewMouseLeftButtonDownForPenGesture(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2)
        {
            return;
        }

        if (!IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        // A mouse can double-click while a pen is nearby. Proximity alone isn't evidence.
        if (e.StylusDevice is not { InRange: true, InAir: true, TabletDevice.Type: TabletDeviceType.Stylus })
        {
            return;
        }

        _lastPenHoverScreenPoint = WorkspaceHost.PointToScreen(e.GetPosition(WorkspaceHost));
        e.Handled = RunPenGesture(PenGestureKind.DoubleTap, "promoted", "笔提升双击");
    }

    private bool HandlePenMouseButtonGesture(MouseButtonEventArgs e, PenButtonPhase phase)
    {
        if (e.ChangedButton is not (MouseButton.Right or MouseButton.Middle))
        {
            return false;
        }

        var stylusDevice = e.StylusDevice ?? _activeStylusDevice ?? Stylus.CurrentStylusDevice;
        if (e.StylusDevice is null && stylusDevice is not { InRange: true })
        {
            return false;
        }

        var key = e.ChangedButton == MouseButton.Right
            ? PenButtonMapping.RightClickKey
            : PenButtonMapping.MiddleClickKey;
        var heldButtonName = PenButtonInputService.GetHeldSideButtonName(stylusDevice);
        if (e.StylusDevice is null && heldButtonName is null) return false;
        var gestureInput = PenButtonInputService.CreatePromotedMouseEvent(
            key,
            phase,
            PenButtonInputService.GetDeviceId(stylusDevice),
            heldButtonName);
        _lastPenHoverScreenPoint = WorkspaceHost.PointToScreen(e.GetPosition(WorkspaceHost));
        var handled = HandlePenGestureInput(gestureInput);
        return handled && phase == PenButtonPhase.Down;
    }

    private bool HandlePenGestureInput(PenButtonInputEvent input)
    {
        // 笔尖/笔尾事件每次落笔都会出现；若参与双击识别，快速连写两笔会被误判。
        var canonicalButton = PenButtonMapping.GetCanonicalButtonId(input.ButtonId, input.RawName);
        if (string.Equals(canonicalButton, PenButtonMapping.CanonicalTipId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(canonicalButton, PenButtonMapping.CanonicalEraserId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 只有真实侧键槽位，或明确命名为 squeeze/pinch/doubletap 的远程手势按钮才参与识别。
        // 匿名 GUID 按钮继续走原有绑定逻辑，不能被猜成双击。
        if (IsPenSettingsOpen() || _editorViewModel?.IsPenButtonCustomized(
            input.ButtonId, input.DeviceId, rawName: input.RawName) == true) return false;
        var isGestureNamedButton = PenGestureRecognizer.NamedGesture(input) != PenGestureKind.None;
        var isSideButton = string.Equals(canonicalButton, PenButtonMapping.CanonicalSide1Id, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(canonicalButton, PenButtonMapping.CanonicalSide2Id, StringComparison.OrdinalIgnoreCase);
        // 只允许带实际笔来源的鼠标提升事件，普通鼠标双击不切换工具。
        var isPromotedPenButton = input.IsPromotedMouseEvent &&
                                  PenButtonMapping.IsVirtualMouseKey(input.ButtonId);
        if (!isGestureNamedButton && !isSideButton && !isPromotedPenButton)
        {
            return false;
        }

        if (_stylusTipIsDown)
        {
            UpdatePenHoverAnchor(_activeStylusDevice);
        }

        var position = _lastPenHoverScreenPoint ?? new Point();
        var result = _penGestureRecognizer.Observe(input, position.X, position.Y);
        if (result.Kind == PenGestureKind.None)
            return isGestureNamedButton && input.Phase == PenButtonPhase.Down;
        return RunPenGesture(result.Kind, input.IsPromotedMouseEvent ? "promoted" : "button",
            isGestureNamedButton ? "具名笔手势" : "笔侧键双按");
    }

    private void WorkspaceHost_PreviewStylusDown(object sender, StylusDownEventArgs e)
    {
        _spaceTapPending = false;
        UpdatePenHoverAnchor(e.StylusDevice);
        if (!IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        _activeStylusDevice = e.StylusDevice;
        _stylusTipIsDown = true;

        // 侧键手势必须以“此刻确实按着侧键”为准。锁存标志可能因释放事件丢失而残留，
        // 若照旧处理，普通落笔会被劫持成套索手势——表现为“工具栏显示笔、实际在用套索”。
        var heldSideButtonName = PenButtonInputService.GetHeldSideButtonName(e.StylusDevice);
        if (_penSelectionButtonIsDown && string.IsNullOrEmpty(heldSideButtonName))
        {
            _penSelectionButtonIsDown = false;
            _penSelectionButtonDevice = null;
            _penSelectionStylusButtonGuid = null;
            if (_isPenButtonSelectionGesture)
            {
                _isPenButtonSelectionGesture = false;
                EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            }

            DebugLog.Write("[Gesture] stale pen selection gesture cleared on stylus tip down (no side button held)");
        }

        if (_penSelectionButtonIsDown &&
            !string.IsNullOrEmpty(heldSideButtonName) &&
            (_penSelectionButtonDevice is null || ReferenceEquals(_penSelectionButtonDevice, e.StylusDevice)) &&
            _activeMouseGesture == MouseGestureKind.None &&
            _editorViewModel is { HasDocument: true } &&
            IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject) &&
            !IsCommentAnnotationHit(e.OriginalSource as DependencyObject))
        {
            DebugLog.Write($"[Gesture] tip-down starts selection lasso; heldButton='{heldSideButtonName}'");
            BeginMiddleButtonLasso(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));
            _isPenButtonSelectionGesture = _activeMouseGesture == MouseGestureKind.MiddleLasso;
            e.Handled = _isPenButtonSelectionGesture;
            return;
        }

        if (_stylusButtonRestoreTool is not null &&
            _stylusTemporaryTool == EditorToolKind.Eraser &&
            (_stylusButtonIsDown || _stylusKeyboardEraserIsDown) &&
            (_stylusButtonDevice is null || ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            BeginStylusButtonEraser(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusMove(object sender, StylusEventArgs e)
    {
        // A captured pen already belongs to the canvas. Do not walk the whole
        // visual tree and convert to physical screen pixels for every packet.
        var canvasInput = (_stylusTipIsDown && ReferenceEquals(_activeStylusDevice, e.StylusDevice)) ||
                          IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject);
        if (canvasInput)
        {
            _activeStylusDevice = e.StylusDevice;
        }

        if (_stylusKeyboardEraserIsDown && !Keyboard.IsKeyDown(Key.E))
        {
            _stylusKeyboardEraserIsDown = false;
            EndStylusButtonEraser();
            RestoreStylusButtonToolAfterTip();
        }
        else if (_stylusKeyboardSelectionIsDown && !Keyboard.IsKeyDown(Key.V))
        {
            _stylusKeyboardSelectionIsDown = false;
            RestoreStylusButtonToolAfterTip();
        }
        else if (_stylusKeyboardLassoIsDown && !Keyboard.IsKeyDown(Key.L))
        {
            _stylusKeyboardLassoIsDown = false;
            RestoreStylusButtonToolAfterTip();
        }

        if (_stylusButtonRestoreTool is not null &&
            _stylusTemporaryTool == EditorToolKind.Eraser &&
            (_stylusButtonIsDown || _stylusKeyboardEraserIsDown) &&
            _stylusTipIsDown &&
            (_stylusButtonDevice is null || ReferenceEquals(_stylusButtonDevice, e.StylusDevice)) &&
            canvasInput)
        {
            ContinueStylusButtonEraser(e.GetPosition(WorkspaceHost));
            e.Handled = true;
            return;
        }

        if (_isPenButtonSelectionGesture &&
            canvasInput)
        {
            ContinueMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            e.Handled = true;
            return;
        }

        // Some tablet drivers expose the pen barrel button as a promoted right
        // mouse button. Keep erasing on the stylus packet stream in that case,
        // because the driver may not promote subsequent moves to MouseMove.
        if (_activeMouseGesture == MouseGestureKind.RightErase &&
            canvasInput)
        {
            ContinueRightButtonEraser(e.GetPosition(WorkspaceHost));
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewStylusInAirMove(object sender, StylusEventArgs e)
    {
        UpdatePenHoverAnchor(e.StylusDevice);
        if (IsWorkspaceCanvasInputSource(e.OriginalSource as DependencyObject))
        {
            _activeStylusDevice = e.StylusDevice;
        }
    }

    private void WorkspaceHost_PreviewStylusUp(object sender, StylusEventArgs e)
    {
        if (_activeStylusDevice is not null && !ReferenceEquals(_activeStylusDevice, e.StylusDevice))
        {
            return;
        }

        // WM_POINTER can retire the device packet before the routed up. Keep
        // the last verified hover/contact rather than querying an absent packet.
        UpdatePenHoverAnchor(e.StylusDevice);
        _stylusTipIsDown = false;
        _activeStylusDevice = null;
        if (_stylusButtonRightClickGuid is not null)
        {
            // 笔离开屏幕/抬起时兜底结束“等同鼠标右键”的擦除手势。
            _stylusButtonRightClickGuid = null;
            _stylusButtonRightClickDevice = null;
            EndRightButtonEraser();
        }
        if (_isPenButtonSelectionGesture)
        {
            _isPenButtonSelectionGesture = false;
            EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
        }
        if (_stylusTemporaryTool == EditorToolKind.Eraser)
        {
            EndStylusButtonEraser();
        }
        if ((_stylusKeyboardEraserIsDown && !Keyboard.IsKeyDown(Key.E)) ||
            (_stylusKeyboardSelectionIsDown && !Keyboard.IsKeyDown(Key.V)) ||
            (_stylusKeyboardLassoIsDown && !Keyboard.IsKeyDown(Key.L)))
        {
            if (_stylusTemporaryTool == EditorToolKind.Eraser)
            {
                EndStylusButtonEraser();
            }
            _stylusKeyboardEraserIsDown = false;
            _stylusKeyboardSelectionIsDown = false;
            _stylusKeyboardLassoIsDown = false;
            RestoreStylusButtonTool();
            return;
        }

        if (_stylusButtonRestoreTool is null ||
            (_stylusButtonDevice is not null && !ReferenceEquals(_stylusButtonDevice, e.StylusDevice)))
        {
            return;
        }

        if (_restoreStylusToolAfterTipUp)
        {
            RestoreStylusButtonTool();
        }
    }

    /// <summary>
    /// 临时工具按键在落笔中途被释放（或 KeyUp 被驱动吞掉、由 Move 兜底发现）时，
    /// 绝不能就地恢复成书写工具：那会在笔尖未抬时把 EditingMode 切回 Ink，
    /// 余下的拖动被 InkCanvas 实时画成一条“跟着擦除路径”的笔迹。
    /// 统一推迟到本次抬笔后再恢复。
    /// </summary>
    private void RestoreStylusButtonToolAfterTip()
    {
        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
            return;
        }

        RestoreStylusButtonTool();
    }

    private void RestoreStylusButtonTool()
    {
        var editor = _editorViewModel;        _stylusButtonRestoreTool = null;
        _stylusButtonDevice = null;
        _stylusButtonGuid = null;
        _stylusButtonKey = null;
        _activeStylusDevice = null;
        _stylusButtonIsDown = false;
        _stylusKeyboardEraserIsDown = false;
        _stylusKeyboardSelectionIsDown = false;
        _stylusKeyboardLassoIsDown = false;
        _stylusTemporaryTool = null;
        _stylusTipIsDown = false;
        _restoreStylusToolAfterTipUp = false;
        _penSelectionButtonIsDown = false;
        _penSelectionButtonDevice = null;
        _penSelectionStylusButtonGuid = null;
        _penButtonActions.Clear();
        _penButtonEventGate.Clear();

        editor?.EndTemporaryEraser();
        editor?.EndTemporarySelection();
        editor?.EndTemporaryLasso();
        FocusActiveWorkspace();
    }

    private void BeginStylusButtonEraser(DependencyObject? source, Point workspacePoint)
    {
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.BeginStylusEraser(workspacePoint);
        }
        else if (FindVisualParent<ContinuousPageSurface>(source) is { } continuousSurface)
        {
            _activeContinuousStylusEraserSurface = continuousSurface;
            continuousSurface.BeginStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, continuousSurface));
        }
        else
        {
            Workspace.BeginStylusEraser(WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void ContinueStylusButtonEraser(Point workspacePoint)
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, _activeContinuousStylusEraserSurface));
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else
        {
            Workspace.ContinueStylusEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void EndStylusButtonEraser()
    {
        if (_activeContinuousStylusEraserSurface is not null)
        {
            _activeContinuousStylusEraserSurface.EndStylusEraser();
            _activeContinuousStylusEraserSurface = null;
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.EndStylusEraser();
        }
        else
        {
            Workspace.EndStylusEraser();
        }
    }

    private bool TryBeginStylusKeyboardShortcut(KeyEventArgs e)
    {
        if (e.Key is not (Key.E or Key.V or Key.L) || e.IsRepeat ||
            Keyboard.Modifiers != ModifierKeys.None ||
            IsTextEditingFocus() ||
            _activeMouseGesture != MouseGestureKind.None ||
            _stylusButtonRestoreTool is not null ||
            _editorViewModel is not { HasDocument: true } editor ||
            !IsStylusKeyboardShortcutContext())
        {
            return false;
        }

        // 与 TryBeginStylusTemporaryToolAction / BeginRightButtonEraser 一致：
        // 切到临时工具前先把进行中的“停顿成形”会话原子收尾，否则会话会继续
        // 采样接下来的橡皮擦拖动，松手时把整条擦除轨迹当成一笔写进文档。
        var stylus = _activeStylusDevice ?? Stylus.CurrentStylusDevice;
        var temporaryTool = e.Key switch
        {
            Key.E => EditorToolKind.Eraser,
            Key.V => EditorToolKind.Select,
            _ => EditorToolKind.Lasso,
        };
        FinalizeActiveInkGesture(discardInFlightInk: temporaryTool == EditorToolKind.Eraser);

        _stylusKeyboardEraserIsDown = temporaryTool == EditorToolKind.Eraser;
        _stylusKeyboardSelectionIsDown = temporaryTool == EditorToolKind.Select;
        _stylusKeyboardLassoIsDown = temporaryTool == EditorToolKind.Lasso;
        _stylusTemporaryTool = temporaryTool;
        _stylusButtonRestoreTool = editor.SelectedTool;
        _stylusButtonDevice = stylus;
        _stylusButtonGuid = null;
        _stylusButtonIsDown = false;
        _restoreStylusToolAfterTipUp = false;
        if (temporaryTool == EditorToolKind.Eraser)
        {
            editor.BeginTemporaryEraser();
        }
        else if (temporaryTool == EditorToolKind.Select)
        {
            editor.BeginTemporarySelection();
        }
        else
        {
            editor.BeginTemporaryLasso();
        }
        FocusActiveWorkspace();

        if (_stylusTipIsDown && temporaryTool == EditorToolKind.Eraser)
        {
            BeginStylusButtonEraser(stylus?.DirectlyOver as DependencyObject, stylus?.GetPosition(WorkspaceHost) ?? new Point());
        }

        return true;
    }

    private bool TryEndStylusKeyboardShortcut(KeyEventArgs e)
    {
        var isEraserKey = e.Key == Key.E && _stylusKeyboardEraserIsDown;
        var isSelectionKey = e.Key == Key.V && _stylusKeyboardSelectionIsDown;
        var isLassoKey = e.Key == Key.L && _stylusKeyboardLassoIsDown;
        if (!isEraserKey && !isSelectionKey && !isLassoKey)
        {
            return false;
        }

        _stylusKeyboardEraserIsDown = false;
        _stylusKeyboardSelectionIsDown = false;
        _stylusKeyboardLassoIsDown = false;
        if (isEraserKey)
        {
            EndStylusButtonEraser();
        }
        if (_stylusTipIsDown)
        {
            _restoreStylusToolAfterTipUp = true;
        }
        else
        {
            RestoreStylusButtonTool();
        }

        return true;
    }

    private bool IsStylusKeyboardShortcutContext()
    {
        var stylus = _activeStylusDevice ?? Stylus.CurrentStylusDevice;
        if (stylus is null || !stylus.InRange || (!stylus.InAir && !_stylusTipIsDown))
        {
            return false;
        }

        return IsWorkspaceCanvasInputSource(stylus.DirectlyOver as DependencyObject);
    }

    private bool IsWorkspaceInputSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, WorkspaceHost))
            {
                return true;
            }

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private bool IsWorkspaceCanvasInputSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, WorkspaceHost))
        {
            if (ReferenceEquals(current, Workspace) || ReferenceEquals(current, WhiteboardWorkspace))
            {
                return true;
            }

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private void WorkspaceHost_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_activeMouseGesture == MouseGestureKind.RightErase)
        {
            ContinueRightButtonEraser(e.GetPosition(WorkspaceHost));
            e.Handled = true;
            return;
        }

        if (_activeMouseGesture != MouseGestureKind.MiddleLasso)
        {
            return;
        }

        ContinueMiddleButtonLasso(e.GetPosition(WorkspaceHost));

        e.Handled = true;
    }

    /// <summary>
    /// 事件目标没有经过 WorkspaceHost 时，布局根节点也要执行完整动作分发；
    /// 设置面板打开时则只上报识别结果，避免配置按键时误触发工具。
    /// </summary>
    private void EditorLayout_PreviewStylusButtonDownDetect(object sender, StylusButtonEventArgs e)
    {
        if (IsWorkspaceInputSource(e.OriginalSource as DependencyObject))
        {
            // 画布内事件稍后由 WorkspaceHost 的处理器执行，避免重复派发。
            return;
        }

        var rawName = e.StylusButton?.Name;
        var key = PenButtonMapping.BuildStylusButtonKey(e.StylusButton?.Guid, rawName);
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice);
        if (SkipUnmappedTip(key, rawName, deviceId)) return;
        var stylusInput = PenButtonInputService.CreateStylusButtonEvent(
            key,
            rawName,
            PenButtonPhase.Down,
            deviceId);
        _penButtonEventGate.ObserveStylus(stylusInput);
        ReportPenButtonInput(stylusInput);
        if (_penButtonEventGate.IsRecentExternalSourceEdge(
                PenButtonPhase.Down,
                stylusInput.Timestamp))
        {
            return;
        }

        _penButtonEventGate.ObserveSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Down,
            stylusInput.Timestamp);
        if (HandlePenGestureInput(stylusInput))
        {
            e.Handled = true;
            return;
        }

        if (IsPenSettingsOpen() ||
            (PenButtonMapping.IsDefiniteTipButton(rawName) &&
             _editorViewModel?.IsPenButtonCustomized(key, deviceId, rawName: rawName) != true))
        {
            return;
        }

        var actionId = ResolvePenButtonActionId(key, rawName, deviceId);
        var result = DispatchPenButton(
            key,
            rawName,
            actionId,
            deviceId,
            e.OriginalSource as DependencyObject,
            e.StylusDevice,
            isPromotedMouseEvent: false,
            CreateStylusPenButtonCallbacks(key, rawName, e),
            PenButtonPhase.Down);
        _penButtonActions.Begin(deviceId, key, result);
        if (result.IsExecuted ||
            result.Status is PenButtonDispatchStatus.IgnoredDisabled
                or PenButtonDispatchStatus.InvalidAction)
        {
            e.Handled = true;
        }
    }

    private void EditorLayout_PreviewStylusButtonUpDetect(object sender, StylusButtonEventArgs e)
    {
        if (IsWorkspaceInputSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        var rawName = e.StylusButton?.Name;
        var key = PenButtonMapping.BuildStylusButtonKey(e.StylusButton?.Guid, rawName);
        var deviceId = PenButtonInputService.GetDeviceId(e.StylusDevice);
        if (SkipUnmappedTip(key, rawName, deviceId)) return;
        var stylusInput = PenButtonInputService.CreateStylusButtonEvent(
            key,
            rawName,
            PenButtonPhase.Up,
            deviceId);
        _penButtonEventGate.ObserveStylus(stylusInput);
        ReportPenButtonInput(stylusInput);
        if (_penButtonEventGate.IsRecentExternalSourceEdge(
                PenButtonPhase.Up,
                stylusInput.Timestamp))
        {
            return;
        }

        _penButtonEventGate.ObserveSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Up,
            stylusInput.Timestamp);
        HandlePenGestureInput(stylusInput);

        var actionId = _penButtonActions.ResolveForRelease(
            deviceId,
            key,
            () => ResolvePenButtonActionId(key, rawName, deviceId));
        var result = DispatchPenButton(
            key,
            rawName,
            actionId,
            deviceId,
            e.OriginalSource as DependencyObject,
            e.StylusDevice,
            isPromotedMouseEvent: false,
            CreateStylusPenButtonCallbacks(key, rawName, e),
            PenButtonPhase.Up);
        _penButtonActions.End(deviceId, key);

        if (result.IsExecuted ||
            result.Status is PenButtonDispatchStatus.IgnoredDisabled
                or PenButtonDispatchStatus.InvalidAction)
        {
            e.Handled = true;
        }
    }

    private void WorkspaceHost_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        HandleWorkspaceMouseButtonUp(e);
    }

    private void HandleWorkspaceMouseButtonUp(MouseButtonEventArgs e)
    {
        // 抬起沿只完成双击配对与动作切换，随后仍走原有释放清理，
        // 避免右键擦除/中键套索等状态残留。
        HandlePenMouseButtonGesture(e, PenButtonPhase.Up);

        var releaseResult = DispatchPenPromotedMouseButton(e, PenButtonPhase.Up);
        if (releaseResult is not null && releaseResult.IsExecuted)
        {
            e.Handled = true;
            return;
        }

        var suppressedDuplicate = releaseResult?.Status == PenButtonDispatchStatus.IgnoredDuplicate;
        if (!suppressedDuplicate)
        {
            ReportPenButtonInputIfPenMouse(e, PenButtonPhase.Up);
        }

        // 被去重吞掉的提升 Up 也必须执行释放清理：按下沿若已启动临时工具
        // （右键擦除期间穿插的临时套索），只有释放沿能结束它——早退会让
        // IsTemporaryLassoActive 残留，表现为“擦完右键后工具莫名切到套索”。
        if (CleanupMouseTemporaryToolState(e))
        {
            e.Handled = true;
            return;
        }

        if (suppressedDuplicate)
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// 释放鼠标键时清理该键启动的临时工具/选择/擦除手势；返回是否有状态被清理。
    /// </summary>
    private bool CleanupMouseTemporaryToolState(MouseButtonEventArgs e)
    {
        if (_mousePenTemporaryTool is EditorToolKind temporaryTool &&
            _mousePenTemporaryButton == e.ChangedButton)
        {
            _mousePenTemporaryTool = null;
            _mousePenTemporaryButton = null;
            if (temporaryTool == EditorToolKind.Select)
            {
                _editorViewModel?.EndTemporarySelection();
            }
            else if (temporaryTool == EditorToolKind.Lasso)
            {
                _editorViewModel?.EndTemporaryLasso();
            }

            return true;
        }

        if (_penSelectionButtonIsDown &&
            e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _penSelectionButtonIsDown = false;
            _penSelectionButtonDevice = null;
            _penSelectionStylusButtonGuid = null;
            if (_isPenButtonSelectionGesture)
            {
                _isPenButtonSelectionGesture = false;
                EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            }

            return true;
        }

        if (_isPenButtonSelectionGesture &&
            e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _isPenButtonSelectionGesture = false;
            _penSelectionButtonIsDown = false;
            _penSelectionButtonDevice = null;
            _penSelectionStylusButtonGuid = null;
            EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            return true;
        }

        if ((e.ChangedButton is MouseButton.Right or MouseButton.Middle) &&
            _activeMouseGesture == MouseGestureKind.RightErase)
        {
            EndRightButtonEraser();
            return true;
        }

        if (e.ChangedButton == MouseButton.Middle && _activeMouseGesture == MouseGestureKind.MiddleLasso)
        {
            EndMiddleButtonLasso(e.GetPosition(WorkspaceHost));
            return true;
        }

        return false;
    }

    private void WorkspaceHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _penButtonActions.Clear();
        _penButtonEventGate.Clear();
        _isPenButtonSelectionGesture = false;
        _penSelectionButtonIsDown = false;
        _penSelectionButtonDevice = null;
        _penSelectionStylusButtonGuid = null;
        if (_mousePenTemporaryTool is EditorToolKind temporaryTool)
        {
            _mousePenTemporaryTool = null;
            _mousePenTemporaryButton = null;
            if (temporaryTool == EditorToolKind.Select)
            {
                _editorViewModel?.EndTemporarySelection();
            }
            else if (temporaryTool == EditorToolKind.Lasso)
            {
                _editorViewModel?.EndTemporaryLasso();
            }
        }
        _stylusButtonRightClickDevice = null;
        _stylusButtonRightClickGuid = null;
        if (_activeMouseGesture == MouseGestureKind.RightErase)
        {
            EndRightButtonEraser();
        }
        else if (_activeMouseGesture == MouseGestureKind.MiddleLasso)
        {
            EndMiddleButtonLasso();
        }
        else
        {
            _activeMouseGesture = MouseGestureKind.None;
        }
    }

    private void BeginRightButtonEraser(MouseButtonEventArgs e)
        => BeginRightButtonEraser(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));

    private void BeginRightButtonEraser(DependencyObject? source, Point workspacePoint)
    {
        if (_editorViewModel is not { HasDocument: true } editor ||
            _activeMouseGesture != MouseGestureKind.None ||
            editor.IsTemporaryEraserActive ||
            editor.IsTemporarySelectionActive ||
            editor.IsTemporaryLassoActive)
        {
            return;
        }

        FinalizeActiveInkGesture(discardInFlightInk: true);

        _activeMouseGesture = MouseGestureKind.RightErase;
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.BeginMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else if (FindVisualParent<ContinuousPageSurface>(source) is { } continuousSurface)
        {
            _activeContinuousEraserSurface = continuousSurface;
            continuousSurface.BeginMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, continuousSurface));
        }
        else
        {
            Workspace.BeginMouseEraser(WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void EndRightButtonEraser()
    {
        if (_activeMouseGesture != MouseGestureKind.RightErase)
        {
            return;
        }

        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.EndMouseEraser();
        }
        else if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.EndMouseEraser();
            _activeContinuousEraserSurface = null;
        }
        else
        {
            Workspace.EndMouseEraser();
        }

        _activeMouseGesture = MouseGestureKind.None;
    }

    private void ContinueRightButtonEraser(Point workspacePoint)
    {
        if (_activeContinuousEraserSurface is not null)
        {
            _activeContinuousEraserSurface.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, _activeContinuousEraserSurface));
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else
        {
            Workspace.ContinueMouseEraser(
                WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private void BeginMiddleButtonLasso(MouseButtonEventArgs e)
        => BeginMiddleButtonLasso(e.OriginalSource as DependencyObject, e.GetPosition(WorkspaceHost));

    private void BeginMiddleButtonLasso(DependencyObject? source, Point workspacePoint)
    {
        if (_editorViewModel is not { HasDocument: true } editor ||
            _activeMouseGesture != MouseGestureKind.None ||
            editor.IsTemporaryEraserActive ||
            editor.IsTemporarySelectionActive ||
            editor.IsTemporaryLassoActive)
        {
            return;
        }

        FinalizeActiveInkGesture();

        editor.BeginTemporaryLasso();
        _activeMouseGesture = MouseGestureKind.MiddleLasso;
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.BeginMouseLasso(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else if (FindVisualParent<ContinuousPageSurface>(source) is { } continuousSurface)
        {
            _activeContinuousLassoSurface = continuousSurface;
            continuousSurface.BeginMouseLasso(
                WorkspaceHost.TranslatePoint(workspacePoint, continuousSurface));
        }
        else
        {
            Workspace.BeginMouseLasso(WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }

    }

    private void EndMiddleButtonLasso(Point? workspacePoint = null)
    {
        if (_activeMouseGesture != MouseGestureKind.MiddleLasso)
        {
            return;
        }

        _activeMouseGesture = MouseGestureKind.None;
        if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.EndMouseLasso(workspacePoint is Point point
                ? WorkspaceHost.TranslatePoint(point, WhiteboardWorkspace)
                : null);
        }
        else if (_activeContinuousLassoSurface is not null)
        {
            _activeContinuousLassoSurface.EndMouseLasso(workspacePoint is Point point
                ? WorkspaceHost.TranslatePoint(point, _activeContinuousLassoSurface)
                : null);
            _activeContinuousLassoSurface = null;
        }
        else
        {
            Workspace.EndMouseLasso(workspacePoint is Point point
                ? WorkspaceHost.TranslatePoint(point, Workspace)
                : null);
        }

        _editorViewModel?.EndTemporaryLasso();
    }

    private void ContinueMiddleButtonLasso(Point workspacePoint)
    {
        if (_activeContinuousLassoSurface is not null)
        {
            _activeContinuousLassoSurface.ContinueMouseLasso(
                WorkspaceHost.TranslatePoint(workspacePoint, _activeContinuousLassoSurface));
        }
        else if (_editorViewModel?.IsWhiteboardDocument == true)
        {
            WhiteboardWorkspace.ContinueMouseLasso(
                WorkspaceHost.TranslatePoint(workspacePoint, WhiteboardWorkspace));
        }
        else
        {
            Workspace.ContinueMouseLasso(
                WorkspaceHost.TranslatePoint(workspacePoint, Workspace));
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? source)
        where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T match) return match;
            current = InputTree.GetParent(current);
        }
        return null;
    }

    private void WorkspaceHost_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (IsCommentAnnotationContextMenu(e))
        {
            return;
        }

        if (_activeMouseGesture == MouseGestureKind.RightErase || !HasActiveEditableSelection)
        {
            e.Handled = true;
        }
    }

    private static bool IsCommentAnnotationContextMenu(ContextMenuEventArgs e)
    {
        if (IsCommentAnnotationHit(e.OriginalSource as DependencyObject) ||
            IsCommentAnnotationHit(e.Source as DependencyObject) ||
            IsCommentAnnotationHit(Mouse.DirectlyOver as DependencyObject))
        {
            return true;
        }

        // ContextMenuOpening is raised for the menu itself, so the bubble is only
        // reachable through the menu's placement target. Without this check the
        // workspace-level handler would mark the event as handled and the bubble context
        // menu (opened by the built-in ContextMenuService) would never appear.
        if (e.OriginalSource is ContextMenu originalMenu &&
            IsCommentAnnotationHit(originalMenu.PlacementTarget))
        {
            return true;
        }

        return e.Source is ContextMenu menu && IsCommentAnnotationHit(menu.PlacementTarget);
    }

    private static bool IsCommentAnnotationHit(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is FrameworkElement element && Equals(element.Tag, "CommentAnnotationRoot"))
            {
                return true;
            }

            current = InputTree.GetParent(current);
        }

        return false;
    }

    private static bool TryParseColor(object? tag, out Color color)
    {
        try
        {
            color = (Color)ColorConverter.ConvertFromString(Convert.ToString(tag) ?? "#111827")!;
            return true;
        }
        catch
        {
            color = Colors.Black;
            return false;
        }
    }

    private void SelectionColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && TryParseColor(button.Tag, out var color)) ApplySelectionColor(color);
    }

    private void SelectionThicknessButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && double.TryParse(Convert.ToString(button.Tag), out var thickness)) ApplySelectionThickness(thickness);
    }

    private void SelectionFillButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: not null } button && TryParseColor(button.Tag, out var color)) ApplySelectionFill(color);
    }

    private void SelectionDeleteButton_Click(object sender, RoutedEventArgs e) => DeleteSelectionFromUi();

    private void SelectionColorMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && TryParseColor(item.Tag, out var color)) ApplySelectionColor(color);
    }

    private void SelectionThicknessMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && double.TryParse(Convert.ToString(item.Tag), out var thickness)) ApplySelectionThickness(thickness);
    }

    private void SelectionFillMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: not null } item && TryParseColor(item.Tag, out var color)) ApplySelectionFill(color);
    }

    private void SelectionDeleteMenuItem_Click(object sender, RoutedEventArgs e) => DeleteSelectionFromUi();

    private void HandlePasteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument)
        {
            DebugLog.Write("[Paste] Paste command routed to PasteContentClipboard.");
            editor.PasteContentClipboard();
            e.Handled = true;
        }
    }

    private void HandlePasteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument)
        {
            e.CanExecute = true;
        }
        else
        {
            e.CanExecute = false;
        }

        e.Handled = true;
    }

    private static bool ClipboardContainsImage()
    {
        try
        {
            if (System.Windows.Clipboard.ContainsImage())
            {
                return true;
            }

            // Clipboard.ContainsImage 只认经典 Bitmap 格式；浏览器“复制图片”、
            // 部分截图工具只提供 PNG / DIB / JFIF 等格式，必须同样认作图像，否则粘贴毫无反应。
            var dataObject = System.Windows.Clipboard.GetDataObject();
            if (dataObject is null)
            {
                return false;
            }

            if (dataObject.GetDataPresent(System.Windows.DataFormats.FileDrop)
                && dataObject.GetData(System.Windows.DataFormats.FileDrop) is string[] files
                && files.Length > 0
                && IsImageFileExtension(System.IO.Path.GetExtension(files[0])))
            {
                return true;
            }

            // 名称启发 + 魔数兜底：任意格式名（含私有命名）只要载荷是图像就放行。
            foreach (var format in dataObject.GetFormats())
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

                var payload = dataObject.GetData(format, autoConvert: false);
                var bytes = payload switch
                {
                    byte[] raw => raw,
                    System.IO.MemoryStream memory => memory.ToArray(),
                    _ => null,
                };
                if (bytes is not null && InkboardPdfStudio.Services.Documents.ImageDecodeService.LooksLikeImagePayload(bytes))
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Clipboard image probe failed", exception);
            return false;
        }
    }

    private static bool IsImageFileExtension(string? extension)
        => extension?.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".jfif" or ".bmp"
            or ".gif" or ".tiff" or ".tif" or ".webp";
}
