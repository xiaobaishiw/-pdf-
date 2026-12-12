using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InkboardPdfStudio.Views;

public partial class CardColorDialog : Window
{
    private const string DefaultDocumentColor = "#FFFFFF";
    private const string AutoTextColorTag = "AUTO";
    private string _defaultColor = DefaultDocumentColor;

    private CardColorDialog()
    {
        InitializeComponent();
    }

    /// <summary>选中的卡片背景色（#RRGGBB）。</summary>
    public string SelectedColorHex { get; private set; } = DefaultDocumentColor;

    /// <summary>选中的文字色；null = 自动适配（亮底黑字、暗底白字）。</summary>
    public string? SelectedTextColorHex { get; private set; }

    public static CardColorDialog Create(
        Window? owner,
        string title,
        string description,
        string initialColor,
        string defaultColor,
        string? initialTextColor = null,
        bool allowTextColor = false)
    {
        var dialog = new CardColorDialog
        {
            Owner = owner,
            Title = title,
            _defaultColor = defaultColor.ToUpperInvariant(),
            SelectedColorHex = string.IsNullOrWhiteSpace(initialColor) ? defaultColor.ToUpperInvariant() : initialColor.ToUpperInvariant(),
            SelectedTextColorHex = string.IsNullOrWhiteSpace(initialTextColor) ? null : initialTextColor.ToUpperInvariant(),
        };
        dialog.HeadingText.Text = title;
        dialog.DescriptionText.Text = description;

        if (!allowTextColor)
        {
            dialog.TextColorSection.Visibility = Visibility.Collapsed;
        }

        if (dialog.PalettePanel.Children.OfType<Button>().FirstOrDefault() is { } defaultButton)
        {
            defaultButton.Tag = dialog._defaultColor;
            defaultButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dialog._defaultColor));
        }

        dialog.Loaded += (_, _) => dialog.UpdateSelection();
        return dialog;
    }

    private void ColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string color })
        {
            SelectedColorHex = color.ToUpperInvariant();
            UpdateSelection();
        }
    }

    private void TextColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            SelectedTextColorHex = tag == AutoTextColorTag ? null : tag.ToUpperInvariant();
            UpdateSelection();
        }
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void UpdateSelection()
    {
        var selectedBrush = Application.Current?.TryFindResource("AppInkBrush") as Brush
                            ?? new SolidColorBrush(Color.FromRgb(45, 109, 179));

        foreach (var panel in new[] { PalettePanel, DarkPalettePanel })
        {
            foreach (var button in panel.Children.OfType<Button>())
            {
                var isSelected = button.Tag is string color && string.Equals(color, SelectedColorHex, StringComparison.OrdinalIgnoreCase);
                button.BorderBrush = isSelected ? selectedBrush : Brushes.Transparent;
                button.BorderThickness = isSelected ? new Thickness(3) : new Thickness(2);
            }
        }

        foreach (var button in TextColorPanel.Children.OfType<Button>())
        {
            var isSelected = button.Tag is string tag &&
                             (tag == AutoTextColorTag
                                 ? SelectedTextColorHex is null
                                 : string.Equals(tag, SelectedTextColorHex, StringComparison.OrdinalIgnoreCase));
            button.BorderBrush = isSelected ? selectedBrush : Brushes.Transparent;
            button.BorderThickness = isSelected ? new Thickness(3) : new Thickness(2);
        }
    }
}
