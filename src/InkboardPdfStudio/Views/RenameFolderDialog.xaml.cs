using System.Windows;

namespace InkboardPdfStudio.Views;

public partial class RenameFolderDialog : Window
{
    private RenameFolderDialog()
    {
        InitializeComponent();
    }

    public string FolderName => NameTextBox.Text.Trim();

    public static RenameFolderDialog Create(Window? owner, string title, string description, string initialName = "")
    {
        var dialog = new RenameFolderDialog
        {
            Owner = owner,
            Title = title,
        };
        dialog.TitleText.Text = title;
        dialog.DescriptionText.Text = description;
        dialog.NameTextBox.Text = initialName;
        dialog.NameTextBox.SelectAll();
        dialog.Loaded += (_, _) => dialog.NameTextBox.Focus();
        return dialog;
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(FolderName))
        {
            ErrorText.Text = "请输入文件夹名称。";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }
}
