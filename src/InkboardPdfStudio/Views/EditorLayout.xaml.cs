using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;

namespace InkboardPdfStudio.Views;

public partial class EditorLayout : UserControl
{
    private ViewModels.EditorViewModel? _editorViewModel;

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
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, HandleUndoExecuted, HandleUndoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, HandleRedoExecuted, HandleRedoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, HandleDeleteExecuted, HandleDeleteCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.IncreaseZoom, HandleSelectionScaleUpExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.DecreaseZoom, HandleSelectionScaleDownExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, HandlePasteExecuted, HandlePasteCanExecute));
        Loaded += (_, _) => UpdateResponsiveState();
        SizeChanged += (_, _) => UpdateResponsiveState();
        PreviewKeyDown += OnPreviewKeyDown;
        DataContextChanged += EditorLayout_DataContextChanged;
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
        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged -= EditorViewModel_PropertyChanged;
        }

        _editorViewModel = e.NewValue as ViewModels.EditorViewModel;

        if (_editorViewModel is not null)
        {
            _editorViewModel.PropertyChanged += EditorViewModel_PropertyChanged;
            IsChromeCollapsed = _editorViewModel.IsChromeCollapsed;
        }
        else
        {
            IsChromeCollapsed = false;
        }
    }

    private void EditorViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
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
        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.CanUndoImage == true)
        {
            vm.UndoImageOperation();
        }
        else if (Workspace.CanUndo)
        {
            Workspace.Undo();
        }

        e.Handled = true;
    }

    private void HandleRedoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        var vm = DataContext as ViewModels.EditorViewModel;
        if (vm?.CanRedoImage == true)
        {
            vm.RedoImageOperation();
        }
        else if (Workspace.CanRedo)
        {
            Workspace.Redo();
        }

        e.Handled = true;
    }

    private void HandleUndoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        var vm = DataContext as ViewModels.EditorViewModel;
        e.CanExecute = (vm?.CanUndoImage == true) || Workspace.CanUndo;
        e.Handled = true;
    }

    private void HandleRedoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        var vm = DataContext as ViewModels.EditorViewModel;
        e.CanExecute = (vm?.CanRedoImage == true) || Workspace.CanRedo;
        e.Handled = true;
    }

    private void HandleDeleteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (Workspace.CanDeleteSelection)
        {
            Workspace.DeleteSelection();
        }

        e.Handled = true;
    }

    private void HandleDeleteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Workspace.CanDeleteSelection;
        e.Handled = true;
    }

    private void HandleSelectionScaleUpExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        Workspace.ScaleSelection(1.05);
        e.Handled = true;
    }

    private void HandleSelectionScaleDownExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        Workspace.ScaleSelection(0.95);
        e.Handled = true;
    }

    private void HandleSelectionScaleCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Workspace.HasLassoSelection;
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 && DataContext is ViewModels.EditorViewModel fullscreenEditor)
        {
            fullscreenEditor.ToggleFullscreen();
            e.Handled = true;
            return;
        }

        // Ctrl+V paste handling — works regardless of keyboard focus
        if (e.Key == Key.V && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument
                && System.Windows.Clipboard.ContainsImage())
            {
                editor.InsertImageFromClipboard();
                e.Handled = true;
                return;
            }
        }

        if (!Workspace.HasLassoSelection)
        {
            return;
        }

        var vm = DataContext as ViewModels.EditorViewModel;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10d : 2d;
        switch (e.Key)
        {
            case Key.Left:
                Workspace.NudgeSelection(-step, 0);
                e.Handled = true;
                break;
            case Key.Right:
                Workspace.NudgeSelection(step, 0);
                e.Handled = true;
                break;
            case Key.Up:
                Workspace.NudgeSelection(0, -step);
                e.Handled = true;
                break;
            case Key.Down:
                Workspace.NudgeSelection(0, step);
                e.Handled = true;
                break;
            case Key.R:
                if (vm?.HasSelectedAnnotations == true) vm.PushImageUndoState("Transform");
                vm?.RotateSelectedImageAnnotations(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -15 : 15);
                e.Handled = true;
                break;
            case Key.OemPlus:
            case Key.Add:
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    if (vm?.HasSelectedAnnotations == true) vm.PushImageUndoState("Transform");
                    vm?.ScaleSelectedImageAnnotations(1.1);
                    e.Handled = true;
                }
                break;
            case Key.OemMinus:
            case Key.Subtract:
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    if (vm?.HasSelectedAnnotations == true) vm.PushImageUndoState("Transform");
                    vm?.ScaleSelectedImageAnnotations(1.0 / 1.1);
                    e.Handled = true;
                }
                break;
            case Key.Delete:
            case Key.Back:
                if (vm?.HasSelectedAnnotations == true)
                {
                    vm.PushImageUndoState("Delete");
                    vm.DeleteSelectedAnnotations();
                    e.Handled = true;
                }
                break;
        }
    }

    private void ScrimBorder_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor)
        {
            editor.CloseAllPopups();
        }
    }

    private void HandlePasteExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument && System.Windows.Clipboard.ContainsImage())
        {
            editor.InsertImageFromClipboard();
            e.Handled = true;
        }
    }

    private void HandlePasteCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (DataContext is ViewModels.EditorViewModel editor && editor.HasDocument && System.Windows.Clipboard.ContainsImage())
        {
            e.CanExecute = true;
        }
        else
        {
            e.CanExecute = false;
        }

        e.Handled = true;
    }
}
