using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        var currentPage = editor.CurrentPageNumber;
        await InsertAndReload(editor,
            () => editor.CopyPageTransactionalAsync(currentPage, currentPage));
    }

    private async void BtnBlankPage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor,
            () => editor.InsertBlankPageTransactionalAsync(currentPage, pageWidth, pageHeight));
    }

    private async void BtnNarrowRuled_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor,
            () => editor.InsertLinedPageTransactionalAsync(currentPage, pageWidth, pageHeight, 30));
    }

    private async void BtnWideRuled_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || Editor is not { HasDocument: true } editor) return;
        var currentPage = editor.CurrentPageNumber;
        var pageWidth = editor.CurrentPageLayoutWidth;
        var pageHeight = editor.CurrentPageLayoutHeight;
        await InsertAndReload(editor,
            () => editor.InsertLinedPageTransactionalAsync(currentPage, pageWidth, pageHeight, 50));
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

        var currentPage = editor.CurrentPageNumber;
        await InsertAndReload(editor,
            () => editor.InsertImagePageTransactionalAsync(currentPage, dialog.FileName));
    }

    private async Task InsertAndReload(EditorViewModel editor, Func<Task> insert)
    {
        if (_isBusy || editor.IsPageOperationInProgress) return;
        _isBusy = true;
        SetBusyState(true);
        try
        {
            await insert();
            editor.CloseAllPopups();
        }
        catch (Exception ex)
        {
            DebugLog.WriteException("Insert page failed", ex);
            MessageBox.Show($"插入页面失败。{ex.Message}", "页面操作",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isBusy = false;
            SetBusyState(false);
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
