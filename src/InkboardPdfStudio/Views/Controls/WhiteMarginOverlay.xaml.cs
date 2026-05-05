using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class WhiteMarginOverlay : UserControl
{
    public static readonly DependencyProperty EditorProperty =
        DependencyProperty.Register(nameof(Editor), typeof(EditorViewModel), typeof(WhiteMarginOverlay));

    public WhiteMarginOverlay()
    {
        InitializeComponent();
    }

    public EditorViewModel? Editor
    {
        get => (EditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is null || !Editor.HasDocument) return;

        if (!double.TryParse(MarginSizeBox.Text, out var marginSize) || marginSize <= 0)
        {
            MessageBox.Show("请输入有效的白边大小。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var direction = GetSelectedDirection();
        var color = GetSelectedColor();
        var applyToAll = ScopeAll.IsChecked == true;

        try
        {
            Editor.CacheThumbnailPreviews();
            Editor.SaveDocument();

            if (applyToAll)
            {
                Editor.PageOperationService.AddWhiteMarginToAll(Editor.DocumentPath, marginSize, direction, color);
            }
            else
            {
                Editor.PageOperationService.AddWhiteMargin(Editor.DocumentPath, Editor.CurrentPageNumber, marginSize, direction, color);
            }

            await Editor.ReloadAfterPageChange();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"添加白边失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string GetSelectedDirection()
    {
        if (DirLeft.IsChecked == true) return "left";
        if (DirTop.IsChecked == true) return "top";
        if (DirBottom.IsChecked == true) return "bottom";
        return "right";
    }

    private System.Windows.Media.Color GetSelectedColor()
    {
        if (ColorBlack.IsChecked == true) return System.Windows.Media.Color.FromRgb(51, 51, 51);
        if (ColorCream.IsChecked == true) return System.Windows.Media.Color.FromRgb(255, 248, 231);
        if (ColorLightBlue.IsChecked == true) return System.Windows.Media.Color.FromRgb(238, 242, 255);
        return System.Windows.Media.Colors.White;
    }
}
