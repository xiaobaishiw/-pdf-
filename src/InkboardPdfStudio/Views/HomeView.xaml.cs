using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views;

public partial class HomeView : UserControl
{
    private RecentFilesWindow? _recentFilesWindow;

    public HomeView()
    {
        InitializeComponent();
    }

    private void OpenRecentFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_recentFilesWindow is { IsVisible: true } window)
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }

            window.Activate();
            window.Focus();
            return;
        }

        var owner = Window.GetWindow(this);
        _recentFilesWindow = new RecentFilesWindow
        {
            Owner = owner,
            DataContext = owner?.DataContext,
        };
        _recentFilesWindow.Closed += RecentFilesWindow_Closed;
        _recentFilesWindow.Show();
    }

    private void RecentFilesWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is RecentFilesWindow window)
        {
            window.Closed -= RecentFilesWindow_Closed;
        }

        _recentFilesWindow = null;
    }

    private void RecentFileMoreButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is { } contextMenu)
        {
            contextMenu.PlacementTarget = button;
            contextMenu.IsOpen = true;
        }
    }

    private void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not HomeViewModel viewModel)
        {
            return;
        }

        var dialog = RenameFolderDialog.Create(
            Window.GetWindow(this),
            "新建文件夹",
            "将在当前层级创建一个文件夹。");
        if (dialog.ShowDialog() == true)
        {
            RunFolderOperation(() => viewModel.CreateFolder(dialog.FolderName));
        }
    }

    private void FolderMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is { } contextMenu)
        {
            contextMenu.PlacementTarget = button;
            contextMenu.IsOpen = true;
        }
    }

    private void OpenFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            viewModel.EnterFolderCommand.Execute(folder);
        }
    }

    private void CreateChildFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            return;
        }

        var dialog = FolderDialog.CreateNameDialog(
            Window.GetWindow(this),
            "新建子文件夹",
            FormattableString.Invariant($"将在“{folder.Title}”中创建子文件夹。"));
        if (dialog.ShowDialog() == true)
        {
            RunFolderOperation(() => viewModel.CreateChildFolder(folder, dialog.FolderName));
        }
    }

    private void RenameFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            return;
        }

        var dialog = RenameFolderDialog.Create(
            Window.GetWindow(this),
            "重命名文件夹",
            "文件夹内的 PDF、白板和颜色标记会一起保留。",
            folder.Title);
        if (dialog.ShowDialog() == true)
        {
            RunFolderOperation(() => viewModel.RenameFolder(folder, dialog.FolderName));
        }
    }

    private void FolderCardColorMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            return;
        }

        var dialog = CardColorDialog.Create(
            Window.GetWindow(this),
            "设置文件夹卡片颜色",
            FormattableString.Invariant($"选择“{folder.Title}”在首页显示的卡片颜色。"),
            folder.ColorHex,
            DocumentLibraryService.DefaultFolderColor,
            initialTextColor: folder.TextColorHex,
            allowTextColor: true);
        if (dialog.ShowDialog() == true)
        {
            RunFolderOperation(() =>
            {
                viewModel.SetFolderColor(folder, dialog.SelectedColorHex);
                viewModel.SetFolderTextColor(folder, dialog.SelectedTextColorHex);
            });
        }
    }

    private void MoveFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            return;
        }

        // 对话框构造/显示也纳入兜底：XAML 解析等任何异常都以错误提示呈现，不闪退。
        RunFolderOperation(() =>
        {
            var targets = viewModel.GetMoveTargets(folder);
            var breadcrumb = viewModel.GetCurrentBreadcrumb();
            var dialog = MoveFolderDialog.Create(
                Window.GetWindow(this),
                folder.Title,
                breadcrumb,
                targets,
                createFolderCallback: (parentPath, folderName) => viewModel.CreateChildFolderAndReturn(parentPath, folderName));
            if (dialog.ShowDialog() == true && dialog.SelectedTarget is { } target)
            {
                viewModel.MoveFolder(folder, target, dialog.NavigateToTarget);
            }
        });
    }

    private void RevealFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            viewModel.OpenFolderLocation(folder);
        }
    }

    private void DeleteFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetFolderContext(sender, out var viewModel, out var folder))
        {
            return;
        }

        var confirmation = MessageBox.Show(
            Window.GetWindow(this),
            FormattableString.Invariant($"确定删除空文件夹“{folder.Title}”？\n非空文件夹不会被删除。"),
            "删除文件夹",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation == MessageBoxResult.Yes)
        {
            RunFolderOperation(() => viewModel.DeleteEmptyFolder(folder));
        }
    }

    private void DocumentMoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is { } contextMenu)
        {
            contextMenu.PlacementTarget = button;
            contextMenu.IsOpen = true;
        }
    }

    private void OpenDocumentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetDocumentContext(sender, out _, out var shell, out var document))
        {
            shell.OpenEditorCommand.Execute(document.FilePath);
        }
    }

    private void RenameDocumentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetDocumentContext(sender, out _, out var shell, out var document))
        {
            return;
        }

        var dialog = RenameFolderDialog.Create(
            Window.GetWindow(this),
            "重命名文件",
            "请输入新文件名；文件类型将保持不变。",
            document.Title);
        if (dialog.ShowDialog() == true)
        {
            RunDocumentOperation(() => shell.RenameLibraryDocument(document, dialog.FolderName));
        }
    }

    private void MoveDocumentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetDocumentContext(sender, out var home, out var shell, out var document))
        {
            return;
        }

        RunDocumentOperation(() =>
        {
            var targets = home.GetDocumentMoveTargets(document);
            var breadcrumb = home.GetCurrentBreadcrumb();
            var dialog = MoveFolderDialog.Create(
                Window.GetWindow(this),
                document.Title,
                breadcrumb,
                targets,
                createFolderCallback: (parentPath, folderName) => home.CreateChildFolderAndReturn(parentPath, folderName));
            if (dialog.ShowDialog() == true && dialog.SelectedTarget is { } target)
            {
                home.MoveDocument(document, target, dialog.NavigateToTarget);
            }
        });
    }

    private void DocumentCardColorMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetDocumentContext(sender, out var home, out _, out var document))
        {
            return;
        }

        var dialog = CardColorDialog.Create(
            Window.GetWindow(this),
            "设置文件卡片背景色",
            FormattableString.Invariant($"选择“{document.Title}”在文件夹中的卡片颜色。"),
            document.CardColorHex,
            DocumentLibraryService.DefaultDocumentCardColor);
        if (dialog.ShowDialog() == true)
        {
            RunDocumentOperation(() => home.SetDocumentCardColor(document, dialog.SelectedColorHex));
        }
    }

    private void RevealDocumentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (TryGetDocumentContext(sender, out var home, out _, out var document))
        {
            home.OpenDocumentLocation(document);
        }
    }

    private void DeleteDocumentMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetDocumentContext(sender, out _, out var shell, out var document))
        {
            return;
        }

        var confirmation = MessageBox.Show(
            Window.GetWindow(this),
            FormattableString.Invariant($"确定删除“{document.Title}”？\n此操作无法撤销。"),
            "删除文件",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirmation == MessageBoxResult.Yes)
        {
            RunDocumentOperation(() => shell.DeleteLibraryDocument(document));
        }
    }

    private bool TryGetFolderContext(object sender, out HomeViewModel viewModel, out FolderCardItem folder)
    {
        viewModel = DataContext as HomeViewModel ?? null!;
        folder = (sender as FrameworkElement)?.DataContext as FolderCardItem ?? null!;
        return viewModel is not null && folder is not null;
    }

    private bool TryGetDocumentContext(object sender, out HomeViewModel home, out MainWindowViewModel shell, out DocumentCardItem document)
    {
        home = DataContext as HomeViewModel ?? null!;
        shell = Window.GetWindow(this)?.DataContext as MainWindowViewModel ?? null!;
        document = (sender as FrameworkElement)?.DataContext as DocumentCardItem ?? null!;
        return home is not null && shell is not null && document is not null;
    }

    private void RunFolderOperation(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                exception.Message,
                "文件夹操作未完成",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void RunDocumentOperation(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                exception.Message,
                "文件操作未完成",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }
}
