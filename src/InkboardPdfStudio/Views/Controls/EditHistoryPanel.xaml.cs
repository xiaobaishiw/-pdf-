using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class EditHistoryPanel : UserControl
{
    internal event Action<int?>? Chosen;
    private event Action? Requested;

    internal EditHistoryPanel(EditHistoryList history)
    {
        InitializeComponent();
        Steps.ItemsSource = history.Steps;
        Steps.SelectedIndex = history.Position;
        Progress.Text = $"本次打开 · {history.Position} / {history.Steps.Count - 1} 步";
        Hint.Text = history.Steps.Count == 1
            ? "暂无可撤回的操作。编辑记录只保留到关闭文档。"
            : "点选可恢复。重新编辑会清除后续记录。";
        Loaded += (_, _) =>
        {
            Steps.ScrollIntoView(Steps.SelectedItem);
            Steps.UpdateLayout();
            if (Steps.ItemContainerGenerator.ContainerFromIndex(history.Position) is ListBoxItem row)
                row.Focus();
        };
    }

    internal static void Show(object sender)
    {
        if (sender is not Button { DataContext: EditorViewModel editor } button ||
            editor.ReadHistory() is not { } history) return;
        var editorInput = Keyboard.FocusedElement as RichTextBox;
        var panel = new EditHistoryPanel(history) { DataContext = editor };
        if (editor.CanShowLocalVersions)
        {
            panel.LocalButton.Visibility = Visibility.Visible;
            if (history.Steps.Count == 1) panel.Hint.Text = "本次打开后还没有编辑操作。";
        }
        var popup = new Popup
        {
            PlacementTarget = button, Placement = PlacementMode.Bottom,
            HorizontalOffset = -8, StaysOpen = false, AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade, Child = panel
        };
        void Close(object? _, RoutedEventArgs args) => popup.IsOpen = false;
        void Changed(object _, DependencyPropertyChangedEventArgs args) => popup.IsOpen = false;
        button.Unloaded += Close;
        button.DataContextChanged += Changed;
        panel.Requested += () =>
        {
            popup.IsOpen = false;
            if (button.DataContext == editor) LocalVersionsPanel.Manage.Execute(null, button);
        };
        panel.Chosen += index =>
        {
            if (!popup.IsOpen) return;
            popup.IsOpen = false;
            if (button.DataContext != editor) return;
            if (index.HasValue) editor.GoToHistory(history, index.Value);
            if (editorInput is { IsVisible: true, IsEnabled: true }) editorInput.Focus();
        };
        popup.Closed += (_, _) =>
        {
            button.Unloaded -= Close;
            button.DataContextChanged -= Changed;
        };
        popup.IsOpen = true;
    }

    private void ChooseStep(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(Steps, source) is not ListBoxItem { IsSelected: true, DataContext: EditHistoryItem item }) return;
        e.Handled = true;
        Chosen?.Invoke(item.Index);
    }

    private void ManageVersions(object sender, RoutedEventArgs e) => Requested?.Invoke();

    private void PanelKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Chosen?.Invoke(null);
        else if (Steps.IsKeyboardFocusWithin && e.Key is Key.Return or Key.Space && Steps.SelectedItem is EditHistoryItem item)
            Chosen?.Invoke(item.Index);
        else return;
        e.Handled = true;
    }
}
