using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Views.Controls;

public partial class StudyPanel
{
    internal Task<bool> ActiveReviewExport { get; private set; } = Task.FromResult(false);

    private void UpdateReviewActions()
    {
        var current = _reviewLoad == null && _browser?.Current == true;
        var ready = current && _filtered.Length > 0;
        // The page field is temporarily empty when replacing a selection.
        // Keep the export format, but never enable writing an empty result.
        var keepOptions = _review != null && HandoutOptions.Visibility == Visibility.Visible &&
            (ReviewPageBar.Visibility == Visibility.Visible || _manualQuestions != null);
        ReviewActions.IsEnabled = ready || current && keepOptions;
        ReviewButtons.IsEnabled = ready;
        AgainOptions.IsEnabled = AgainBar.IsEnabled = _reviewLoad == null && _browser?.Current == true;
        ReviewStep.IsEnabled = ready;
        WithAreas.IsEnabled = _reviewLoad == null && _browser?.Current == true;
        RoundButtons.Visibility = _filtered.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        BeginRound.ToolTip = $"按当前列表逐条复习 {_filtered.Length} 条重点，下一轮可单独复习标为「再看」的内容。";
        var count = _filtered.Count(RecallSet.Eligible);
        PickForReview.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        RoundGlyph.Visibility = RecallGlyph.Visibility = count > 1 ? Visibility.Collapsed : Visibility.Visible;
        if (count > 0) BeginRecall.ClearValue(IsEnabledProperty);
        else BeginRecall.IsEnabled = false;
        BeginRecall.ToolTip = count > 0
            ? $"暂时遮住 {count} 处，回想后逐条揭晓。普通笔迹和批注可用「开始复习」。"
            : "请先标记文字、用荧光笔划过原句，或用「形状」画框后勾选「用矩形出题」。";
        if (_filtered.Length == 0 && !keepOptions) CloseHandout(false);
        else UpdateHandoutPages();
        ExportNotes.ToolTip = ready
            ? $"将当前列表中的 {_filtered.Length} 条重点导出为 Markdown。手写和荧光笔按页统计笔数。"
            : "列表中有重点时可导出。";
    }

    private void ExportNotesClicked(object sender, RoutedEventArgs e)
    {
        ActiveReviewExport = ChooseReviewExport();
    }

    private void OpenHandout(object sender, RoutedEventArgs e) => ShowHandoutOptions(false);

    private void ShowHandoutOptions(bool practice)
    {
        if (!ReviewActions.IsEnabled) return;
        SearchableBody.IsChecked = false;
        if (practice) ExerciseMode.IsChecked = true;
        else OrdinaryHandout.IsChecked = true;
        RuledPaper.IsChecked = false;
        OnlyQuestions.IsChecked = false;
        ReviewButtons.Visibility = Visibility.Collapsed;
        HandoutOptions.Visibility = Visibility.Visible;
        HandoutScroll.ScrollToTop();
        UpdateHandoutPages();
        if (practice) ChooseQuestions.Focus();
        else AppendNotes.Focus();
    }

    private void ExerciseChanged(object sender, RoutedEventArgs e)
    {
        if (SearchableBody == null) return;
        HandoutScroll.ScrollToTop();
        SearchableBody.IsChecked = false;
        SearchableHint.ClearValue(TextBlock.TextProperty);
        UpdateHandoutPages();
    }

    private void PaperChanged(object sender, RoutedEventArgs e)
    {
        if (CreateExercises != null) UpdateHandoutPages();
    }

    private void UpdateHandoutPages()
    {
        if (HandoutOptions.Visibility != Visibility.Visible) return;
        var practice = ExerciseMode.IsChecked == true;
        ReadingOptions.IsEnabled = ExerciseOptions.IsEnabled = _filtered.Length > 0;
        ReadingOptions.Visibility = practice ? Visibility.Collapsed : Visibility.Visible;
        ExerciseOptions.Visibility = practice ? Visibility.Visible : Visibility.Collapsed;
        var allowed = practice ? _filtered.Where(RecallSet.Eligible).ToArray() : _filtered;
        var items = practice ? SelectedQuestions(allowed) : _filtered;
        RefreshQuestionChoice(practice, allowed.Length);
        var pages = items.Select(i => i.PageNumber).Distinct().Order().ToArray();
        if (practice)
        {
            var count = _filtered.Length - allowed.Length;
            var skipped = count > 0 ? $"另有 {count} 条不出题。" : "";
            OnlyQuestions.Visibility = RuledPaper.Visibility = items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Length == 0) CreateExercises.IsEnabled = false;
            else CreateExercises.ClearValue(IsEnabledProperty);
            var questionsOnly = OnlyQuestions.IsChecked == true && items.Length > 0;
            var paper = RuledPaper.IsChecked == true && items.Length > 0;
            var manual = _manualQuestions != null;
            var title = manual ? $"已选 {items.Length} / {allowed.Length} 题" : $"{items.Length} 条";
            ExerciseHeader.Text = _filtered.Length == 0 ? "没有匹配的重点" :
                items.Length == 0 && allowed.Length > 0 ? "当前列表里没有已选的题" :
                items.Length == 0 ? "当前筛选没有可遮住的原句或图框" :
                questionsOnly ? $"{title} · {pages.Length} 页练习 · 不附原文页" :
                $"{title} · {pages.Length} 页练习 + {pages.Length} 页原文";
            var action = questionsOnly ? (paper ? "导出 A4 题页" : "导出题页") :
                paper ? "导出 A4 作答纸" : "导出练习册";
            CreateExercises.Content = action + "…";
            System.Windows.Automation.AutomationProperties.SetName(CreateExercises,
                !questionsOnly && !paper ? "导出遮字练习 PDF" : action);
            ExerciseHint.Text = items.Length > 0
                ? skipped + (questionsOnly ? "未遮挡的原文和笔记仍在，分享前请检查。" :
                    paper ? "题下可手写，点页眉对照订正。含原文和整页笔记，分享前请检查。"
                        : "前半本遮字，点页眉核对原文。含整页笔记，分享前请检查。")
                : _filtered.Length == 0 ? "请检查页码和筛选条件。已保留出题选项。"
                : allowed.Length > 0 ? "可点「改选」重新挑题，或调整页码和筛选条件。"
                : "请标记文字、用荧光笔划过原句，或用「形状」画框后勾选「用矩形出题」。";
        }
        var ranges = new List<string>();
        for (var start = 0; start < pages.Length; start++)
        {
            var end = start;
            while (end + 1 < pages.Length && pages[end + 1] == pages[end] + 1) end++;
            ranges.Add(end == start ? pages[start].ToString() : $"{pages[start]}–{pages[end]}");
            start = end;
        }
        var list = string.Join("、", ranges);
        var summary = _filtered.Length == 0 ? "请检查页码和筛选条件" :
            practice ? (pages.Length > 0 ? $"原第 {list} 页" : "") : $"{pages.Length} 页  ·  {list}";
        if ((summary != HandoutPages.Text || _reviewLoad != null) && SearchableBody.IsChecked == true)
        {
            SearchableBody.IsChecked = false;
            SearchableHint.Text = "入选内容有变化，正文只保留画面。请核对后重新勾选。";
        }
        HandoutPages.Text = summary;
        HandoutPages.ToolTip = list;
        UpdateProofOption(pages);
    }

    private void SearchableChanged(object sender, RoutedEventArgs e)
    {
        SearchableHint?.ClearValue(TextBlock.TextProperty);
        UpdateProofOption();
    }

    private void UpdateProofOption(int[]? pages = null)
    {
        if (ReviewHandoutText == null) return;
        var enabled = SearchableBody?.IsChecked == true && HandoutOptions?.Visibility == Visibility.Visible &&
            _reviewLoad == null && _browser?.Current == true && _editor is { } editor &&
            (pages ?? _filtered.Select(item => item.PageNumber).Distinct().ToArray()).Any(editor.HasOcrToReview);
        ReviewHandoutText.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CheckHandoutText(object sender, RoutedEventArgs e)
    {
        if (!ReviewHandoutText.IsVisible || SearchableBody.IsChecked != true || _reviewLoad != null ||
            _editor is not { } editor || _browser?.IsCurrentFor(editor) != true) return;
        if (!editor.CanReviewRecognized || editor.IsExporting)
        {
            editor.Notice("请等当前操作结束后再校对。");
            return;
        }
        var pages = _filtered.Select(item => item.PageNumber).Distinct().ToArray();
        if (pages.Length == 0) return;
        OcrProofPanel.ReviewPages.Execute(pages, this);
    }

    internal bool CloseHandout(bool focus = true)
    {
        if (_pickerSource != null)
        {
            EndQuestionPicker(focus);
            if (focus) return true;
        }
        _manualQuestions = null;
        if (HandoutOptions.Visibility != Visibility.Visible) return false;
        SearchableBody.IsChecked = false;
        SearchableHint.ClearValue(TextBlock.TextProperty);
        HandoutOptions.Visibility = Visibility.Collapsed;
        ReviewButtons.Visibility = Visibility.Visible;
        if (_filtered.Length == 0) ReviewActions.IsEnabled = false;
        if (focus && HandoutButton.IsEnabled) HandoutButton.Focus();
        else if (focus && ReviewPageQuery.IsVisible) ReviewPageQuery.Focus();
        return true;
    }

    private void DismissHandout(object sender, RoutedEventArgs e) => CloseHandout();

    private async void SaveHandout(object sender, RoutedEventArgs e)
    {
        var browser = _browser;
        if ((sender == CreateExercises) != (ExerciseMode.IsChecked == true)) return;
        ActiveReviewExport = ChooseReviewExport(handout: true);
        if (await ActiveReviewExport && _browser == browser) CloseHandout(false);
    }

    private async Task<bool> ChooseReviewExport(bool handout = false)
    {
        if (_editor is not { } editor || _browser is not { Current: true } browser ||
            _review == null || _filtered.Length == 0 || _reviewLoad != null) return false;
        var visible = _filtered;
        var filtered = ReviewPageBar.Visibility == Visibility.Visible || OnlyAgain.IsChecked == true ||
            NoteQuery.Text.Trim().Length > 0 || AllNotes.IsChecked != true;
        var practice = handout && ExerciseMode.IsChecked == true;
        var ruled = practice && RuledPaper.IsChecked == true;
        var questionsOnly = practice && OnlyQuestions.IsChecked == true;
        if (_pickerSource != null) return false;
        var picks = _manualQuestions;
        var selection = new ReviewSelection(practice ? SelectedQuestions(visible.Where(RecallSet.Eligible).ToArray()) : visible,
            filtered || practice && picks != null, _review.Unavailable > 0 || _review.Limited);
        if (selection.Items.Length == 0) return false;
        try
        {
            var includeNotes = AppendNotes.IsChecked == true;
            var searchable = handout && SearchableBody.IsChecked == true;
            var title = searchable ? "可搜索复习讲义" : "复习讲义";
            var destination = questionsOnly
                ? editor.ChooseExportFile($"导出 {(ruled ? "A4 题页" : "练习题页")} · 共 {selection.Pages.Length} 页 · 不附原文页",
                    ruled ? " - A4 题页" : " - 练习题页", "PDF 练习题", ".pdf")
                : practice ? editor.ChooseExportFile((ruled ? "导出 A4 作答纸 · " : "导出 ") +
                    $"{selection.Pages.Length} 页练习和 {selection.Pages.Length} 页原文",
                    ruled ? " - A4 作答纸" : " - 遮字练习", "PDF 练习册", ".pdf")
                : handout ? editor.ChooseExportFile($"导出 {selection.Pages.Length} 页{title}" + (includeNotes ? "和摘录" : ""), " - " + title, "PDF 讲义", ".pdf")
                : editor.ChooseExportFile($"导出重点摘录 · {selection.Summary}", " - 重点摘录", "Markdown 摘录", ".md");
            if (destination == null) return false;
            // A modal dialog runs a nested dispatcher. A deferred OCR restore
            // or another tab can change the source before the user confirms.
            if (editor != _editor || browser != _browser || !browser.Current ||
                _reviewLoad != null || visible != _filtered)
            {
                if (editor == _editor) editor.Notice("重点已更新，请核对当前列表后再导出。");
                return false;
            }
            if (handout && (!HandoutOptions.IsVisible || practice != (ExerciseMode.IsChecked == true) ||
                practice && (picks != _manualQuestions || ruled != (RuledPaper.IsChecked == true) ||
                    questionsOnly != (OnlyQuestions.IsChecked == true)) ||
                searchable != (SearchableBody.IsChecked == true) || includeNotes != (AppendNotes.IsChecked == true)))
            {
                editor.Notice("导出选项已更改，请确认后重新导出。");
                return false;
            }
            if (practice) return await editor.ExportExercisesAsync(selection, browser, destination, ruled: ruled, questionsOnly: questionsOnly);
            return handout
                ? await editor.ExportHandoutAsync(selection, browser, destination, includeNotes, searchable: searchable)
                : await editor.ExportNotesAsync(selection, browser, destination);
        }
        catch (Exception)
        {
            if (editor == _editor) editor.Notice("无法导出重点。请检查文件名和目录。");
            return false;
        }
    }
}
