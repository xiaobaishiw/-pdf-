using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;
using Microsoft.Win32;

namespace InkboardPdfStudio.Views.Controls;

public partial class AddPageOverlay : UserControl
{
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
        if (Editor is null || !Editor.HasDocument) return;
        var pageWidth = Editor.CurrentPageLayoutWidth;
        var pageHeight = Editor.CurrentPageLayoutHeight;
        await InsertAndReload(afterPage: Editor.CurrentPageNumber,
            () => Editor.PageOperationService.CopyPage(Editor.DocumentPath, Editor.CurrentPageNumber, Editor.CurrentPageNumber));
    }

    private async void BtnBlankPage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;
        var pageWidth = Editor.CurrentPageLayoutWidth;
        var pageHeight = Editor.CurrentPageLayoutHeight;
        await InsertAndReload(afterPage: Editor.CurrentPageNumber,
            () => Editor.PageOperationService.InsertBlankPage(Editor.DocumentPath, Editor.CurrentPageNumber, pageWidth, pageHeight));
    }

    private async void BtnNarrowRuled_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;
        var pageWidth = Editor.CurrentPageLayoutWidth;
        var pageHeight = Editor.CurrentPageLayoutHeight;
        await InsertAndReload(afterPage: Editor.CurrentPageNumber,
            () => Editor.PageOperationService.InsertLinedPage(Editor.DocumentPath, Editor.CurrentPageNumber, pageWidth, pageHeight, 30));
    }

    private async void BtnWideRuled_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;
        var pageWidth = Editor.CurrentPageLayoutWidth;
        var pageHeight = Editor.CurrentPageLayoutHeight;
        await InsertAndReload(afterPage: Editor.CurrentPageNumber,
            () => Editor.PageOperationService.InsertLinedPage(Editor.DocumentPath, Editor.CurrentPageNumber, pageWidth, pageHeight, 50));
    }

    private async void BtnFromFile_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;

        var dialog = new OpenFileDialog
        {
            Title = "选择图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        await InsertAndReload(afterPage: Editor.CurrentPageNumber,
            () => Editor.PageOperationService.InsertPageFromImage(Editor.DocumentPath, Editor.CurrentPageNumber, dialog.FileName));
    }

    private async System.Threading.Tasks.Task InsertAndReload(int afterPage, Action insertAction)
    {
        if (Editor is null) return;

        try
        {
            Editor.CacheThumbnailPreviews();
            Editor.RemapPageData(p => p > afterPage ? p + 1 : p);
            Editor.SaveDocument();
            insertAction();
            await Editor.ReloadAfterPageChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"插入页面失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
