using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class LocalVersionsPanel : UserControl
{
    internal static readonly RoutedCommand Manage = new(nameof(Manage), typeof(LocalVersionsPanel));
    private sealed record Row(VersionPoint Point, string Name, string Detail);
    private EditorViewModel? Editor => DataContext as EditorViewModel;
    private int _page;
    private int _generation;
    private VersionPoint? _drop;
    private CancellationTokenSource? _reading;
    private bool _updating;
    internal Task Pending { get; private set; } = Task.CompletedTask;
    private VersionPoint? Selected => (Timeline.SelectedItem as Row)?.Point;

    public LocalVersionsPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Close();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Close(); };
    }

    internal async void Open()
    {
        if (Editor is not { CanShowLocalVersions:true, IsVersionBusy:false } vm) return;
        var generation = ++_generation;
        await vm.ActiveVersions;
        if (generation != _generation || Editor != vm || !vm.CanShowLocalVersions) return;
        Visibility = Visibility.Visible;
        Refresh(vm);
        if (Timeline.SelectedItem != null) Timeline.Focus();
        else if (Enable.IsEnabled && Enable.IsVisible) Enable.Focus();
        else CloseButton.Focus();
    }

    private void Close()
    {
        ++_generation;
        _reading?.Cancel();
        _reading = null;
        _updating = true;
        Timeline.ItemsSource = null;
        _updating = false;
        Preview.Source = null;
        _drop = null;
        Check.Visibility = Visibility.Collapsed;
        Visibility = Visibility.Collapsed;
    }

    private void Refresh(EditorViewModel vm)
    {
        var journal = vm.Versions;
        var active = journal != null && vm.CanShowLocalVersions;
        Card.MaxWidth = active ? 838 : 574;
        Browser.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        Intro.Visibility = vm.HasLocalVersions ? Visibility.Collapsed : Visibility.Visible;
        Enable.Visibility = vm.HasLocalVersions ? Visibility.Collapsed : Visibility.Visible;
        Enable.IsEnabled = vm.MayEnableVersions;
        Disable.Visibility = vm.HasLocalVersions ? Visibility.Visible : Visibility.Collapsed;
        Disable.IsEnabled = vm.DisplayedVersion == journal?.Head;
        Restore.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        Restore.IsEnabled = false;
        Remove.Visibility = Visibility.Collapsed;
        Actions.Visibility = Visibility.Visible;
        Actions.IsEnabled = Timeline.IsEnabled = Check.IsEnabled = true;
        Check.Visibility = Visibility.Collapsed;
        _updating = true;
        Timeline.ItemsSource = journal?.All.Reverse().Select(p => new Row(p,
            (p.Draft ? "未保存的暂存" : p == journal.Head ? "最新保存" : $"保存点 {Array.IndexOf(journal.Saved,p)+1}") +
                (p == vm.DisplayedVersion ? "  ·  当前" : ""),
            $"{p.At.LocalDateTime:MM/dd HH:mm:ss}  ·  第 {p.Page} 页")).ToArray();
        _updating = false;
        Guide.Text = vm.VersionMessage ?? "开启前的修改不会自动补记。可以随时关闭并清除本文件的本机记录。";
        if (journal != null)
        {
            Timeline.SelectedIndex = 0;
            Timeline.ScrollIntoView(Timeline.SelectedItem);
        }
    }

    private void SelectPoint(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Selected is not { } point) return;
        _page = point.Page;
        Pending = ShowPage(point);
    }

    private void Turn(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } point) return;
        _page = Math.Clamp(_page + (sender == Previous ? -1 : 1), 1, point.Pages);
        Pending = ShowPage(point);
    }

    private async Task ShowPage(VersionPoint point)
    {
        _reading?.Cancel();
        if (Editor is not { } vm) return;
        using var reading = new CancellationTokenSource();
        _reading = reading;
        Preview.Source = null;
        PreviewNote.Text = "正在检查并加载预览…";
        PageStatus.Text = $"{_page} / {point.Pages}";
        Previous.IsEnabled = _page > 1;
        Next.IsEnabled = _page < point.Pages;
        Restore.IsEnabled = false;
        Remove.Visibility = point.Draft && vm.DisplayedVersion != point ? Visibility.Visible : Visibility.Collapsed;
        Guide.Text = vm.VersionMessage ?? (point == vm.DisplayedVersion
            ? "当前保存点。选择其他版本可预览，文件内容保持不变。"
            : "恢复整份文档到工作区。可以撤销，点击保存后才会写入文件。");
        try
        {
            var image = await vm.PreviewVersionAsync(point, _page, reading.Token);
            if (_reading != reading || Editor != vm || Selected != point) return;
            if (image == null) throw new InvalidDataException("原文件或版本状态已改变，请重新打开。");
            Preview.Source = image;
            PreviewNote.Text = "";
            Restore.IsEnabled = vm.CanRestoreVersion(point);
        }
        catch (OperationCanceledException) when (reading.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_reading == reading)
                PreviewNote.Text = ex is InvalidDataException ? ex.Message : "无法验证此版本。当前文件没有变化。";
        }
        finally { if (_reading == reading) _reading = null; }
    }

    private void EnableVersions(object sender, RoutedEventArgs e)
    {
        if (Editor is { } vm) Pending = SaveSetting(vm, () => vm.SetLocalVersionsAsync(true));
    }

    private void Ask(object sender, RoutedEventArgs e)
    {
        _drop = sender == Remove ? Selected : null;
        if (sender == Remove && _drop == null) return;
        Warning.Text = _drop == null
            ? "关闭后会永久清除全部保存点、对应的识别记录和暂存。保留磁盘上的 PDF 和当前的识别设置。确定关闭吗？"
            : "要永久丢弃这份未保存的暂存吗？其他保存点会保留。";
        Confirm.Content = _drop == null ? "确认关闭并清除" : "确认丢弃";
        Timeline.IsEnabled = false;
        Actions.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Visible;
        CancelClear.Focus();
        Check.BringIntoView();
    }

    private void Dismiss(object sender, RoutedEventArgs e)
    {
        Check.Visibility = Visibility.Collapsed;
        Actions.Visibility = Visibility.Visible;
        Timeline.IsEnabled = true;
        if (_drop != null) Remove.Focus();
        else Disable.Focus();
        _drop = null;
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        if (Editor is not { } vm) return;
        var draft = _drop;
        Pending = SaveSetting(vm, () => draft == null ? vm.SetLocalVersionsAsync(false) : vm.DropLocalDraftAsync(draft));
    }

    private void BringBack(object sender, RoutedEventArgs e)
    {
        if (Editor is not { } vm || Selected is not { } point || !Restore.IsEnabled) return;
        Pending = SaveSetting(vm, () => vm.RestoreVersionAsync(point), true);
    }

    private async Task SaveSetting(EditorViewModel vm, Func<Task<bool>> operation, bool restore = false)
    {
        var generation = _generation;
        Actions.IsEnabled = Check.IsEnabled = Timeline.IsEnabled = false;
        Guide.Text = restore ? "正在恢复到工作区…" : "正在更新本机版本…";
        var ok = await operation();
        if (generation != _generation || Editor != vm) return;
        Check.IsEnabled = true;
        if (restore && ok) { Close(); return; }
        Refresh(vm);
        if (!ok) Guide.Text = string.IsNullOrWhiteSpace(vm.RecognitionMessage)
            ? "本机版本状态有变化，请重新选择。" : vm.RecognitionMessage;
        CloseButton.Focus();
    }

    private void Exit(object sender, RoutedEventArgs e)
    {
        if (Editor?.IsVersionBusy != true) Close();
    }

    internal void HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (Editor?.IsVersionBusy != true)
            {
                if (Check.IsVisible) Dismiss(this, e);
                else Close();
            }
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key is Key.S or Key.Z or Key.Y or Key.X or Key.V ||
                 e.Key == Key.Delete)
            e.Handled = true;
    }
}
