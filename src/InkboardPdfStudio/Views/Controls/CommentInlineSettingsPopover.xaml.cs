using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class CommentInlineSettingsPopover : UserControl
{
    public CommentInlineSettingsPopover()
    {
        InitializeComponent();
    }

    private void Popover_Loaded(object sender, RoutedEventArgs e)
    {
        var dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var window = Window.GetWindow(this);
        var windowDpi = window is null ? double.NaN : VisualTreeHelper.GetDpi(window).DpiScaleX;
        DebugLog.Write(
            $"[CommentPopup] popover loaded: dataContext={DataContext?.GetType().Name ?? "null"}; " +
            $"activeComment={(DataContext as EditorViewModel)?.ActiveComment?.Id ?? "none"}; " +
            $"text={(DataContext as EditorViewModel)?.ActiveComment?.Text?.Length ?? 0} chars; " +
            $"enabled={IsEnabled}; visible={IsVisible}; hitTest={IsHitTestVisible}; " +
            $"dpi={dpiScale:0.##}; windowDpi={windowDpi:0.##}; " +
            $"size={ActualWidth:0}x{ActualHeight:0}; window={(window is null ? "none" : "hosted")}");

        FocusCommentEditor();
    }

    /// <summary>
    /// Focuses the text box so typing works immediately after the panel opens. Called by
    /// the hosts every time the panel becomes visible; the Loaded event only fires once.
    /// </summary>
    public void FocusCommentEditor()
    {
        DebugLog.Write(
            $"[CommentPopup] focus editor: visible={IsVisible}; activeComment={(DataContext as EditorViewModel)?.ActiveComment?.Id ?? "none"}");

        if (!IsVisible ||
            DataContext is not EditorViewModel editor ||
            editor.ActiveComment?.IsTextComment != true ||
            !CommentTextEditor.IsEnabled)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (!IsVisible || !CommentTextEditor.IsEnabled)
                {
                    return;
                }

                CommentTextEditor.Focus();
                CommentTextEditor.CaretIndex = CommentTextEditor.Text.Length;
            }),
            System.Windows.Threading.DispatcherPriority.Input);
    }

    private void Popover_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not EditorViewModel editor)
        {
            return;
        }

        if (e.Key == Key.Escape ||
            (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            editor.CloseInlineCommentSettings();
            e.Handled = true;
        }
    }

    private void ColorPresetButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not EditorViewModel)
        {
            DebugLog.Write($"[CommentPopup] color click ignored: dataContext={DataContext?.GetType().Name ?? "null"}");
            return;
        }

        if (DataContext is not EditorViewModel editor ||
            editor.ActiveComment is null ||
            sender is not Button button ||
            button.Tag is not string tag)
        {
            return;
        }

        var separator = tag.IndexOf(':');
        if (separator <= 0 || separator == tag.Length - 1 ||
            ColorConverter.ConvertFromString(tag[(separator + 1)..]) is not Color color)
        {
            return;
        }

        switch (tag[..separator])
        {
            case "Marker":
                editor.ActiveComment.MarkerColor = color;
                break;
            case "Border":
                editor.ActiveComment.BorderColor = color;
                break;
            case "Fill":
                editor.ActiveComment.FillColor = color;
                break;
            case "Text":
                editor.ActiveComment.TextColor = color;
                break;
        }

        e.Handled = true;
    }

    // Diagnostics only: proves whether mouse input actually reaches the popup content.
    private void Popover_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as FrameworkElement;
        DebugLog.Write(
            $"[CommentPopup] click received: source={source?.GetType().Name ?? "?"}{(string.IsNullOrEmpty(source?.Name) ? string.Empty : "#" + source!.Name)}; " +
            $"dataContext={DataContext?.GetType().Name ?? "null"}");
    }
}
