using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class StudyPanel : UserControl
{
    private const int BatchSize = 150;
    private readonly ObservableCollection<TextSearchHit> _results = [];
    private PdfWorkspace? _host;
    private EditorViewModel? _editor;
    private EditorViewModel.DocumentTextSearch? _search;
    private CancellationTokenSource? _load, _jump;
    private int _selectWhenReady;
    internal Task ActiveLoad { get; private set; } = Task.CompletedTask;
    internal Task ActiveJump { get; private set; } = Task.CompletedTask;

    public StudyPanel()
    {
        InitializeComponent();
        Results.ItemsSource = _results;
        DataContextChanged += (_, _) => Close();
        Unloaded += (_, _) => Close();
    }

    private bool Attach(PdfWorkspace workspace)
    {
        if (DataContext is not EditorViewModel { HasDocument: true, IsPdfDocument: true, IsPdfEditing: false } editor)
            return false;
        if (_editor == editor) return true;
        Close();
        _editor = editor;
        _host = workspace;
        _editor.TextIndexChanged += IndexChanged;
        Visibility = Visibility.Visible;
        return true;
    }

    internal bool ShowingSearch => IsVisible && SearchTab.IsChecked == true;

    internal void OpenSearch(PdfWorkspace workspace, string text)
    {
        if (!Attach(workspace)) return;
        if (SearchTab.IsChecked != true)
        {
            if (Query.Text.Length == 0) Query.Text = text;
            ShowSearch();
        }
        Query.Focus();
        Query.SelectAll();
    }

    private void SwitchSearch(object sender, RoutedEventArgs e) => ShowSearch();

    private void ShowSearch()
    {
        StopContents();
        StopReview();
        SearchTab.IsChecked = true;
        SearchBody.Visibility = Visibility.Visible;
        ContentsBody.Visibility = Visibility.Collapsed;
        Refresh(0);
        Query.Focus();
    }

    internal void Close()
    {
        if (_editor == null) return;
        _editor.TextIndexChanged -= IndexChanged;
        StopReview();
        NotesTab.IsChecked = false;
        AllNotes.IsChecked = true;
        NoteQuery.Clear();
        _editor = null;
        StopContents();
        SearchTab.IsChecked = ContentsTab.IsChecked = false;
        Filter.Clear();
        ResetResults();
        if (IsKeyboardFocusWithin) _host?.Focus();
        _host = null;
        Visibility = Visibility.Collapsed;
        Query.Clear();
        ImagesOnly.IsChecked = false;
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();
    private void ClearQuery(object sender, RoutedEventArgs e) { Query.Clear(); Query.Focus(); }
    private void NewQuery(object sender, TextChangedEventArgs e) => Refresh(260);
    private void ScopeChanged(object sender, RoutedEventArgs e) => Refresh(0);
    private void IndexChanged(object? sender, EventArgs e)
    {
        if (SearchTab.IsChecked == true) Refresh(320);
        else if (ContentsTab.IsChecked == true && _usingPreviews) RefreshContents(320);
        else if (NotesTab.IsChecked == true) RefreshReview(320);
    }

    private void ResetResults()
    {
        _load?.Cancel();
        _jump?.Cancel();
        _load = _jump = null;
        _search = null;
        _selectWhenReady = 0;
        _results.Clear();
        Status.Text = Hint.Text = "";
        More.Visibility = Progress.Visibility = Visibility.Collapsed;
        Forward.IsEnabled = Backward.IsEnabled = false;
    }

    private void Refresh(int delay)
    {
        if (_editor == null || SearchTab.IsChecked != true) return;
        ResetResults();
        if (string.IsNullOrWhiteSpace(Query.Text))
        {
            Hint.Text = "查找本文档的可选文字和已有识别结果。扫描件可先用「识别文字」。";
            return;
        }
        Status.Text = "正在查找…";
        ActiveLoad = LoadAsync(delay);
    }

    private async Task LoadAsync(int delay)
    {
        using var work = new CancellationTokenSource();
        _load = work;
        More.Visibility = Visibility.Collapsed;
        try
        {
            if (delay > 0) await Task.Delay(delay, work.Token);
            if (_load != work || _editor == null) return;
            _search ??= _editor.BeginTextSearch(Query.Text, ImagesOnly.IsChecked == true);
            if (_search is not { Valid: true } search) { Status.Text = "请检查关键词"; return; }
            Progress.Maximum = search.PageCount;
            Progress.Value = search.PagesChecked;
            Progress.Visibility = Visibility.Visible;
            await search.FetchAsync(BatchSize, hits =>
            {
                if (_load != work || !search.Valid) return;
                foreach (var hit in hits) _results.Add(hit);
                Progress.Value = search.PagesChecked;
                if (_selectWhenReady != 0 && _results.Count > 0)
                {
                    var index = _selectWhenReady > 0 ? _selectWhenReady - 1 : _results.Count - 1;
                    if (index < _results.Count)
                    {
                        _selectWhenReady = 0;
                        SelectRow(index);
                    }
                }
                UpdateStatus(search, loading: true);
            }, work.Token);
            if (_load != work || !search.Valid) return;
            if (_selectWhenReady != 0 && _results.Count > 0) SelectRow(0);
            _selectWhenReady = 0;
            More.Visibility = search.HasMore ? Visibility.Visible : Visibility.Collapsed;
            UpdateStatus(search, loading: false);
            if (_results.Count == 0) Hint.Text = ImagesOnly.IsChecked == true
                ? "没有匹配的识别文字。可取消筛选，或先识别需要查找的页面。"
                : "可以缩短关键词。扫描页需先识别文字，查找时不会自动识别。";
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
            if (_load == work && _search is { Valid: true } paused)
            {
                _selectWhenReady = 0;
                UpdateStatus(paused, loading: false);
                Status.Text = $"已停止  ·  {_results.Count} 处";
                More.Visibility = paused.HasMore ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        catch (Exception)
        {
            if (_load == work) Status.Text = "查找未完成，请重新输入关键词。";
        }
        finally
        {
            if (_load == work)
            {
                _load = null;
                Progress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void UpdateStatus(EditorViewModel.DocumentTextSearch search, bool loading)
    {
        Forward.IsEnabled = Backward.IsEnabled = _results.Count > 0;
        var prefix = Results.SelectedIndex >= 0 ? $"{Results.SelectedIndex + 1} / " : "";
        Status.Text = $"{prefix}{_results.Count} 处" +
            (loading ? $"  ·  已查 {search.PagesChecked}/{search.PageCount} 页" :
             search.HasMore ? "  ·  尚未查完" : "") +
            (search.FailedPages > 0 ? $"  ·  跳过 {search.FailedPages} 页" : "");
    }

    private void StopLoading(object sender, RoutedEventArgs e) => _load?.Cancel();

    private void MoreResults(object sender, RoutedEventArgs e)
    {
        if (_load == null && _search is { Valid: true, HasMore: true }) ActiveLoad = LoadAsync(0);
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Results.SelectedItem is TextSearchHit hit) ActiveJump = JumpAsync(hit);
    }

    private void RepeatSelection(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element &&
            ItemsControl.ContainerFromElement(Results, element) is ListBoxItem { IsSelected: true, DataContext: TextSearchHit hit })
            ActiveJump = JumpAsync(hit);
    }

    private async Task JumpAsync(TextSearchHit hit)
    {
        _jump?.Cancel();
        if (_search is not { Valid: true } search) return;
        using var jump = new CancellationTokenSource();
        _jump = jump;
        try
        {
            var selection = await search.RevealAsync(hit, jump.Token);
            if (_jump != jump || _host == null) return;
            if (selection == null) { Refresh(0); return; }
            UpdateStatus(search, _load != null);
            _host.RevealText(selection);
        }
        catch (OperationCanceledException) when (jump.IsCancellationRequested) { }
        catch (Exception) { if (_jump == jump) Status.Text = "暂时无法定位这一处。"; }
        finally { if (_jump == jump) _jump = null; }
    }

    private void SelectRow(int index)
    {
        var hit = _results[index];
        if (Results.SelectedIndex == index) ActiveJump = JumpAsync(hit);
        else Results.SelectedIndex = index;
        Results.ScrollIntoView(hit);
    }

    internal void Navigate(bool previous)
    {
        if (_results.Count == 0)
        {
            if (_load != null) _selectWhenReady = previous ? -1 : 1;
            return;
        }
        var at = Results.SelectedIndex;
        var next = previous ? at <= 0 ? _results.Count - 1 : at - 1 : at + 1;
        if (next == _results.Count && _search is { HasMore: true })
        {
            _selectWhenReady = next + 1;
            if (_load == null) ActiveLoad = LoadAsync(0);
            return;
        }
        SelectRow(next % _results.Count);
    }

    private void NextMatch(object sender, RoutedEventArgs e) => Navigate(false);
    private void PreviousMatch(object sender, RoutedEventArgs e) => Navigate(true);

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Down or Key.Up)) return;
        Navigate(e.Key == Key.Up || e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void ResultKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Results.SelectedItem is not TextSearchHit hit) return;
        ActiveJump = JumpAsync(hit);
        e.Handled = true;
    }
}
