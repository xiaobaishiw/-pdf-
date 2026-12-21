using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Views.Controls;

public partial class StudyPanel
{
    public static readonly RoutedCommand ShowContents = new(nameof(ShowContents), typeof(StudyPanel));
    private readonly ObservableCollection<ContentsEntry> _visibleEntries = [];
    private readonly List<ContentsEntry> _entries = [];
    private CancellationTokenSource? _outlineWork;
    private DocumentContents? _outline;
    private bool _usingPreviews, _followingPage;
    private int _nextPage;
    internal Task ActiveContents { get; private set; } = Task.CompletedTask;

    internal void OpenContents(PdfWorkspace workspace)
    {
        if (!Attach(workspace)) return;
        ContentsTab.IsChecked = true;
        ShowOutline();
    }

    private void SwitchContents(object sender, RoutedEventArgs e) => ShowOutline();

    private void ShowOutline()
    {
        ResetResults();
        StopReview();
        SearchBody.Visibility = Visibility.Collapsed;
        ContentsBody.Visibility = Visibility.Visible;
        Entries.ItemsSource = _visibleEntries;
        Filter.Focus();
        RefreshContents(0);
    }

    private void StopContents()
    {
        _outlineWork?.Cancel();
        _outlineWork = null;
        _outline = null;
        _usingPreviews = false;
        ResetEntries();
    }

    private void ResetEntries()
    {
        _entries.Clear();
        _visibleEntries.Clear();
        _nextPage = 1;
        NextSection.Visibility = Visibility.Collapsed;
    }

    private void RefreshContents(int delay)
    {
        _outlineWork?.Cancel();
        _outlineWork = null;
        ResetEntries();
        ActiveContents = LoadContentsAsync(delay);
    }

    private async Task LoadContentsAsync(int delay)
    {
        if (_editor is not { } editor) return;
        using var work = new CancellationTokenSource();
        _outlineWork = work;
        NextSection.Visibility = ToggleSource.Visibility = Visibility.Collapsed;
        ContentsStatus.Text = "正在读取目录…";
        try
        {
            if (delay != 0) await Task.Delay(delay, work.Token);
            if (_outline == null)
            {
                OutlineSource.Text = "文档目录";
                var contents = await editor.ReadContentsAsync(work.Token);
                if (_outlineWork != work) return;
                _outline = contents ?? new([], 0, false);
                _usingPreviews = !_outline.Entries.Any(x => x.CanNavigate);
            }
            if (_usingPreviews)
            {
                OutlineSource.Text = "页首摘录";
                // Short batches keep very long PDFs responsive; examining a
                // page uses existing text only and never starts the recognizer.
                var last = Math.Min(_nextPage + 99, editor.TotalPages);
                for (; _nextPage <= last; _nextPage++)
                {
                    work.Token.ThrowIfCancellationRequested();
                    ContentsEntry? entry;
                    try { entry = await editor.ReadPagePreviewAsync(_nextPage, work.Token); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { entry = null; }
                    if (_outlineWork != work) return;
                    AddEntry(entry ?? new($"第 {_nextPage} 页", _nextPage));
                    if ((_nextPage & 7) == 0)
                    {
                        ContentsStatus.Text = $"正在读取 {_nextPage} / {editor.TotalPages} 页";
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    }
                }
                if (_outlineWork != work) return;
                NextSection.Visibility = _nextPage <= editor.TotalPages ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                OutlineSource.Text = "PDF 目录";
                foreach (var entry in _outline.Entries) AddEntry(entry);
            }
            ToggleSource.Visibility = _outline.Entries.Any(x => x.CanNavigate) ? Visibility.Visible : Visibility.Collapsed;
            ToggleSource.Content = _usingPreviews ? "看 PDF 目录" : "按页查看";
            UpdateContentsStatus();
            FollowPage();
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (Exception)
        {
            if (_outlineWork != work) return;
            // An unreadable bookmark tree should not block page navigation.
            if (_outline == null)
            {
                _outline = new([], 1, false);
                _usingPreviews = true;
                RefreshContents(0);
            }
            else ContentsStatus.Text = "目录读取未完成，请重新打开。";
        }
        finally { if (_outlineWork == work) _outlineWork = null; }
    }

    private void AddEntry(ContentsEntry entry)
    {
        _entries.Add(entry);
        if (MatchesFilter(entry)) _visibleEntries.Add(entry);
    }

    private bool MatchesFilter(ContentsEntry entry)
    {
        var value = Filter.Text.Trim();
        if (value.Length == 0) return true;
        if (int.TryParse(value, out var number)) return entry.PageNumber == number;
        return PageTextSearch.Normalize(entry.Title).Contains(PageTextSearch.Normalize(value), StringComparison.OrdinalIgnoreCase);
    }

    private void FilterContents(object sender, TextChangedEventArgs e)
    {
        if (_editor == null || ContentsTab.IsChecked != true) return;
        _visibleEntries.Clear();
        foreach (var entry in _entries.Where(MatchesFilter)) _visibleEntries.Add(entry);
        UpdateContentsStatus();
        FollowPage();
    }

    private void UpdateContentsStatus()
    {
        if (_outline == null) return;
        var prefix = _usingPreviews
            ? _outline.Entries.Any(e => e.CanNavigate) ? "从已有文字提取" : "无可用目录，显示已有文字"
            : $"共 {_entries.Count} 项";
        if (!string.IsNullOrWhiteSpace(Filter.Text)) prefix = $"匹配 {_visibleEntries.Count} 项";
        if (_usingPreviews && _editor != null && _nextPage <= _editor.TotalPages) prefix += $" · 已读 {_entries.Count} 页";
        if (_outline.Skipped > 0 || _outline.Limited) prefix += " · 部分条目已跳过";
        ContentsStatus.Text = prefix;
    }

    private void ChangeSource(object sender, RoutedEventArgs e)
    {
        _usingPreviews = !_usingPreviews;
        RefreshContents(0);
    }

    private void MoreSections(object sender, RoutedEventArgs e)
    {
        if (_outlineWork == null) ActiveContents = LoadContentsAsync(0);
    }

    private void FilterKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _visibleEntries.FirstOrDefault(x => x.CanNavigate) is not { } first) return;
        SelectEntry(first);
        Entries.ScrollIntoView(first);
        e.Handled = true;
    }

    internal void FollowPage()
    {
        if (_editor == null || ContentsTab.IsChecked != true || !string.IsNullOrWhiteSpace(Filter.Text)) return;
        var number = _editor.CurrentPageNumber;
        if (Entries.SelectedItem is ContentsEntry current && current.PageNumber == number) return;
        ContentsEntry? best = null;
        foreach (var entry in _visibleEntries)
        {
            if (!entry.CanNavigate || entry.PageNumber > number || best?.PageNumber >= entry.PageNumber) continue;
            best = entry;
            if (entry.PageNumber == number) break;
        }
        if (ReferenceEquals(Entries.SelectedItem, best)) return;
        _followingPage = true;
        try
        {
            Entries.SelectedItem = best;
            if (best != null) Entries.ScrollIntoView(best);
        }
        finally { _followingPage = false; }
    }

    private void ChooseEntry(object sender, SelectionChangedEventArgs e)
    {
        if (!_followingPage && Entries.SelectedItem is ContentsEntry { CanNavigate: true } entry)
            _host?.JumpToPage(entry.PageNumber, entry.Fraction);
    }

    private void SelectEntry(ContentsEntry entry)
    {
        if (ReferenceEquals(entry, Entries.SelectedItem)) _host?.JumpToPage(entry.PageNumber, entry.Fraction);
        else Entries.SelectedItem = entry;
    }

    private void RepeatEntry(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element &&
            ItemsControl.ContainerFromElement(Entries, element) is ListBoxItem { IsSelected: true, DataContext: ContentsEntry entry })
            SelectEntry(entry);
    }

    private void EntryKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Entries.SelectedItem is not ContentsEntry entry) return;
        SelectEntry(entry);
        e.Handled = true;
    }
}
