using System.Windows;

namespace InkboardPdfStudio.Views;

public partial class NewDocumentDialog : Window
{
    public NewDocumentDialog() => InitializeComponent();

    private void CreateButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
