using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class DocumentTabStrip : UserControl
{
    public DocumentTabStrip()
    {
        InitializeComponent();
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not FrameworkElement element || element.Tag is not DocumentTabViewModel tab)
        {
            return;
        }

        viewModel.ActivateTab(tab);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not FrameworkElement element || element.Tag is not DocumentTabViewModel tab)
        {
            return;
        }

        viewModel.CloseTab(tab);
    }
}
