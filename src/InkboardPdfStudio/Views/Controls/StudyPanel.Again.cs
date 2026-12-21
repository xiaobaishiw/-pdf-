using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Views.Controls;

public sealed class ReviewFlagConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type type, object parameter, CultureInfo culture) =>
        values.Length == 2 && values[1] is IReadOnlySet<object> selected && selected.Contains(values[0]) ? "True" : "False";

    public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class StudyPanel
{
    public static readonly DependencyProperty ReviewFlagsProperty = DependencyProperty.Register(
        nameof(ReviewFlags), typeof(IReadOnlySet<object>), typeof(StudyPanel));
    public IReadOnlySet<object>? ReviewFlags => (IReadOnlySet<object>?)GetValue(ReviewFlagsProperty);
    private ReviewAgainIndex? _againIndex;

    private void ResetAgain()
    {
        _againIndex = null;
        ClearValue(ReviewFlagsProperty);
        OnlyAgain.IsChecked = false;
        AgainOptions.Visibility = AgainBar.Visibility = Visibility.Collapsed;
    }

    private void RefreshAgain()
    {
        if (_againIndex == null) return;
        var selected = _againIndex.Selected();
        SetValue(ReviewFlagsProperty, selected);
        var list = _againIndex.List;
        var restore = list.CanRestore;
        var active = OnlyAgain.IsChecked == true;
        AgainBar.Visibility = _review?.Items.Count > 0 || active || restore ? Visibility.Visible : Visibility.Collapsed;
        OnlyAgain.Content = $"再看清单  ·  {selected.Count}";
        OnlyAgain.IsEnabled = active || selected.Count > 0;
        OnlyAgain.Opacity = OnlyAgain.IsEnabled ? 1 : .7;
        RefreshAgainSettings();
        OnlyAgain.ToolTip = selected.Count > 0 || active
            ? "只显示已加入清单的重点，可继续按关键词和类型筛选。"
            : "点重点右侧的书签，或复习时点「再看」加入清单。";
        ClearAgain.Visibility = restore || list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearAgain.Content = restore ? "恢复清单" : selected.Count > 0 ? "清空" : "清理旧项";
        var changed = list.Count - selected.Count;
        ClearAgain.ToolTip = restore ? "撤回上一次清空操作" :
            (changed > 0 ? $"另有 {changed} 条重点已变化，未沿用旧标记。" : "") +
            "清空本文档的再看清单，包括当前筛选之外的内容。可恢复。";
    }

    private bool _refreshingPreference;

    private void RefreshAgainSettings(object? sender = null, EventArgs? e = null)
    {
        if (_editor is not { } editor || _againIndex == null) return;
        _refreshingPreference = true;
        try
        {
            AgainOptions.Visibility = AgainBar.Visibility == Visibility.Visible ||
                editor.AgainStatus.Length > 0 || editor.RememberAgain ? Visibility.Visible : Visibility.Collapsed;
            KeepAgain.IsChecked = editor.RememberAgain;
            KeepAgain.IsEnabled = editor.CanRememberAgain;
            KeepAgain.Opacity = KeepAgain.IsEnabled ? 1 : .7;
            KeepAgain.ToolTip = !editor.CanRememberAgain ? "需使用本机可编辑的 PDF。历史版本和示例文档仅限本次使用。" :
                "在此 Windows 账户下加密保存 30 天，只记录条目标识。勾选后会更新旧记录。取消勾选时删除本机记录，保留本次清单。";
            AgainHint.Text = editor.AgainStatus;
            AgainHint.Visibility = AgainHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ForgetOldAgain.Visibility = editor.HasOldAgainRecord && editor.CanRememberAgain && !editor.RememberAgain
                ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _refreshingPreference = false; }
    }

    private async void KeepAgainChanged(object sender, RoutedEventArgs e)
    {
        if (_refreshingPreference || _editor == null || _againIndex == null) return;
        var editor = _editor;
        await editor.SetRememberAgainAsync(KeepAgain.IsChecked == true);
        if (_editor == editor) RefreshAgainSettings();
    }

    private async void RemoveOldAgain(object sender, RoutedEventArgs e)
    {
        if (_editor is not { HasOldAgainRecord: true } editor) return;
        await editor.SetRememberAgainAsync(false);
        if (_editor == editor) RefreshAgainSettings();
    }

    private static bool OnReviewFlag(DependencyObject child)
    {
        for (var node = child; node is Visual && node is not ListBoxItem; node = VisualTreeHelper.GetParent(node))
            if (node is Button) return true;
        return false;
    }

    private void ToggleReviewFlag(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ReviewItem item }) ToggleReviewFlag(item);
        e.Handled = true;
    }

    private void ToggleReviewFlag(ReviewItem item)
    {
        if (_againIndex == null || _reviewLoad != null || _browser?.Current != true || _round != null ||
            !Array.Exists(_filtered, row => ReferenceEquals(item, row))) return;
        _againIndex.Set(item, !_againIndex.Contains(item));
        RefreshAgain();
        if (OnlyAgain.IsChecked == true)
        {
            var old = Notes.SelectedIndex;
            var selection = Notes.SelectedItem;
            ListNotes();
            // Removing a bookmark must not jump to a different page.
            if (old >= 0 && _filtered.Length > 0)
            {
                _rebindingNotes = true;
                var keep = Array.FindIndex(_filtered, row => ReferenceEquals(row, selection));
                try { Notes.SelectedIndex = keep >= 0 ? keep : Math.Min(old, _filtered.Length - 1); }
                finally { _rebindingNotes = false; }
                UpdateReviewStatus();
            }
        }
    }

    private void ClearOrRestoreAgain(object sender, RoutedEventArgs e)
    {
        if (_againIndex == null || _reviewLoad != null || _browser?.Current != true || _round != null) return;
        _againIndex.List.ClearOrRestore();
        RefreshAgain();
        if (OnlyAgain.IsChecked == true) ListNotes();
    }
}
