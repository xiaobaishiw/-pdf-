using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Views.Controls;

// Use reference identity, including for identical marks on the same line.
// SetSelectedItems performs one batched WPF selection without realizing all rows.
public sealed class QuestionListBox : ListBox
{
    internal sealed class Choice(ReviewItem item, int index)
    {
        internal ReviewItem Item { get; } = item;
        public string Heading => Item.Heading;
        public string Preview => Item.IsArea
            ? $"第 {index + 1} 题 · 页面{Position(Item.Fraction)}"
            : Item.Preview;
        public string Description => Heading + "  " + Preview;

        private static string Position(Point p)
        {
            var x = p.X < .33 ? "左" : p.X > .67 ? "右" : "中";
            var y = p.Y < .33 ? "上" : p.Y > .67 ? "下" : "中";
            return (x, y) switch
            {
                ("中", "中") => "中央",
                ("中", _) => y + "方",
                (_, "中") => x + "侧",
                _ => x + y + "方"
            };
        }
    }

    internal void Present(ReviewItem[] allowed, HashSet<ReviewItem>? selected)
    {
        var rows = allowed.Select((item, i) => new Choice(item, i)).ToArray();
        ItemsSource = rows;
        if (selected == null) SelectAll();
        else SetSelectedItems(rows.Where(c => selected.Contains(c.Item)));
        if (rows.Length > 0) ScrollIntoView(rows[0]);
    }

    internal HashSet<ReviewItem> Picked() =>
        new(SelectedItems.Cast<Choice>().Select(row => row.Item), ReferenceEqualityComparer.Instance);
}

public partial class StudyPanel
{
    // Picks are local to one handout panel, never serialised as review flags.
    // Narrow the visible list using identity, preserving original document order.
    private HashSet<ReviewItem>? _manualQuestions;
    private ReviewItem[]? _pickerSource;

    private ReviewItem[] SelectedQuestions(ReviewItem[] eligible) =>
        _manualQuestions == null ? eligible : eligible.Where(_manualQuestions.Contains).ToArray();

    // Both the outer window and EditorLayout route page shortcuts before
    // ListBox sees them. Let WPF handle focus, Space, arrows and button
    // activation; don't edit a page selection left over underneath the list.
    internal bool RouteStudyKey(KeyEventArgs e, ModifierKeys modifiers)
    {
        if (!IsVisible || e.Key == Key.F11) return false;
        var picking = _pickerSource != null;
        if (!picking && e.Key == Key.F3) return false; // Locate the current review item.
        FrameworkElement? surface = picking ? QuestionBody : _round != null ? RoundBody : null;
        if (surface?.IsVisible != true) return false;
        if (e.OriginalSource is Visual source
            ? !ReferenceEquals(surface, source) && !surface.IsAncestorOf(source)
            : !surface.IsKeyboardFocusWithin) return false;

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                if (picking) EndQuestionPicker(true);
                else CloseRound();
            }
        }
        else if (picking && e.Key == Key.A &&
            (modifiers == ModifierKeys.Control || modifiers == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            e.Handled = true;
            if (e.IsRepeat) return true;
            if ((modifiers & ModifierKeys.Shift) == 0) QuestionList.SelectAll();
            else QuestionList.UnselectAll();
        }
        else if (picking && e.Key == Key.Enter && modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (!e.IsRepeat && RecallQuestions.IsEnabled) FinishQuestionPicker(RecallQuestions, e);
        }
        else if (e.Key == Key.Delete || picking && e.Key == Key.Back ||
            modifiers.HasFlag(ModifierKeys.Control) && e.Key is Key.X or Key.V or Key.A or Key.Z or Key.Y)
        {
            e.Handled = true;
        }
        return true;
    }

    private void ShowQuestionPicker(object sender, RoutedEventArgs e)
    {
        if (_reviewLoad != null || _browser?.Current != true || _pickerSource != null ||
            _editor is not { IsExporting: false, IsSaving: false, IsOcrBusy: false }) return;
        if (sender == PickForReview)
        {
            if (!PickForReview.IsVisible || !PickForReview.IsEnabled) return;
        }
        else if (!HandoutOptions.IsVisible || ExerciseMode.IsChecked != true) return;
        var allowed = _filtered.Where(RecallSet.Eligible).ToArray();
        if (allowed.Length == 0) return;
        _pickerSource = _filtered;
        ReviewBody.Visibility = Visibility.Collapsed;
        QuestionBody.Visibility = Visibility.Visible;
        QuestionList.Present(allowed, _manualQuestions);
        UpdatePickCount();
        QuestionList.Focus();
    }

    private void PickSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePickCount();

    private void UpdatePickCount()
    {
        if (_pickerSource == null) return;
        var n = QuestionList.SelectedItems.Count;
        var max = QuestionList.Items.Count;
        QuestionCount.Text = $"已选 {n} / {max} 题";
        SelectAllQuestions.IsEnabled = n < max;
        ClearQuestions.IsEnabled = ApplyQuestions.IsEnabled = RecallQuestions.IsEnabled = n > 0;
    }

    private void SelectQuestions(object sender, RoutedEventArgs e)
    {
        if (sender == SelectAllQuestions) QuestionList.SelectAll();
        else QuestionList.UnselectAll();
    }

    private void VisitQuestion(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_pickerSource == _filtered && sender is Button { DataContext: QuestionListBox.Choice row })
            JumpToNote(row.Item);
    }

    private void FinishQuestionPicker(object sender, RoutedEventArgs e)
    {
        if (_pickerSource == null) return;
        var practice = sender == RecallQuestions;
        if (sender == ApplyQuestions || practice)
        {
            if (_pickerSource != _filtered || _browser?.Current != true || _reviewLoad != null)
            {
                EndQuestionPicker(true);
                _editor?.Notice("重点已更新，请核对列表后重新挑题。");
                return;
            }
            var items = QuestionList.Picked();
            if (items.Count == 0) return;
            _manualQuestions = items;
        }
        // Capture this exact intersection before moving focus. The regular
        // self-test continues to operate on the full filtered list.
        var active = practice ? SelectedQuestions(_filtered) : null;
        var showOptions = HandoutOptions.Visibility != Visibility.Visible && (sender == ApplyQuestions || practice);
        EndQuestionPicker(!showOptions);
        if (showOptions) ShowHandoutOptions(true);
        if (active is { Length: > 0 }) StartReviewRound(active);
    }

    private void EndQuestionPicker(bool focus)
    {
        if (_pickerSource == null) return;
        _pickerSource = null;
        QuestionList.ItemsSource = null;
        QuestionBody.Visibility = Visibility.Collapsed;
        ReviewBody.Visibility = Visibility.Visible;
        if (!focus) return;
        if (HandoutOptions.Visibility == Visibility.Visible)
        {
            UpdateHandoutPages();
            ChooseQuestions.Focus();
        }
        else PickForReview.Focus();
    }

    private void RefreshQuestionChoice(bool practice, int eligible)
    {
        var manual = _manualQuestions != null;
        ChooseQuestions.Visibility = practice && (eligible > 1 || manual && eligible > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        ChooseQuestions.Content = manual ? "改选" : "挑题";
        AutomationProperties.SetName(ChooseQuestions, manual ? "修改本次出题范围" : "挑选本次练习题");
    }
}
