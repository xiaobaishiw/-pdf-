using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class FullscreenToolbarTrigger : UserControl
{
    public FullscreenToolbarTrigger()
    {
        InitializeComponent();
    }

    private void TriggerButton_OnClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window?.DataContext is MainWindowViewModel mainWindowViewModel &&
            mainWindowViewModel.ActiveTab?.Editor is EditorViewModel activeEditor)
        {
            activeEditor.ToggleFullscreenToolbar();
            e.Handled = true;
            return;
        }

        if (DataContext is EditorViewModel fallbackEditor)
        {
            fallbackEditor.ToggleFullscreenToolbar();
            e.Handled = true;
        }
    }

    private void FocusModeButton_OnClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window?.DataContext is MainWindowViewModel mainWindowViewModel &&
            mainWindowViewModel.ActiveTab?.Editor is EditorViewModel activeEditor)
        {
            activeEditor.ToggleFullscreen();
            e.Handled = true;
            return;
        }

        if (DataContext is EditorViewModel fallbackEditor)
        {
            fallbackEditor.ToggleFullscreen();
            e.Handled = true;
        }
    }

    private void GoHomeButton_OnClick(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window?.DataContext is MainWindowViewModel mainWindowViewModel &&
            mainWindowViewModel.GoHomeCommand.CanExecute(null))
        {
            mainWindowViewModel.GoHomeCommand.Execute(null);
            e.Handled = true;
            return;
        }

        var fallbackCommand = (DataContext as EditorViewModel)?.GoHomeCommand;
        if (fallbackCommand?.CanExecute(null) == true)
        {
            fallbackCommand.Execute(null);
            e.Handled = true;
        }
    }
}
