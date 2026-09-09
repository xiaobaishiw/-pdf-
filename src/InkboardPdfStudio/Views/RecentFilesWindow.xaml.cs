using System.Windows;
using System.ComponentModel;

namespace InkboardPdfStudio.Views;

public partial class RecentFilesWindow : Window, INotifyPropertyChanged
{
    private bool _isCardView;

    public RecentFilesWindow()
    {
        InitializeComponent();
    }

    public bool IsCardView
    {
        get => _isCardView;
        private set
        {
            if (_isCardView == value)
            {
                return;
            }

            _isCardView = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCardView)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void ListModeButton_Click(object sender, RoutedEventArgs e)
    {
        IsCardView = false;
    }

    private void CardModeButton_Click(object sender, RoutedEventArgs e)
    {
        IsCardView = true;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => Close();

    private void RecentDocumentButton_Click(object sender, RoutedEventArgs e)
        => Close();
}
