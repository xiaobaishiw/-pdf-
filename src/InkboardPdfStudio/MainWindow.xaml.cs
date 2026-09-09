using System.ComponentModel;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio;

public partial class MainWindow : System.Windows.Window
{
    private readonly WindowPlacementStore _windowPlacementStore = new();
    private bool _startupPlacementApplied;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new ViewModels.MainWindowViewModel();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, HandleSaveExecuted, HandleSaveCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, HandleCopyExecuted, HandleCopyCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, HandlePasteExecuted, HandlePasteCanExecute));
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PreviewKeyUp += MainWindow_PreviewKeyUp;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyStartupPlacement();
        EnsureWindowVisibleOnStartup();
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
            viewModel.SaveActiveDocument();
        }

        e.Handled = true;
    }

    private void HandleSaveCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = DataContext is ViewModels.MainWindowViewModel viewModel && viewModel.ActiveTab?.Editor.HasDocument == true;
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
        e.CanExecute = DataContext is ViewModels.MainWindowViewModel viewModel &&
                       !string.IsNullOrWhiteSpace(viewModel.ActiveTab?.Editor.SelectedText);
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

        if (editorLayout.TryHandleStylusShortcutFromHost(e))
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

        editorLayout.TryHandleStylusShortcutKeyUpFromHost(e);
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

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
