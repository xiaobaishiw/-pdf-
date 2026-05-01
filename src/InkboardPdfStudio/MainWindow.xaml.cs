using System.ComponentModel;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using System.Windows;
using System.Windows.Input;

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
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyStartupPlacement();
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
}
