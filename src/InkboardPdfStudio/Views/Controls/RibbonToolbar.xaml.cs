using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class RibbonToolbar : UserControl
{
    public static readonly DependencyProperty ShowChromeActionsProperty =
        DependencyProperty.Register(
            nameof(ShowChromeActions),
            typeof(bool),
            typeof(RibbonToolbar),
            new PropertyMetadata(true));

    public RibbonToolbar()
    {
        InitializeComponent();
    }

    public bool ShowChromeActions
    {
        get => (bool)GetValue(ShowChromeActionsProperty);
        set => SetValue(ShowChromeActionsProperty, value);
    }

    private void ShowEditHistory(object sender, RoutedEventArgs e) => EditHistoryPanel.Show(sender);

    private void ToggleEditing(object sender, RoutedEventArgs e) => (DataContext as EditorViewModel)?.TogglePdfEditing();
    private void AddText(object sender, RoutedEventArgs e) => (DataContext as EditorViewModel)?.BeginAddText();
    private void ApplyUnderline(object sender, RoutedEventArgs e) =>
        (DataContext as EditorViewModel)?.ApplyTextMark(Editor.Ink.PdfTextMarkKind.Underline);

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
}
