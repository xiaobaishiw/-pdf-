using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace InkboardPdfStudio.Views;

public partial class EditorLayout : UserControl
{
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

    public EditorLayout()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, HandleUndoExecuted, HandleUndoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, HandleRedoExecuted, HandleRedoCanExecute));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, HandleDeleteExecuted, HandleDeleteCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.IncreaseZoom, HandleSelectionScaleUpExecuted, HandleSelectionScaleCanExecute));
        CommandBindings.Add(new CommandBinding(NavigationCommands.DecreaseZoom, HandleSelectionScaleDownExecuted, HandleSelectionScaleCanExecute));
        Loaded += (_, _) => UpdateResponsiveState();
        SizeChanged += (_, _) => UpdateResponsiveState();
        PreviewKeyDown += OnPreviewKeyDown;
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

    private void HandleUndoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (Workspace.CanUndo)
        {
            Workspace.Undo();
        }

        e.Handled = true;
    }

    private void HandleRedoExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (Workspace.CanRedo)
        {
            Workspace.Redo();
        }

        e.Handled = true;
    }

    private void HandleUndoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Workspace.CanUndo;
        e.Handled = true;
    }

    private void HandleRedoCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = Workspace.CanRedo;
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
        if (!Workspace.HasLassoSelection)
        {
            return;
        }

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
        }
    }
}
