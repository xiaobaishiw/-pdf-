using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.ViewModels;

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
        if (Editor?.IsPageOperationInProgress == true)
        {
            return;
        }

        if (sender is Border border)
        {
            _dragStartPoint = e.GetPosition(null);
            _dragSource = border;
        }
    }

    private void ThumbCard_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (Editor?.IsPageOperationInProgress == true ||
            e.LeftButton != MouseButtonState.Pressed ||
            _dragSource is null)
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
        for (var i = 0; i < ThumbnailGrid.Items.Count; i++)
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
        if (Editor?.IsPageOperationInProgress == true ||
            !e.Data.GetDataPresent(typeof(PageManagerItemViewModel)))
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

    // insertionIndex is the gap in the original list. Removing the source
    // closes one gap when dragging toward the end of the document.
    internal static int DropPage(int sourcePage, int insertionIndex, int count)
    {
        if (sourcePage < 1 || sourcePage > count || insertionIndex < 0 || insertionIndex > count)
            return 0;
        return insertionIndex >= sourcePage ? insertionIndex : insertionIndex + 1;
    }

    private async void ThumbnailGrid_PreviewDrop(object sender, DragEventArgs e)
    {
        ClearInsertionIndicator();

        if (Editor is not { HasDocument: true } editor || editor.IsPageOperationInProgress)
        {
            e.Handled = true;
            return;
        }

        if (!e.Data.GetDataPresent(typeof(PageManagerItemViewModel)) ||
            e.Data.GetData(typeof(PageManagerItemViewModel)) is not PageManagerItemViewModel sourceItem)
        {
            e.Handled = true;
            return;
        }

        var mousePos = e.GetPosition(ThumbnailGrid);
        var container = GetItemContainerAt(mousePos);
        var insertionIndex = container != null
            ? GetInsertionIndex(container, mousePos)
            : editor.PageManagerItems.Count;

        var targetPage = DropPage(sourceItem.PageNumber,insertionIndex,editor.PageManagerItems.Count);
        if (targetPage == 0 || targetPage == sourceItem.PageNumber ||
            !editor.PageManagerItems.Contains(sourceItem))
        {
            e.Handled = true;
            return;
        }

        try
        {
            await editor.MovePageTransactionalAsync(sourceItem.PageNumber, targetPage);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"移动页面失败。{ex.Message}", "页面管理", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        e.Handled = true;
    }

    private PageManagerItemViewModel? GetClickedItem(object sender)
    {
        if (sender is MenuItem menuItem &&
            menuItem.Parent is ContextMenu contextMenu &&
            contextMenu.PlacementTarget is Border border)
        {
            if (border.DataContext is PageManagerItemViewModel item && Editor?.PageManagerItems.Contains(item) == true)
                return item;
        }

        return null;
    }

    private void CopyPage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || Editor.IsPageOperationInProgress)
        {
            return;
        }

        var item = GetClickedItem(sender);
        if (item is not null)
        {
            Editor.CopiedPageNumber = item.PageNumber;
        }
    }

    private async void PastePage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is not { HasDocument: true } editor || editor.IsPageOperationInProgress)
        {
            return;
        }

        var targetItem = GetClickedItem(sender);
        if (targetItem is null)
        {
            return;
        }

        string? tempPath = null;
        try
        {
            var afterPage = targetItem.PageNumber;
            var isCopy = editor.CopiedPageNumber > 0 && editor.CopiedPageNumber <= editor.TotalPages;
            if (isCopy)
            {
                await editor.CopyPageTransactionalAsync(editor.CopiedPageNumber, afterPage);
                return;
            }

            var clipboardImage = Clipboard.GetImage();
            if (clipboardImage is null)
            {
                return;
            }

            tempPath = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"inkboard-page-image-{Guid.NewGuid():N}.png");
            using (var stream = new System.IO.FileStream(tempPath, System.IO.FileMode.CreateNew))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(clipboardImage));
                encoder.Save(stream);
            }

            await editor.InsertImagePageTransactionalAsync(afterPage, tempPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"粘贴页面失败。{ex.Message}", "页面管理", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    private async void DeletePage_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is not { HasDocument: true } editor || editor.IsPageOperationInProgress)
        {
            return;
        }

        var item = GetClickedItem(sender);
        if (item is null)
        {
            return;
        }

        if (editor.TotalPages <= 1)
        {
            MessageBox.Show("文档至少要保留一页。", "页面管理", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            await editor.DeletePageTransactionalAsync(item.PageNumber);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"删除页面失败。{ex.Message}", "页面管理", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void TryDeleteTempFile(string? tempPath)
    {
        if (string.IsNullOrWhiteSpace(tempPath))
        {
            return;
        }

        try
        {
            if (System.IO.File.Exists(tempPath))
            {
                System.IO.File.Delete(tempPath);
            }
        }
        catch
        {
            // Best-effort cleanup only.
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
