using System.Windows;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Views;

public partial class FolderDialog : Window
{
    private readonly bool _isMoveDialog;

    private FolderDialog(bool isMoveDialog = false)
    {
        _isMoveDialog = isMoveDialog;
        InitializeComponent();
    }

    public string FolderName => NameTextBox.Text.Trim();
    public FolderMoveTargetItem? SelectedTarget => TargetComboBox.SelectedItem as FolderMoveTargetItem;

    public static FolderDialog CreateNameDialog(Window? owner, string title, string description, string initialName = "")
    {
        var dialog = new FolderDialog
        {
            Owner = owner,
            Title = title,
        };
        dialog.HeadingText.Text = title;
        dialog.DescriptionText.Text = description;
        dialog.NameTextBox.Text = initialName;
        dialog.NameTextBox.SelectAll();
        dialog.Loaded += (_, _) => dialog.NameTextBox.Focus();
        return dialog;
    }

    public static FolderDialog CreateMoveDialog(Window? owner, string title, string description, IReadOnlyList<FolderMoveTargetItem> targets)
    {
        var dialog = new FolderDialog(isMoveDialog: true)
        {
            Owner = owner,
            Title = title,
        };
        dialog.HeadingText.Text = title;
        dialog.DescriptionText.Text = description;
        dialog.NamePanel.Visibility = Visibility.Collapsed;
        dialog.MovePanel.Visibility = Visibility.Visible;
        dialog.TargetComboBox.ItemsSource = targets;
        dialog.TargetComboBox.SelectedIndex = targets.Count > 0 ? 0 : -1;
        dialog.Loaded += (_, _) => dialog.TargetComboBox.Focus();
        return dialog;
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMoveDialog)
        {
            if (SelectedTarget is null)
            {
                MessageBox.Show(this, "请选择目标文件夹。", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }
        else if (string.IsNullOrWhiteSpace(FolderName))
        {
            MessageBox.Show(this, "请输入文件夹名称。", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
    }
}
