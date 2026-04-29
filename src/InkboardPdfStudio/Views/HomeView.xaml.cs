using System.Windows.Controls;

namespace InkboardPdfStudio.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
    }

    private void RecentFileMoreButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is { } contextMenu)
        {
            contextMenu.PlacementTarget = button;
            contextMenu.IsOpen = true;
        }
    }
}
