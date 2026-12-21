using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class StudyPanel
{
    public static readonly RoutedCommand ShowNotes = new(nameof(ShowNotes), typeof(StudyPanel));
    private CancellationTokenSource? _reviewLoad;
    private EditorViewModel.ReviewBrowser? _browser;
    private ReviewCollection? _review;
    private ReviewItem[] _filtered = [];
    internal Task ActiveNotes { get; private set; } = Task.CompletedTask;

    internal void OpenNotes(PdfWorkspace workspace)
    {
        if (!Attach(workspace)) return;
        NotesTab.IsChecked = true;
        ShowReview();
    }

    private void SwitchNotes(object sender, RoutedEventArgs e) => ShowReview();

    private void ShowReview()
    {
        if (_editor == null) return;
        if (_round != null) { LocateCurrent(); return; }
        if (_pickerSource != null) { QuestionList.Focus(); return; }
        ResetResults();
        StopContents();
        SearchBody.Visibility = ContentsBody.Visibility = Visibility.Collapsed;
        ReviewBody.Visibility = Visibility.Visible;
        if (_browser == null)
        {
            _browser = new(_editor, includeAreaCandidates: true);
            _editor.ReviewContentChanged += ReviewChanged;
            _editor.AgainPreferenceChanged += RefreshAgainSettings;
        }
        RefreshReview(0);
        NoteQuery.Focus();
    }

    private void StopReview()
    {
        CloseRound(resumeList: false);
        if (_editor != null)
        {
            _editor.ReviewContentChanged -= ReviewChanged;
            _editor.AgainPreferenceChanged -= RefreshAgainSettings;
        }
        _reviewLoad?.Cancel();
        CloseHandout(false);
        _reviewLoad = null;
        _review = null;
        _browser = null;
        ResetReviewPages();
        ResetAreas();
        ResetAgain();
        _filtered = [];
        Notes.ItemsSource = null;
        ReviewStep.Visibility = Visibility.Collapsed;
        _host?.ClearReviewCue();
        ReviewBody.Visibility = Visibility.Collapsed;
        ReviewStatus.Text = ReviewHint.Text = "";
        UpdateReviewActions();
    }

    private void ReviewChanged(object? sender, EventArgs e) => RefreshReview(300);

    private void RefreshReview(int delay)
    {
        if (_browser == null || NotesTab.IsChecked != true) return;
        _reviewLoad?.Cancel();
        ActiveNotes = LoadNotesAsync(delay, _browser);
    }

    private async Task LoadNotesAsync(int delay, EditorViewModel.ReviewBrowser browser)
    {
        using var request = new CancellationTokenSource();
        _reviewLoad = request;
        if (_manualQuestions != null || _pickerSource != null)
        {
            CloseHandout(false);
            _editor?.Notice("重点已更新，已收起出题选项。请重新核对并挑题。");
        }
        RefreshRoundControls();
        _host?.ClearReviewCue();
        UpdateReviewActions();
        try
        {
            if (delay > 0) await Task.Delay(delay, request.Token);
            if (_reviewLoad != request) return;
            ReviewStatus.Text = "正在整理重点…";
            var result = await browser.ReadAsync(request.Token);
            if (_reviewLoad != request || browser != _browser) return;
            if (result == null || !browser.Current)
            {
                FailReview("页面已变化，请重新打开重点。");
                return;
            }
            var again = await browser.IndexAgainAsync(result, request.Token);
            if (_reviewLoad != request || browser != _browser || !browser.Current) return;
            _review = result;
            _againIndex = again;
            RefreshAgain();
            ListNotes();
            if (_batch is { } batch)
            {
                // Answers remove learned items from the queue immediately.
                // Validate against the whole document so this cannot end the
                // active round when a later pen stroke refreshes the list.
                var match = await browser.CheckBatchAsync(batch, result.Items.ToArray(), request.Token);
                if (_reviewLoad != request || browser != _browser || _batch != batch) return;
                // Do not call ShowItem here. Writing must not recenter the page,
                // reset a long note's scroll position, or steal pen focus.
                if (match != null && browser.Current && _host?.HasReviewOrigin == true &&
                    (_recall == null || match.Links.All(pair => pair.Key.Mask?.SameAs(pair.Value.Mask) == true)))
                    _liveBatch = match;
                else if (CloseRound(resumeList: false))
                    _editor?.Notice(UpdatedRoundNotice);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_reviewLoad == request) FailReview("暂时无法读取重点，请重新打开。");
        }
        finally
        {
            if (_reviewLoad == request)
            {
                _reviewLoad = null;
                RefreshRoundControls();
                UpdateReviewActions();
            }
        }
    }

    private void FailReview(string message)
    {
        CloseRound(resumeList: false);
        _review = null;
        ResetAreas();
        ResetAgain();
        _filtered = [];
        Notes.ItemsSource = null;
        ReviewStep.Visibility = Visibility.Collapsed;
        _host?.ClearReviewCue();
        ReviewStatus.Text = "";
        ReviewHint.Text = message;
    }

    private void ResetAreas()
    {
        WithAreas.Visibility = Visibility.Collapsed;
        WithAreas.IsChecked = false;
    }

    private void ToggleReviewPages(object sender, RoutedEventArgs e)
    {
        if (ReviewPageBar.Visibility == Visibility.Visible)
        {
            ResetReviewPages();
            NoteQuery.Focus();
            return;
        }
        ReviewPageBar.Visibility = Visibility.Visible;
        ChooseReviewPages.Content = "不限页";
        ChooseReviewPages.ToolTip = "清除页码限制，保留其他筛选";
        AutomationProperties.SetName(ChooseReviewPages, "清除页码筛选");
        PinReviewPage(sender, e);
    }

    private void ResetReviewPages()
    {
        ReviewPageBar.Visibility = Visibility.Collapsed;
        ChooseReviewPages.Content = "页码";
        ChooseReviewPages.ToolTip = "只看当前页，或输入页码范围，如 2，4-6";
        AutomationProperties.SetName(ChooseReviewPages, "按页码筛选重点");
        // Clearing an already empty field does not raise TextChanged.
        if (ReviewPageQuery.Text.Length == 0) ListNotes();
        else ReviewPageQuery.Clear();
    }

    private void PinReviewPage(object sender, RoutedEventArgs e)
    {
        if (_editor == null) return;
        ReviewPageQuery.Text = _editor.CurrentPageNumber.ToString();
        ReviewPageQuery.Focus();
        ReviewPageQuery.SelectAll();
    }

    private void FilterNotes(object sender, TextChangedEventArgs e) => ListNotes();
    private void ApplyScope(object sender, RoutedEventArgs e) => ListNotes();

    private void ListNotes()
    {
        if (_review == null) return;
        var query = PageTextSearch.Normalize(NoteQuery.Text.Trim());
        var scoped = ReviewPageBar.Visibility == Visibility.Visible;
        var maxPage = _editor?.TotalPages ?? 0;
        (int First, int Last)[] intervals = [];
        if (scoped)
        {
            try { intervals = EditorViewModel.ParsePageIntervals(ReviewPageQuery.Text, maxPage); }
            catch (FormatException) { } // A partial range must never select the whole document.
        }
        bool IncludesPage(int number)
        {
            if (!scoped) return true;
            foreach (var (first, last) in intervals)
                if (number >= first && number <= last) return true;
            return false;
        }
        var numeric = int.TryParse(query, out var page) && !scoped;
        ReviewKind? kind = Marks.IsChecked == true ? ReviewKind.Mark :
            Comments.IsChecked == true ? ReviewKind.Comment : Ink.IsChecked == true ? ReviewKind.Ink : null;
        var onlyAgain = OnlyAgain.IsChecked == true;
        // Keep the full index, including rectangles, for bookmark identity.
        // In the bookmark-only view the explicit flag alone determines inclusion.
        var areas = _review.Items.Count(item => item.IsArea);
        WithAreas.Visibility = areas > 0 && !onlyAgain ? Visibility.Visible : Visibility.Collapsed;
        WithAreas.Content = $"用矩形出题  ·  {areas} 处";
        var include = WithAreas.IsChecked == true;
        _filtered = _review.Items.Where(item => IncludesPage(item.PageNumber) &&
            (onlyAgain ? ReviewFlags?.Contains(item) == true : include || !item.IsArea) &&
            (!kind.HasValue || item.Kind == kind) &&
            (query.Length == 0 || numeric && item.PageNumber == page ||
             PageTextSearch.Normalize(item.Label + item.DisplayText).Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        _host?.ClearReviewCue();
        _rebindingNotes = true;
        try { Notes.ItemsSource = _filtered; }
        finally { _rebindingNotes = false; }
        _reviewPages = _filtered.Select(x => x.PageNumber).Distinct().Count();
        _reviewStrokes = _filtered.Sum(x => (long)x.Strokes);
        UpdateReviewStatus();
        UpdateReviewActions();
        ReviewHint.Text = scoped && intervals.Length == 0
            ? $"请输入 1 至 {maxPage} 之间的页码。多页用逗号分隔，连续页用短横线连接。"
            : _filtered.Length > 0 ? "" : _review.Items.Count == 0
            ? "没有找到标记、批注或笔迹。可给文字加高亮，或用「形状」画矩形框住想练习的区域。"
            : onlyAgain && ReviewFlags?.Count == 0 ? "再看清单已空。取消勾选「再看清单」即可查看其他重点。"
            : onlyAgain ? "再看清单中没有匹配项。试试其他关键词，或切换到「全部」。"
            : !include && areas > 0 && (areas == _review.Items.Count || query.Contains("矩形"))
                ? "勾选「用矩形出题」即可练习框内的图、公式或手写内容，不需要识别文字。"
            : scoped ? "这些页没有匹配的重点。可更换页码，或点「不限页」查看其他页。"
            : "没有匹配的重点。试试其他关键词，或切换到「全部」。";
    }

    private int _reviewPages;
    private long _reviewStrokes;
    private bool _rebindingNotes;

    internal bool ShowingNotes => IsVisible && NotesTab.IsChecked == true && _browser != null;

    private void UpdateReviewStatus()
    {
        var count = _filtered.Length;
        ReviewStep.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        var where = Notes.SelectedIndex >= 0 ? $"{Notes.SelectedIndex + 1}/{count}" : $"{count} 条";
        ReviewStatus.Text = $"{_reviewPages} 页  ·  {where}" + (_reviewStrokes > 0 ? $"  ·  {_reviewStrokes} 笔" : "") +
            (_review is { Unavailable: > 0 } or { Limited: true } ? "  ·  部分内容未读出" : "");
    }

    private void PriorNote(object sender, RoutedEventArgs e) => NavigateNote(true);
    private void FollowingNote(object sender, RoutedEventArgs e) => NavigateNote(false);

    internal void NavigateNote(bool previous)
    {
        if (_round != null) { LocateCurrent(); return; }
        if (!ShowingNotes || _pickerSource != null || _filtered.Length == 0 || _reviewLoad != null) return;
        if (_browser?.Current != true) { RefreshReview(0); return; }
        var current = Notes.SelectedIndex;
        var next = previous ? current <= 0 ? _filtered.Length - 1 : current - 1 : (current + 1) % _filtered.Length;
        if (current == next) JumpToNote(_filtered[next]);
        else Notes.SelectedIndex = next;
        Notes.ScrollIntoView(_filtered[next]);
    }

    private void JumpToNote(ReviewItem item)
    {
        if (_browser?.Current == true) _host?.JumpToPage(item.PageNumber, item.Fraction, centered: true, cue: item);
        else RefreshReview(0);
    }

    private void ChooseNote(object sender, SelectionChangedEventArgs e)
    {
        if (_rebindingNotes || Notes.SelectedItem is not ReviewItem item) return;
        UpdateReviewStatus();
        JumpToNote(item);
    }

    private void RepeatNote(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element && !OnReviewFlag(element) &&
            ItemsControl.ContainerFromElement(Notes, element) is ListBoxItem { IsSelected: true, DataContext: ReviewItem item })
            JumpToNote(item);
    }

    private void NoteQueryKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _filtered.Length == 0) return;
        NavigateNote(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void NotesKey(object sender, KeyEventArgs e)
    {
        if (Notes.SelectedItem is not ReviewItem item) return;
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleReviewFlag(item);
        }
        else if (e.Key == Key.Enter)
        {
            JumpToNote(item);
            e.Handled = true;
        }
    }
}
