using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;
using Microsoft.Win32;

namespace InkboardPdfStudio.Views.Controls;

public partial class AddPageOverlay : UserControl
{
    private bool _isBusy;

    public bool IsOperationInProgress => _isBusy;

    public static readonly DependencyProperty EditorProperty =
        DependencyProperty.Register(nameof(Editor), typeof(EditorViewModel), typeof(AddPageOverlay));

    public AddPageOverlay()
    {
        InitializeComponent();
    }

    public EditorViewModel? Editor
    {
        get => (EditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    public ImageSource? CurrentPageThumbnail
    {
        get => (ImageSource?)GetValue(CurrentPageThumbnailProperty);
        set => SetValue(CurrentPageThumbnailProperty, value);
    }

    public static readonly DependencyProperty CurrentPageThumbnailProperty =
        DependencyProperty.Register(nameof(CurrentPageThumbnail), typeof(ImageSource), typeof(AddPageOverlay));

    private async void BtnCurrentPage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var documentPath = editor.DocumentPath;
        var currentPage = editor.CurrentPageNumber;
        await InsertAndReload(editor, afterPage: currentPage,
            () => editor.PageOperationService.CopyPage(documentPath, currentPage, currentPage));
    }

    private async void BtnBlankPage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var documentPath = editor.DocumentPath;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor, afterPage: currentPage,
            () => editor.PageOperationService.InsertBlankPage(documentPath, currentPage, pageWidth, pageHeight));
    }

    private async void BtnNarrowRuled_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var documentPath = editor.DocumentPath;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor, afterPage: currentPage,
            () => editor.PageOperationService.InsertLinedPage(documentPath, currentPage, pageWidth, pageHeight, 30));
    }

    private async void BtnWideRuled_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var documentPath = editor.DocumentPath;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor, afterPage: currentPage,
            () => editor.PageOperationService.InsertLinedPage(documentPath, currentPage, pageWidth, pageHeight, 50));
    }

    private async void BtnFromFile_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;

        var dialog = new OpenFileDialog
        {
            Title = "选择图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        var documentPath = editor.DocumentPath;
        var currentPage = editor.CurrentPageNumber;
        await InsertAndReload(editor, afterPage: currentPage,
            () => editor.PageOperationService.InsertPageFromImage(documentPath, currentPage, dialog.FileName));
    }

    private async System.Threading.Tasks.Task InsertAndReload(
        EditorViewModel editor,
        int afterPage,
        Action insertAction)
    {
        if (_isBusy) return;

        _isBusy = true;
        SetBusyState(true);
        var documentPath = editor.DocumentPath;
        string? backupPath = null;
        HandwritingDocumentState? originalState = null;
        var mutationStarted = false;

        try
        {
            editor.SaveDocument();
            originalState = editor.CaptureCurrentHandwritingDocumentState();
            backupPath = CreateBackupPath(documentPath);
            File.Copy(documentPath, backupPath, overwrite: false);

            editor.CacheThumbnailPreviews();
            mutationStarted = true;
            editor.RemapPageData(p => p > afterPage ? p + 1 : p);
            editor.SaveDocument();
            await System.Threading.Tasks.Task.Run(insertAction);
            await editor.ReloadAfterPageChange();
            editor.CloseAllPopups();
        }
        catch (Exception ex)
        {
            var rollback = await TryRollbackAsync(
                editor,
                documentPath,
                backupPath,
                originalState,
                mutationStarted);
            DebugLog.WriteException("Insert page failed", ex);
            if (rollback.Error is not null)
            {
                DebugLog.WriteException("Insert page rollback failed", rollback.Error);
            }

            var recoveryMessage = rollback switch
            {
                { Attempted: false } => "文档尚未发生更改。",
                { Succeeded: true } => "原 PDF 和批注内容已恢复。",
                _ => "自动恢复未完全成功，请先关闭文档并检查原文件。",
            };
            MessageBox.Show(
                $"插入页面失败：{ex.Message}\n\n{recoveryMessage}",
                "插入失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            DeleteBackupFile(backupPath);
            _isBusy = false;
            SetBusyState(false);
        }
    }

    private static string CreateBackupPath(string documentPath)
    {
        var fullPath = Path.GetFullPath(documentPath);
        var directory = Path.GetDirectoryName(fullPath) ?? Path.GetTempPath();
        return Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.add-page.backup");
    }

    private static async System.Threading.Tasks.Task<(bool Attempted, bool Succeeded, Exception? Error)>
        TryRollbackAsync(
            EditorViewModel editor,
            string documentPath,
            string? backupPath,
            HandwritingDocumentState? originalState,
            bool mutationStarted)
    {
        if (!mutationStarted)
        {
            return (false, true, null);
        }

        try
        {
            if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
            {
                throw new FileNotFoundException("找不到插页操作的恢复备份。", backupPath);
            }

            if (originalState is null)
            {
                throw new InvalidOperationException("找不到插页前的批注状态。");
            }

            File.Copy(backupPath, documentPath, overwrite: true);
            editor.RestoreHandwritingDocumentState(originalState);
            editor.SaveDocument();
            await editor.ReloadAfterPageChange();
            return (true, true, null);
        }
        catch (Exception rollbackException)
        {
            return (true, false, rollbackException);
        }
    }

    private static void DeleteBackupFile(string? backupPath)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
        {
            return;
        }

        try
        {
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }
        }
        catch (Exception cleanupException)
        {
            DebugLog.WriteException("Insert page backup cleanup failed", cleanupException);
        }
    }

    private void SetBusyState(bool isBusy)
    {
        BtnCurrentPage.IsEnabled = !isBusy;
        BtnBlankPage.IsEnabled = !isBusy;
        BtnNarrowRuled.IsEnabled = !isBusy;
        BtnWideRuled.IsEnabled = !isBusy;
        BtnFromFile.IsEnabled = !isBusy;
        CloseButton.IsEnabled = !isBusy;
        OperationProgress.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
    }
}
