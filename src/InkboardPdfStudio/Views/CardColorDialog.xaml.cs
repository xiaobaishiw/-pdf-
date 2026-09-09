using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InkboardPdfStudio.Views;

public partial class CardColorDialog : Window
{
    private const string DefaultDocumentColor = "#FFFFFF";
    private string _defaultColor = DefaultDocumentColor;

    private CardColorDialog()
    {
        InitializeComponent();
    }

    public string SelectedColorHex { get; private set; } = DefaultDocumentColor;

    public static CardColorDialog Create(Window? owner, string title, string description, string initialColor, string defaultColor)
    {
        var dialog = new CardColorDialog
        {
            Owner = owner,
            Title = title,
            _defaultColor = defaultColor.ToUpperInvariant(),
            SelectedColorHex = string.IsNullOrWhiteSpace(initialColor) ? defaultColor.ToUpperInvariant() : initialColor.ToUpperInvariant(),
        };
        dialog.HeadingText.Text = title;
        dialog.DescriptionText.Text = description;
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

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void UpdateSelection()
    {
        foreach (var button in PalettePanel.Children.OfType<Button>())
        {
            var isSelected = button.Tag is string color && string.Equals(color, SelectedColorHex, StringComparison.OrdinalIgnoreCase);
            button.BorderBrush = isSelected ? new SolidColorBrush(Color.FromRgb(31, 62, 98)) : Brushes.Transparent;
            button.BorderThickness = isSelected ? new Thickness(3) : new Thickness(2);
        }
    }
}
