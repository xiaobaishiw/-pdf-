using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.ViewModels;
using Microsoft.Win32;

namespace InkboardPdfStudio.Views.Controls;

public partial class PageManagerOverlay : UserControl
{
    private Point _dragStartPoint;
    private Border? _dragSource;
    private ContentPresenter? _currentInsertionTarget;

    public static readonly DependencyProperty EditorProperty =
        DependencyProperty.Register(nameof(Editor), typeof(EditorViewModel), typeof(PageManagerOverlay));

    public PageManagerOverlay()
    {
        InitializeComponent();
    }

    public EditorViewModel? Editor
    {
        get => (EditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void ThumbCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border border)
        {
            _dragStartPoint = e.GetPosition(null);
            _dragSource = border;
        }
    }

    private void ThumbCard_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragSource is null)
        {
            return;
        }

        var currentPosition = e.GetPosition(null);
        var diff = currentPosition - _dragStartPoint;

        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (_dragSource.DataContext is not PageManagerItemViewModel item)
        {
            return;
        }

        var data = new DataObject(typeof(PageManagerItemViewModel), item);
        DragDrop.DoDragDrop(_dragSource, data, DragDropEffects.Move);
        ClearInsertionIndicator();
        _dragSource = null;
    }

    private void ThumbCard_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragSource = null;
    }

    private ContentPresenter? GetItemContainerAt(Point position)
    {
        for (int i = 0; i < ThumbnailGrid.Items.Count; i++)
        {
            var container = ThumbnailGrid.ItemContainerGenerator.ContainerFromIndex(i) as ContentPresenter;
            if (container != null && container.IsVisible)
            {
                var topLeft = container.TransformToAncestor(ThumbnailGrid).Transform(new Point(0, 0));
                var containerRect = new Rect(topLeft, new Size(container.ActualWidth, container.ActualHeight));
                if (containerRect.Contains(position))
                {
                    return container;
                }
            }
        }
        return null;
    }

    private void ShowInsertionIndicator(ContentPresenter container, Point mousePos)
    {
        ClearInsertionIndicator();
        _currentInsertionTarget = container;

        var topLeft = container.TransformToAncestor(ThumbnailGrid).Transform(new Point(0, 0));
        var insertBefore = mousePos.X < topLeft.X + container.ActualWidth / 2;
        InsertionAdorner.ShowAdorner(container, insertBefore);
    }

    private void ClearInsertionIndicator()
    {
        if (_currentInsertionTarget != null)
        {
            InsertionAdorner.RemoveAdorner(_currentInsertionTarget);
            _currentInsertionTarget = null;
        }
    }

    private int GetInsertionIndex(ContentPresenter container, Point mousePos)
    {
        var index = ThumbnailGrid.ItemContainerGenerator.IndexFromContainer(container);
        var topLeft = container.TransformToAncestor(ThumbnailGrid).Transform(new Point(0, 0));
        if (mousePos.X >= topLeft.X + container.ActualWidth / 2)
        {
            index++;
        }
        return index;
    }

    private void ThumbnailGrid_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(PageManagerItemViewModel)))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        var mousePos = e.GetPosition(ThumbnailGrid);
        var container = GetItemContainerAt(mousePos);
        if (container != null)
        {
            ShowInsertionIndicator(container, mousePos);
        }
        else
        {
            ClearInsertionIndicator();
        }
    }

    private void ThumbnailGrid_PreviewDragLeave(object sender, DragEventArgs e)
    {
        ClearInsertionIndicator();
    }

    private async void ThumbnailGrid_PreviewDrop(object sender, DragEventArgs e)
    {
        ClearInsertionIndicator();

        if (Editor is null || !Editor.HasDocument) return;

        if (!e.Data.GetDataPresent(typeof(PageManagerItemViewModel))) return;
        if (e.Data.GetData(typeof(PageManagerItemViewModel)) is not PageManagerItemViewModel sourceItem) return;

        var mousePos = e.GetPosition(ThumbnailGrid);
        var container = GetItemContainerAt(mousePos);

        int insertionIndex;
        if (container != null)
        {
            insertionIndex = GetInsertionIndex(container, mousePos);
        }
        else
        {
            // Dropped outside any item — insert at end
            insertionIndex = Editor.PageManagerItems.Count;
        }

        var sourceIndex = sourceItem.PageNumber - 1; // 0-based
        if (sourceIndex == insertionIndex || sourceIndex + 1 == insertionIndex)
        {
            e.Handled = true;
            return; // Dropped at same position
        }

        // Calculate target page number for iText (1-based)
        var pageCount = Editor.PageManagerItems.Count;
        var targetPage = Math.Min(insertionIndex + 1, pageCount);

        try
        {
            var fromPage = sourceItem.PageNumber;
            Editor.CacheThumbnailPreviews();
            Editor.RemapPageData(p =>
            {
                if (fromPage < targetPage)
                {
                    if (p > fromPage && p <= targetPage) return p - 1;
                    if (p == fromPage) return targetPage;
                }
                else if (fromPage > targetPage)
                {
                    if (p >= targetPage && p < fromPage) return p + 1;
                    if (p == fromPage) return targetPage;
                }
                return p;
            });
            Editor.SaveDocument();
            Editor.PageOperationService.MovePage(Editor.DocumentPath, fromPage, targetPage);
            await Editor.ReloadAfterPageChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"移动页面失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        e.Handled = true;
    }

    private PageManagerItemViewModel? GetClickedItem(object sender)
    {
        if (sender is MenuItem menuItem &&
            menuItem.Parent is ContextMenu contextMenu &&
            contextMenu.PlacementTarget is Border border)
        {
            return border.DataContext as PageManagerItemViewModel;
        }

        return null;
    }

    private void CopyPage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null) return;
        var item = GetClickedItem(sender);
        if (item is not null)
        {
            Editor.CopiedPageNumber = item.PageNumber;
        }
    }

    private async void PastePage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;
        var targetItem = GetClickedItem(sender);
        if (targetItem is null) return;

        try
        {
            var afterPage = targetItem.PageNumber;
            var isCopy = Editor.CopiedPageNumber > 0 && Editor.CopiedPageNumber <= Editor.TotalPages;
            Editor.CacheThumbnailPreviews();
            if (isCopy)
            {
                Editor.RemapPageData(p => p > afterPage ? p + 1 : p);
            }

            Editor.SaveDocument();

            if (isCopy)
            {
                Editor.PageOperationService.CopyPage(Editor.DocumentPath, Editor.CopiedPageNumber, afterPage);
            }
            else
            {
                // Try to get image from clipboard
                var clipboardImage = Clipboard.GetImage();
                if (clipboardImage is not null)
                {
                    var tempPath = System.IO.Path.GetTempFileName() + ".png";
                    using (var stream = new System.IO.FileStream(tempPath, System.IO.FileMode.Create))
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(clipboardImage));
                        encoder.Save(stream);
                    }

                    Editor.PageOperationService.InsertPageFromImage(Editor.DocumentPath, afterPage, tempPath);
                    System.IO.File.Delete(tempPath);
                }
            }

            await Editor.ReloadAfterPageChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"粘贴页面失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DeletePage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;
        var item = GetClickedItem(sender);
        if (item is null) return;

        if (Editor.TotalPages <= 1)
        {
            MessageBox.Show("文档至少需要一页。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var deletedPage = item.PageNumber;
            Editor.CacheThumbnailPreviews();
            Editor.RemapPageData(p => p > deletedPage ? p - 1 : (p == deletedPage ? -1 : p));
            Editor.SaveDocument();
            Editor.PageOperationService.DeletePage(Editor.DocumentPath, deletedPage);
            await Editor.ReloadAfterPageChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"删除页面失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public class PageManagerItemViewModel : InkboardPdfStudio.Infrastructure.ObservableObject
{
    private int _pageNumber;
    private ImageSource? _previewImage;

    public PageManagerItemViewModel(int pageNumber)
    {
        PageNumber = pageNumber;
    }

    public int PageNumber
    {
        get => _pageNumber;
        set => SetProperty(ref _pageNumber, value);
    }

    public ImageSource? PreviewImage
    {
        get => _previewImage;
        set => SetProperty(ref _previewImage, value);
    }
}
