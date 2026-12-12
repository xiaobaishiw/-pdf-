using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class ToolSettingsPopover : UserControl
{
    public static readonly DependencyProperty EditorViewModelProperty =
        DependencyProperty.Register(
            nameof(EditorViewModel),
            typeof(EditorViewModel),
            typeof(ToolSettingsPopover),
            new PropertyMetadata(null));

    public ToolSettingsPopover()
    {
        InitializeComponent();
    }

    public EditorViewModel? EditorViewModel
    {
        get => (EditorViewModel?)GetValue(EditorViewModelProperty);
        set => SetValue(EditorViewModelProperty, value);
    }

    private void ColorPaletteHost_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not EditorToolSettingsViewModel settings ||
            sender is not FrameworkElement palette ||
            palette.ActualWidth <= 0 ||
            palette.ActualHeight <= 0)
        {
            return;
        }

        var point = e.GetPosition(palette);
        var normalizedX = Math.Clamp(point.X / palette.ActualWidth, 0, 1);
        var normalizedY = Math.Clamp(point.Y / palette.ActualHeight, 0, 1);

        var hue = normalizedX * 360.0;
        var saturation = 1.0 - Math.Min(0.92, normalizedY * 0.35);
        var value = 1.0 - (normalizedY * 0.82);

        var color = ColorFromHsv(hue, saturation, value);
        settings.Red = color.R;
        settings.Green = color.G;
        settings.Blue = color.B;
    }

    private static Color ColorFromHsv(double hue, double saturation, double value)
    {
        hue = (hue % 360 + 360) % 360;
        saturation = Math.Clamp(saturation, 0, 1);
        value = Math.Clamp(value, 0, 1);

        if (saturation <= 0)
        {
            var channel = (byte)Math.Round(value * 255);
            return Color.FromRgb(channel, channel, channel);
        }

        var sector = hue / 60.0;
        var sectorIndex = (int)Math.Floor(sector);
        var fractional = sector - sectorIndex;

        var p = value * (1 - saturation);
        var q = value * (1 - saturation * fractional);
        var t = value * (1 - saturation * (1 - fractional));

        (double r, double g, double b) = sectorIndex switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };

        return Color.FromRgb(
            (byte)Math.Round(r * 255),
            (byte)Math.Round(g * 255),
            (byte)Math.Round(b * 255));
    }

    private void ColorSlotButton_OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element ||
            element.DataContext is not ColorSlotViewModel slot ||
            EditorViewModel?.EditColorSlotCommand is null)
        {
            return;
        }

        if (EditorViewModel.EditColorSlotCommand.CanExecute(slot))
        {
            EditorViewModel.EditColorSlotCommand.Execute(slot);
            e.Handled = true;
        }
    }

    private void ColorSlotButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element ||
            element.DataContext is not ColorSlotViewModel slot ||
            EditorViewModel?.SelectColorSlotCommand is null)
        {
            return;
        }

        if (EditorViewModel.SelectColorSlotCommand.CanExecute(slot))
        {
            EditorViewModel.SelectColorSlotCommand.Execute(slot);
            e.Handled = true;
        }
    }

    private void CommentColorPresetButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not EditorToolSettingsViewModel settings ||
            sender is not FrameworkElement element ||
            element.Tag is not string colorText)
        {
            return;
        }

        try
        {
            var color = (Color)ColorConverter.ConvertFromString(colorText)!;
            if (element.Tag is string tag && tag.StartsWith("#", StringComparison.Ordinal))
            {
                var borderColors = new[] { "#B8C7DB", "#D9A441", "#D96B6B" };
                var textColors = new[] { "#253142", "#3F5B8C", "#8A4B23" };
                if (borderColors.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    settings.CommentBorderColor = color;
                }
                else if (textColors.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    settings.CommentTextColor = color;
                }
                else
                {
                    settings.CommentFillColor = color;
                }
            }

            e.Handled = true;
        }
        catch (FormatException)
        {
        }
    }
}
