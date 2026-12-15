using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfEditBar : UserControl
{
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(nameof(Surface),
        typeof(PdfEditSurface), typeof(PdfEditBar), new PropertyMetadata(null, SurfaceChanged));
    public PdfEditSurface? Surface { get => (PdfEditSurface?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    private bool _sync;
    private EditorViewModel? Editor => DataContext as EditorViewModel;

    public PdfEditBar()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateWidth();
        FormatControls.IsVisibleChanged += (_, _) => UpdateWidth();
        Family.ItemsSource = PdfEditFonts.Available;
        SizeField.ItemsSource = new double[] { 6, 8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 42, 48, 56, 64, 72, 96 };
    }

    private async void ReadImages(object sender, RoutedEventArgs e)
    {
        if (Editor != null) await Editor.ReadEditPageAsync();
    }

    private void UpdateWidth()
    {
        var formatting = FormatControls.IsVisible;
        Hint.Visibility = formatting && ActualWidth < 1070 ? Visibility.Collapsed : Visibility.Visible;
        AddButton.Visibility = AddSeparator.Visibility = formatting && ActualWidth < 880
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (PdfEditBar)d;
        if (e.OldValue is PdfEditSurface old) old.StyleChanged -= bar.DisplayStyle;
        if (e.NewValue is PdfEditSurface surface)
        {
            surface.StyleChanged += bar.DisplayStyle;
            bar.DisplayStyle(null, EventArgs.Empty);
        }
    }

    private void DisplayStyle(object? sender, EventArgs e)
    {
        if (Surface == null || _sync) return;
        _sync = true;
        var style = Surface.CaretStyle;
        Family.SelectedItem = style.Family;
        if (!SizeField.IsKeyboardFocusWithin) SizeField.Text = style.Size.ToString("0.##", CultureInfo.CurrentCulture);
        Ink.Background = new SolidColorBrush(style.Foreground);
        Paper.Background = new SolidColorBrush(style.Background);
        if (style.Background.A == 0) PaperLabel.SetResourceReference(ForegroundProperty, "AppTextBrush");
        else PaperLabel.Foreground = Brushes.Black;
        var active = TryFindResource("AppSoftBlueBrush") as Brush;
        Bold.Background = style.Bold ? active : Brushes.Transparent;
        Italic.Background = style.Italic ? active : Brushes.Transparent;
        Underline.Background = style.Underline ? active : Brushes.Transparent;
        _sync = false;
    }

    private void FamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && Family.SelectedItem is string name)
            Surface?.Format(TextElement.FontFamilyProperty, new FontFamily(name));
    }

    private void SizeChangedByUser(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && SizeField.IsDropDownOpen && SizeField.SelectedItem is double number)
            Surface?.Format(TextElement.FontSizeProperty, number);
    }

    private void CommitSize(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_sync && !SizeField.IsKeyboardFocusWithin && !SizeField.IsDropDownOpen) ReadSize();
    }

    private void SizeKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ReadSize();
    }

    private void ReadSize()
    {
        if (Surface is not { } target || Editor?.HasTextDraft != true) return;
        if (double.TryParse(SizeField.Text, out var value) && value is >= 1 and <= 512)
        {
            if (Math.Abs(target.CaretStyle.Size - value) > .001)
                target.Format(TextElement.FontSizeProperty, value);
        }
        else
        {
            SizeField.Text = target.CaretStyle.Size.ToString("0.##", CultureInfo.CurrentCulture);
            Editor.Notice("请输入 1 到 512 之间的字号");
        }
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && Enum.TryParse<Key>(b.Tag as string, out var key)) Surface?.Toggle(key);
    }

    private void OpenColor(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var paper = button.Tag as string == "paper";
        var property = paper ? TextElement.BackgroundProperty : TextElement.ForegroundProperty;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top };
        string[] names = paper ? ["无背景", "黄色", "绿色", "蓝色", "粉色", "紫色", "浅灰"] :
            ["黑色", "深灰", "蓝色", "绿色", "红色", "紫色", "白色"];
        string[] colors = paper ? ["#00FFFFFF", "#FFF0A1", "#BDF1D4", "#C3E4FF", "#FFD3DF", "#E1D3FF", "#E8EBEF"] :
            ["#000000", "#374151", "#205DCC", "#077856", "#CC3636", "#7644BA", "#FFFFFF"];
        for (var i = 0; i < names.Length; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            var action = new MenuItem
            {
                Header = names[i],
                Icon = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(3),
                    Background = brush,
                    BorderBrush = Brushes.Silver,
                    BorderThickness = new Thickness(.7)
                }
            };
            action.Click += (_, _) => Surface?.Format(property, brush);
            menu.Items.Add(action);
        }
        menu.IsOpen = true;
    }

    private void Add(object sender, RoutedEventArgs e) => Editor?.BeginAddText();
    private void Cancel(object sender, RoutedEventArgs e) => Editor?.CancelEditStep();
    private async void Apply(object sender, RoutedEventArgs e) { if (Editor is { } vm) await vm.ApplyEditAsync(); }
    private async void Delete(object sender, RoutedEventArgs e) { if (Editor is { } vm) await vm.DeleteEditAsync(); }
    private async void Finish(object sender, RoutedEventArgs e)
    {
        if (Editor is { } vm && (!vm.HasDraftChanges || await vm.ApplyEditAsync())) vm.FinishEditing();
    }
}
