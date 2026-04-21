using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace InkboardPdfStudio;

public enum UnsavedChangesChoice
{
    Save,
    Cancel,
    CloseOnly
}

public sealed class UnsavedChangesDialog : Window
{
    public UnsavedChangesDialog(string title, string message, string saveLabel, string cancelLabel, string closeOnlyLabel)
    {
        Title = title;
        Width = 420;
        Height = 230;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.ToolWindow;
        Background = new SolidColorBrush(Color.FromRgb(253, 251, 246));

        var rootBorder = new Border
        {
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(20),
            Background = new SolidColorBrush(Color.FromRgb(253, 251, 246)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(214, 228, 223)),
            BorderThickness = new Thickness(1)
        };

        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 18
        });

        var messageBlock = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 18),
            Foreground = new SolidColorBrush(Color.FromRgb(89, 97, 92))
        };
        Grid.SetRow(messageBlock, 1);
        panel.Children.Add(messageBlock);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        buttons.Children.Add(CreateButton(saveLabel, UnsavedChangesChoice.Save));
        buttons.Children.Add(CreateButton(cancelLabel, UnsavedChangesChoice.Cancel));
        buttons.Children.Add(CreateButton(closeOnlyLabel, UnsavedChangesChoice.CloseOnly));
        Grid.SetRow(buttons, 2);
        panel.Children.Add(buttons);

        rootBorder.Child = panel;
        Content = rootBorder;
    }

    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    private Button CreateButton(string label, UnsavedChangesChoice choice)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(14, 8, 14, 8)
        };

        button.Click += (_, _) =>
        {
            Choice = choice;
            DialogResult = choice != UnsavedChangesChoice.Cancel;
            if (choice == UnsavedChangesChoice.Cancel)
            {
                Close();
            }
        };

        return button;
    }
}
