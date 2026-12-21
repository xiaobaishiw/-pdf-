using System.Windows;
using System.Windows.Input;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Views.Controls;

public partial class StudyPanel
{
    private const string UpdatedRoundNotice = "本轮的重点有改动，已返回列表。请核对后再开始。";
    private ReviewRound? _round;
    private RecallSet? _recall;
    private bool _covered;
    private ReviewItem? _lastItem;
    private ReviewBatch? _batch;
    private ReviewBatch.Match? _liveBatch;

    private void RefreshRoundControls()
    {
        if (_round == null) return;
        var ready = _reviewLoad == null && _browser?.Current == true;
        RoundChoices.IsEnabled = ready && !_covered;
        RevealRound.IsEnabled = LocateRound.IsEnabled = RepeatRound.IsEnabled = ready;
        BackRound.IsEnabled = ready && _round.Reviewed > 0;
        RoundUpdate.Text = !ready ? "正在核对重点…" :
            _liveBatch?.Added == true ? "进度已保留，新增内容见列表" : "";
        RoundUpdate.Visibility = RoundUpdate.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartRound(object sender, RoutedEventArgs e) =>
        StartReviewRound(sender == BeginRecall ? _filtered : null);

    private void StartReviewRound(ReviewItem[]? questions)
    {
        if (_round != null || _filtered.Length == 0 || _reviewLoad != null ||
            _browser?.Current != true || _host == null || !ShowingNotes) return;
        var recall = questions == null ? null : new RecallSet(questions);
        var items = recall?.Questions ?? _filtered;
        if (items.Length == 0) return;
        if (!_host.StartReadingRound())
        {
            _editor?.Notice("当前页面还没有就绪，请稍后再开始复习。");
            return;
        }
        try { _batch = _browser.CaptureBatch(items, _review!.Items.Count); }
        catch (Exception)
        {
            _host.FinishReadingRound(false, false);
            _editor?.Notice("无法核对本轮笔迹，请刷新重点后再试。");
            return;
        }
        if (_editor is { IsOcrBusy: false, RecognitionMessage: UpdatedRoundNotice }) _editor.Notice("");
        _recall = recall;
        _round = new ReviewRound(items, _againIndex);
        ReviewBody.Visibility = Visibility.Collapsed;
        RoundBody.Visibility = Visibility.Visible;
        ShowItem();
        if (!_covered) LocateRound.Focus();
    }

    private void ShowItem()
    {
        if (_round is not { } round || _host == null) return;
        var done = round.Complete;
        var position = done ? round.Count : round.Reviewed + 1;
        _covered = _recall != null && !done;
        RoundTitle.Text = (_recall == null ? "" : "自测 · ") + $"第 {round.Pass} 轮" + (done ? "完成" : "");
        RoundIndex.Text = $"{position} / {round.Count}";
        RoundTally.Text = $"已记住 {round.Remembered} 条  ·  再看 {round.Again} 条";
        RoundProgress.Maximum = round.Count;
        RoundProgress.Value = round.Reviewed;
        RefreshRoundControls();
        RoundMarker.Visibility = LocateRound.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        RoundChoices.Visibility = done || _covered ? Visibility.Collapsed : Visibility.Visible;
        RevealRound.Visibility = _covered ? Visibility.Visible : Visibility.Collapsed;
        RepeatRound.Visibility = done && round.Again > 0 ? Visibility.Visible : Visibility.Collapsed;
        RoundScroll.ScrollToTop();
        if (round.Current is not { } item)
        {
            _editor?.DisplayRecall(null);
            _host.ClearReviewCue();
            RepeatRound.Content = $"只复习这 {round.Again} 条";
            RoundHeading.Text = round.Again == 0 ? "全部记住了" : "再巩固一下";
            RoundQuote.Text = round.Again == 0 ? $"本次复习了 {round.Total} 条重点。" :
                $"还有 {round.Again} 条需要再看。下一轮只复习这些内容。";
            RoundDetail.Text = "本次自评仅在复习期间保留。回到起点可恢复开始时的阅读位置。";
            if (round.Again > 0) RepeatRound.Focus();
            else ReturnRound.Focus();
            return;
        }

        _lastItem = item;
        RoundMarker.Background = item.Indicator;
        RoundHeading.Text = item.Heading;
        if (_covered)
        {
            SetCovers(item, false);
            RoundQuote.Text = item.IsArea ? "回想蓝色框里的内容" : "回想蓝色区域的原文";
            RoundDetail.Text = "揭晓原文后再自评。" +
                (_recall!.OnPage(item.PageNumber).Count > 1 ? "\n浅色区域是其他题目。" : "");
            RevealRound.Focus();
        }
        else ShowAnswer(item);
        LocateCurrent();
    }

    private void SetCovers(ReviewItem item, bool revealed)
    {
        if (_editor != null && _recall != null && _batch != null)
            _editor.DisplayRecall(new(_batch.Document, _recall, item, revealed));
    }

    private void RevealClick(object sender, RoutedEventArgs e) => Reveal();

    private void Reveal()
    {
        if (!_covered || _round?.Current is not { } item || _reviewLoad != null ||
            _browser?.Current != true || _host?.HasRoundPlace != true) return;
        _covered = false;
        SetCovers(item, true);
        ShowAnswer(item);
        RoundScroll.ScrollToTop();
        RoundChoices.Visibility = Visibility.Visible;
        RevealRound.Visibility = Visibility.Collapsed;
        RefreshRoundControls();
        LocateRound.Focus();
    }

    private void ShowAnswer(ReviewItem item)
    {
        if (item.IsArea)
        {
            RoundQuote.Text = "请核对框内图文";
            RoundDetail.Text = "对照原页上的图、公式或笔记，再判断是否记住了。";
        }
        else if (item.Kind == ReviewKind.Ink && item.Quote.Length > 0)
        {
            RoundQuote.Text = item.Quote;
            RoundDetail.Text = "摘自荧光笔划过的文字，请对照原页核对。";
        }
        else if (item.Kind == ReviewKind.Ink)
        {
            RoundQuote.Text = $"本轮{item.Label}共 {item.Strokes} 笔。";
            RoundDetail.Text = "对照右侧原页回想笔记内容，再判断是否记住了。";
        }
        else
        {
            RoundQuote.Text = item.Quote.Length > 0 ? item.Quote : item.Text.Length > 0 ? item.Text : "请对照原页复习这处标记。";
            RoundDetail.Text = item.Quote.Length > 0 && item.Text != item.Quote ? item.Text : "";
        }
        if (item.Partial) RoundDetail.Text = (RoundDetail.Text + "\n部分内容未读出，请核对原页。").TrimStart();
        if (_recall != null && item.Mask?.Uncertain == true)
            RoundDetail.Text = ("识别结果中有存疑字，请以原图为准。\n" + RoundDetail.Text).TrimEnd();
    }

    private void LocateCurrent()
    {
        if (_reviewLoad == null && _round?.Current is { } item && _browser?.Current == true && _host is { HasRoundPlace: true })
            _host.JumpToPage(item.PageNumber, _recall == null ? item.Fraction : item.Mask!.Focus,
                centered: true, cue: _covered ? null : item, remember: false);
    }

    private void LocateItem(object sender, RoutedEventArgs e) => LocateCurrent();
    private void PreviousItem(object sender, RoutedEventArgs e) => Advance(round => round.Back());
    private void ChooseAgain(object sender, RoutedEventArgs e) => Answer(true);
    private void ChooseRemember(object sender, RoutedEventArgs e) => Answer(false);
    private void Answer(bool again)
    {
        if (!_covered) Advance(round => round.Answer(again));
    }
    private void RepeatItems(object sender, RoutedEventArgs e) => Advance(round => round.Repeat());

    private void Advance(Func<ReviewRound, bool> step)
    {
        if (_round == null || _reviewLoad != null || _browser?.Current != true || _host?.HasRoundPlace != true) return;
        if (!step(_round)) return;
        ShowItem();
        if (_round is { Complete: false } && !RoundBody.IsKeyboardFocusWithin) LocateRound.Focus();
    }

    private void RoundKey(object sender, KeyEventArgs e)
    {
        if (_round == null || Keyboard.Modifiers != ModifierKeys.None) return;
        if (_covered && e.Key == Key.Space && (e.OriginalSource == RevealRound || e.OriginalSource == LocateRound))
        {
            e.Handled = true;
            if (!e.IsRepeat) Reveal();
        }
        else if (e.Key == Key.Back)
        {
            e.Handled = true;
            if (!e.IsRepeat) Advance(round => round.Back());
        }
        else if (!_round.Complete && e.Key is Key.D1 or Key.NumPad1 or Key.D2 or Key.NumPad2)
        {
            e.Handled = true;
            if (!e.IsRepeat) Answer(e.Key is Key.D1 or Key.NumPad1);
        }
    }

    private void ReturnToOrigin(object sender, RoutedEventArgs e) => CloseRound(restore: true);
    private void ExitRound(object sender, RoutedEventArgs e) => CloseRound();

    internal bool CloseRound(bool restore = false, bool resumeList = true)
    {
        if (_round == null) return false;
        if (_host?.FinishReadingRound(restore, resumeList) != true && restore)
        {
            _editor?.Notice("请先结束当前操作，再回到复习起点。");
            return true;
        }
        if (_lastItem != null && _liveBatch?.Links.TryGetValue(_lastItem, out var current) == true)
            _lastItem = current;
        _editor?.DisplayRecall(null);
        _recall = null;
        _covered = false;
        RevealRound.Visibility = Visibility.Collapsed;
        _round = null;
        _batch = null;
        _liveBatch = null;
        RoundUpdate.Text = "";
        RoundUpdate.Visibility = Visibility.Collapsed;
        RoundBody.Visibility = Visibility.Collapsed;
        RoundMarker.Background = null;
        RoundQuote.Text = RoundHeading.Text = RoundDetail.Text = RoundTally.Text = "";
        ReviewBody.Visibility = Visibility.Visible;
        RefreshAgain();
        if (OnlyAgain.IsChecked == true) ListNotes();
        if (resumeList && _lastItem != null)
        {
            // Reselect by reference without navigating again or consuming
            // a history slot. Equal-looking PDF annotations can be distinct.
            var index = Array.FindIndex(_filtered, i => ReferenceEquals(i, _lastItem));
            if (index >= 0)
            {
                _rebindingNotes = true;
                try { Notes.SelectedIndex = index; }
                finally { _rebindingNotes = false; }
                UpdateReviewStatus();
                Notes.ScrollIntoView(_lastItem);
            }
            if (_manualQuestions != null && ChooseQuestions.IsVisible && ChooseQuestions.IsEnabled)
                ChooseQuestions.Focus();
            else if (BeginRound.IsVisible && BeginRound.IsEnabled) BeginRound.Focus();
        }
        _lastItem = null;
        return true;
    }
}
