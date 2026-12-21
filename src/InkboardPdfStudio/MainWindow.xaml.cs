using System.ComponentModel;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using InkboardPdfStudio.Services.Input;
using System.Windows.Media;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio;

public partial class MainWindow : System.Windows.Window
{
    private readonly WindowPlacementStore _windowPlacementStore;
    private bool _startupPlacementApplied;

    public MainWindow() : this(null, new WindowPlacementStore()) { }

    internal MainWindow(ViewModels.MainWindowViewModel? shell, WindowPlacementStore windowPlacementStore)
    {
        _windowPlacementStore = windowPlacementStore;
        InitializeComponent();
        DataContext = shell ?? new ViewModels.MainWindowViewModel();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, HandleSaveExecuted, HandleSaveCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, HandleCopyExecuted, HandleCopyCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, HandlePasteExecuted, HandlePasteCanExecute));
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PreviewKeyUp += MainWindow_PreviewKeyUp;
        // 系统笔触反馈会在落笔点绘制短暂的笔尖动画，与自绘笔尖高亮叠加。
        SourceInitialized += (_, _) => PenFeedbackSettings.DisablePenVisualFeedback(this);

        // 任意界面拖入 PDF / 白板文件都直接打开：挂在窗口级 Preview 通道并穿透
        // 已处理的内部拖拽（如页面管理缩略图排序），只接管文件拖放。
        AllowDrop = true;
        AddHandler(System.Windows.DragDrop.PreviewDragOverEvent, new DragEventHandler(HandleExternalFileDragOver), handledEventsToo: true);
        AddHandler(System.Windows.DragDrop.PreviewDropEvent, new DragEventHandler(HandleExternalFileDrop), handledEventsToo: true);
    }

    /// <summary>
    /// 打开外部文档（文件关联启动、单实例转发、拖拽）。按原路径直接打开，
    /// 并把主窗口前置到前台。
    /// </summary>
    public void OpenExternalFiles(IReadOnlyList<string> paths, bool activate)
    {
        var supported = Infrastructure.SingleInstanceActivation.GetSupportedDocumentPaths(paths);
        if (supported.Count == 0 || DataContext is not ViewModels.MainWindowViewModel viewModel)
        {
            return;
        }

        if (activate)
        {
            BringToForeground();
        }

        _ = viewModel.OpenExternalFilesAsync(supported);
    }

    private void BringToForeground()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();
        // 从其它进程激活时 Activate 不一定抢到前台，Topmost 翻转是标准兜底。
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private static IReadOnlyList<string> GetDroppedDocumentFiles(System.Windows.IDataObject data)
    {
        if (!data.GetDataPresent(System.Windows.DataFormats.FileDrop) ||
            data.GetData(System.Windows.DataFormats.FileDrop) is not string[] files)
        {
            return Array.Empty<string>();
        }

        return Infrastructure.SingleInstanceActivation.GetSupportedDocumentPaths(files);
    }

    private void HandleExternalFileDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            return;
        }

        // 文件拖放只区分“支持/不支持”：支持的给出复制光标，其余明确显示禁止，
        // 而不是把事件留给下层元素猜测。
        e.Effects = GetDroppedDocumentFiles(e.Data).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void HandleExternalFileDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            return;
        }

        var files = GetDroppedDocumentFiles(e.Data);
        if (files.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        OpenExternalFiles(files, activate: false);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (RemotePenMode.Enabled || RemotePenMode.Trial)
        {
            _penHwnd = new WindowInteropHelper(this).Handle;
            Activated += (_, _) => PenSessionTrace.Current?.WindowActive(true);
            Deactivated += (_, _) =>
            {
                _penFunctionKeys.Clear();
                PenSessionTrace.Current?.WindowActive(false);
            };
            ComponentDispatcher.ThreadFilterMessage += ObservePenFunctionKey;
            Closed += (_, _) => ComponentDispatcher.ThreadFilterMessage -= ObservePenFunctionKey;
        }
        if (!ShowActivated) return;
        ApplyStartupPlacement();
        EnsureWindowVisibleOnStartup();
    }

    private nint _penHwnd;
    private readonly HashSet<int> _penFunctionKeys = [];

    // Inspect only F9/F10 and F13/F14 messages addressed to this editor or its own tool popup.
    // A delivered key can otherwise miss the WPF tunnel when the canvas lacks focus.
    private void ObservePenFunctionKey(ref MSG msg, ref bool handled)
    {
        if (handled || !IsActive || msg.message is not (0x100 or 0x101 or 0x104 or 0x105) ||
            msg.wParam.ToInt64() is not (0x78 or 0x79 or 0x7c or 0x7d) ||
            DataContext is not ViewModels.MainWindowViewModel { ActiveTab.Editor: { } editor } ||
            FindVisualChild<EditorLayout>(this) is not { IsVisible: true } layout ||
            !ReferenceEquals(layout.DataContext, editor) ||
            (msg.hwnd != _penHwnd && !layout.WorkspaceToolbar.OwnsSettingsWindow(msg.hwnd))) return;

        var key = (int)msg.wParam;
        var flags = msg.lParam.ToInt64();
        var consumed = layout.ProcessPenFunctionKey(msg.message, key, flags, Keyboard.Modifiers, msg.time);
        // An unpaired F10 release can activate menu navigation after a squeeze.
        // Only consume an up for which this active editor consumed a fresh down.
        if (msg.message is 0x101 or 0x105)
            handled = _penFunctionKeys.Remove(key);
        else
        {
            if ((flags & (1L << 30)) == 0)
            {
                if (consumed) _penFunctionKeys.Add(key);
                else _penFunctionKeys.Remove(key);
            }
            handled = consumed;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel viewModel)
        {
            if (!viewModel.TryCloseWindow())
            {
                e.Cancel = true;
                return;
            }
        }

        SaveCurrentPlacement();
        base.OnClosing(e);
    }

    private void ApplyStartupPlacement()
    {
        if (_startupPlacementApplied)
        {
            return;
        }

        var workArea = WindowPlacementMonitor.GetCurrentWorkArea(this);
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return;
        }

        ApplyAdaptiveMinimumSize(workArea);

        var restoredPlacement = _windowPlacementStore.Load();
        var placement = restoredPlacement is null
            ? WindowPlacementCalculator.CreateDefault(workArea)
            : WindowPlacementCalculator.Normalize(restoredPlacement, workArea);

        ApplyPlacement(placement);
        _startupPlacementApplied = true;
    }

    private void EnsureWindowVisibleOnStartup()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            ShowInTaskbar = true;
            Visibility = Visibility.Visible;
            Activate();
            Focus();
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void ApplyAdaptiveMinimumSize(Rect workArea)
    {
        var minimumWidth = Math.Min(1180, Math.Max(960, workArea.Width * 0.50));
        var minimumHeight = Math.Min(760, Math.Max(600, workArea.Height * 0.50));

        MinWidth = Math.Max(0, Math.Min(MinWidth, minimumWidth));
        MinHeight = Math.Max(0, Math.Min(MinHeight, minimumHeight));
    }

    private void ApplyPlacement(WindowPlacementSnapshot placement)
    {
        WindowState = WindowState.Normal;
        Left = placement.Left;
        Top = placement.Top;
        Width = placement.Width;
        Height = placement.Height;

        if (placement.State == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveCurrentPlacement()
    {
        try
        {
            _windowPlacementStore.Save(WindowPlacementCalculator.Capture(this));
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Saving window placement failed", exception);
        }
    }

    private void HandleSaveExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel viewModel)
        {
            viewModel.SaveActiveDocumentCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void HandleSaveCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is ViewModels.MainWindowViewModel viewModel &&
                       viewModel.SaveActiveDocumentCommand.CanExecute(null);
        e.Handled = true;
    }

    private void HandleCopyExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel viewModel)
        {
            viewModel.CopyActiveSelection();
        }

        e.Handled = true;
    }

    private void HandleCopyCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        // 复制不只是文本：有文档即可复制（字迹/图片/当前页，见 CopySelectedContent）。
        // 若继续要求“选中文本”，没有文本选区时 Ctrl+C 整条命令被禁用、永远不执行。
        e.CanExecute = DataContext is ViewModels.MainWindowViewModel viewModel &&
                       viewModel.ActiveTab?.Editor.HasDocument == true;
        e.Handled = true;
    }

    private void HandlePasteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainWindowViewModel viewModel)
        {
            viewModel.PasteImage();
            e.Handled = true;
        }
    }

    private void HandlePasteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is ViewModels.MainWindowViewModel viewModel
                       && viewModel.CanPasteImage();
        e.Handled = true;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ViewModels.MainWindowViewModel viewModel ||
            viewModel.ActiveTab?.Editor is null ||
            FindVisualChild<EditorLayout>(this) is not { } editorLayout)
        {
            return;
        }

        if (viewModel.ActiveTab.Editor.IsPageOperationInProgress || viewModel.ActiveTab.Editor.IsVersionBusy)
        {
            e.Handled = true;
            return;
        }
        if (editorLayout.Versions.IsVisible)
        {
            editorLayout.Versions.HandleKey(e);
            return;
        }
        if (editorLayout.Proof.IsVisible)
        {
            editorLayout.Proof.HandleKey(e);
            return;
        }
        if (editorLayout.Comparison.IsVisible)
        {
            editorLayout.Comparison.HandleKey(e);
            return;
        }

        if (e.Key == Key.Escape && Mouse.Captured is Views.Controls.ScanSelectionDrag drag)
        {
            drag.Cancel();
            e.Handled = true;
            return;
        }

        if (editorLayout.Study.RouteStudyKey(e, Keyboard.Modifiers)) return;

        // The window sees the tunnel before EditorLayout (and can itself own focus).
        // Never turn a captured E/V/L/Space into an editor command before the panel sees it.
        if (editorLayout.TryHandlePenShortcutFromHost(e, fromWindow: true) ||
            editorLayout.TryHandleSpaceShortcut(e) || editorLayout.TryHandleStylusShortcutFromHost(e))
        {
            return;
        }

        if (!IsTextEditingFocus() &&
            Keyboard.Modifiers == ModifierKeys.None &&
            editorLayout.TrySelectToolShortcutFromHost(e.Key))
        {
            e.Handled = true;
            return;
        }

        // Applying a block can remove the focused RichTextBox altogether.
        // Route history here as well as within the layout so the shortcut still
        // works while focus is on the window or on a ribbon button.
        if (editorLayout.TryPdfHistoryShortcut(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }

        if (IsTextEditingFocus() || IsInteractiveChromeFocus())
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var hasSelection = editorLayout.HasActiveEditableSelection;

        if (e.Key is Key.Delete or Key.Back)
        {
            if (hasSelection)
            {
                editorLayout.DeleteActiveSelection();
                e.Handled = true;
            }

            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.A)
        {
            editorLayout.SelectAllActiveContent();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (hasSelection)
            {
                editorLayout.ClearActiveSelection();
                e.Handled = true;
            }
            else if (viewModel.ActiveTab.Editor.EscapeCommand.CanExecute(null))
            {
                viewModel.ActiveTab.Editor.EscapeCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            switch (e.Key)
            {
                case Key.Z when modifiers.HasFlag(ModifierKeys.Shift):
                    if (editorLayout.CanRedoActive)
                    {
                        editorLayout.RedoActive();
                        e.Handled = true;
                    }
                    return;
                case Key.Z:
                    if (editorLayout.CanUndoActive)
                    {
                        editorLayout.UndoActive();
                        e.Handled = true;
                    }
                    return;
                case Key.Y:
                    if (editorLayout.CanRedoActive)
                    {
                        editorLayout.RedoActive();
                        e.Handled = true;
                    }
                    return;
                case Key.OemPlus:
                case Key.Add:
                    if (hasSelection)
                    {
                        editorLayout.ScaleActiveSelection(1.05);
                    }
                    else
                    {
                        viewModel.ActiveTab.Editor.ZoomIn();
                    }
                    e.Handled = true;
                    return;
                case Key.OemMinus:
                case Key.Subtract:
                    if (hasSelection)
                    {
                        editorLayout.ScaleActiveSelection(0.95);
                    }
                    else
                    {
                        viewModel.ActiveTab.Editor.ZoomOut();
                    }
                    e.Handled = true;
                    return;
                case Key.D0:
                    viewModel.ActiveTab.Editor.ResetZoom();
                    e.Handled = true;
                    return;
            }
        }

        if (!hasSelection)
        {
            return;
        }

        var step = modifiers.HasFlag(ModifierKeys.Shift) ? 10d : 2d;
        switch (e.Key)
        {
            case Key.Left:
                editorLayout.NudgeActiveSelection(-step, 0);
                e.Handled = true;
                break;
            case Key.Right:
                editorLayout.NudgeActiveSelection(step, 0);
                e.Handled = true;
                break;
            case Key.Up:
                editorLayout.NudgeActiveSelection(0, -step);
                e.Handled = true;
                break;
            case Key.Down:
                editorLayout.NudgeActiveSelection(0, step);
                e.Handled = true;
                break;
        }
    }

    private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (DataContext is not ViewModels.MainWindowViewModel viewModel ||
            viewModel.ActiveTab?.Editor is null ||
            FindVisualChild<EditorLayout>(this) is not { } editorLayout)
        {
            return;
        }

        if (editorLayout.Comparison.IsVisible || editorLayout.Proof.IsVisible || editorLayout.Versions.IsVisible) return;
        if (!editorLayout.TryHandleSpaceShortcut(e))
        {
            editorLayout.TryHandleStylusShortcutKeyUpFromHost(e);
        }
    }

    private bool IsInteractiveChromeFocus()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return false;
        }

        return focused is ButtonBase or Selector or Slider or ScrollBar
            || FindVisualAncestor<ButtonBase>(focused) is not null
            || FindVisualAncestor<Selector>(focused) is not null
            || FindVisualAncestor<Slider>(focused) is not null
            || FindVisualAncestor<ScrollBar>(focused) is not null;
    }

    private static bool IsTextEditingFocus()
        => Keyboard.FocusedElement is TextBoxBase or PasswordBox;

    private static T? FindVisualChild<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindVisualChild<T>(child) is { } descendant)
            {
                return descendant;
            }
        }

        return null;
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
}
