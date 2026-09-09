using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class DocumentTabStrip : UserControl
{
    public DocumentTabStrip()
    {
        InitializeComponent();
        Loaded += (_, _) => DebugLog.Write($"DocumentTabStrip loaded. DataContext={DataContext?.GetType().FullName ?? "null"}");
        DataContextChanged += (_, e) => DebugLog.Write($"DocumentTabStrip DataContextChanged: old={e.OldValue?.GetType().FullName ?? "null"}, new={e.NewValue?.GetType().FullName ?? "null"}");
    }

    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        DebugLog.Write($"TabButton_Click: controlDataContext={DataContext?.GetType().FullName ?? "null"}, senderTagType={(sender as FrameworkElement)?.Tag?.GetType().FullName ?? "null"}");

        if (DataContext is not MainWindowViewModel viewModel || sender is not FrameworkElement element || element.Tag is not DocumentTabViewModel tab)
        {
            DebugLog.Write("TabButton_Click aborted: DataContext or Tag type mismatch.");
            return;
        }

        DebugLog.Write($"TabButton_Click activating tab: {tab.DisplayTitle}, IsActive(before)={tab.IsActive}");
        viewModel.ActivateTab(tab);
        DebugLog.Write($"TabButton_Click completed: {tab.DisplayTitle}, IsActive(after)={tab.IsActive}");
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
