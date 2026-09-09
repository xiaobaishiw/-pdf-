using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class WhiteMarginOverlay : UserControl
{
    public static readonly DependencyProperty EditorProperty =
        DependencyProperty.Register(nameof(Editor), typeof(EditorViewModel), typeof(WhiteMarginOverlay));

    public WhiteMarginOverlay()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                MarginSizeBox.Focus();
                MarginSizeBox.SelectAll();
                UpdatePreview();
            }
        };
    }

    public EditorViewModel? Editor
    {
        get => (EditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        if (_isApplying || Editor is null || !Editor.IsPdfDocument || !Editor.HasDocument)
        {
            return;
        }

        if (!TryGetMarginSize(out var marginSize))
        {
            ValidationText.Text = "请输入 1–2000 之间的白边大小（PDF 点）。";
            ValidationText.Visibility = Visibility.Visible;
            MarginSizeBox.Focus();
            MarginSizeBox.SelectAll();
            return;
        }

        var direction = GetSelectedDirection();
        var color = GetSelectedColor();
        var applyToAll = ScopeAll.IsChecked == true;

        try
        {
            SetApplyingState(true, applyToAll ? "正在处理全部页面…" : "正在处理当前页面…");
            await Dispatcher.Yield(DispatcherPriority.Background);
            await Editor.AddWhiteMarginAsync(marginSize, direction, color, applyToAll);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"增加白边失败：{ex.Message}", "增加白边", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetApplyingState(false, string.Empty);
        }
    }

    private bool _isApplying;

    public bool IsOperationInProgress => _isApplying;

    private bool TryGetMarginSize(out double marginSize)
    {
        var text = MarginSizeBox.Text.Trim();
        return (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out marginSize) ||
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out marginSize)) &&
               double.IsFinite(marginSize) &&
               marginSize >= 1 &&
               marginSize <= 2000;
    }

    private void SetApplyingState(bool isApplying, string status)
    {
        _isApplying = isApplying;
        ContentGrid.IsEnabled = !isApplying;
        BtnApply.IsEnabled = !isApplying;
        CloseButton.IsEnabled = !isApplying;
        BusyPanel.Visibility = isApplying ? Visibility.Visible : Visibility.Collapsed;
        BusyText.Text = status;
    }

    private void MarginSizeBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        ValidationText.Visibility = Visibility.Collapsed;
        UpdatePreview();
    }

    private void Option_OnChecked(object sender, RoutedEventArgs e)
    {
        if (IsInitialized)
        {
            UpdatePreview();
        }
    }

    private void PresetButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value })
        {
            MarginSizeBox.Text = value;
            MarginSizeBox.Focus();
            MarginSizeBox.SelectAll();
        }
    }

    private void UpdatePreview()
    {
        var margin = TryGetMarginSize(out var value) ? Math.Clamp(value / 10, 6, 34) : 10;
        var direction = GetSelectedDirection();
        var color = new SolidColorBrush(GetSelectedColor());
        PreviewPage.Margin = direction switch
        {
            "left" => new Thickness(margin, 0, 0, 0),
            "right" => new Thickness(0, 0, margin, 0),
            "top" => new Thickness(0, margin, 0, 0),
            _ => new Thickness(0, 0, 0, margin),
        };
        PreviewSurface.BorderBrush = color;
        PreviewSurface.BorderThickness = direction switch
        {
            "left" => new Thickness(margin, 0, 0, 0),
            "right" => new Thickness(0, 0, margin, 0),
            "top" => new Thickness(0, margin, 0, 0),
            _ => new Thickness(0, 0, 0, margin),
        };
    }

    private void UserControl_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_isApplying)
        {
            BtnApply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            e.Handled = true;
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
