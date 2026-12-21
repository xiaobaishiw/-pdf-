using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfFindBar : UserControl
{
    private CancellationTokenSource? _request;
    private PdfWorkspace? _host;

    public PdfFindBar()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Close();
        Unloaded += (_, _) => Close();
    }

    internal event EventHandler? AllRequested;
    private void ShowAll(object sender, RoutedEventArgs e) => AllRequested?.Invoke(this, EventArgs.Empty);

    public void Open(PdfWorkspace host)
    {
        if (DataContext is not EditorViewModel { HasDocument: true, IsPdfDocument: true, IsPdfEditing: false } editor) return;
        _host = host;
        if (Visibility != Visibility.Visible && editor.ActiveTextRange is { Text.Length: > 0 and <= 120 } range)
            Query.Text = range.Text.ReplaceLineEndings(" ");
        Visibility = Visibility.Visible;
        Query.Focus();
        Query.SelectAll();
    }

    public void Close()
    {
        if (Visibility != Visibility.Visible) return;
        _request?.Cancel();
        _request = null;
        if (IsKeyboardFocusWithin) _host?.Focus();
        _host = null;
        Visibility = Visibility.Collapsed;
        Query.Clear();
        Result.Text = "";
    }

    private void NewQuery(object sender, TextChangedEventArgs e)
    {
        _request?.Cancel();
        _request = null;
        Result.Text = "";
    }

    private void FindKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter) _ = SearchAsync(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        else return;
        e.Handled = true;
    }

    private void Next(object sender, RoutedEventArgs e) => _ = SearchAsync(false);
    private void Previous(object sender, RoutedEventArgs e) => _ = SearchAsync(true);
    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    public async Task SearchAsync(bool previous)
    {
        if (DataContext is not EditorViewModel editor || string.IsNullOrWhiteSpace(Query.Text) || _host is null) return;
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            Result.Text = "查找中…";
            var selection = await editor.FindTextAsync(Query.Text, previous, request.Token);
            if (_request != request || _host is null) return;
            if (selection == null)
            {
                Result.Text = "未找到";
                if (!editor.IsOcrBusy) editor.Notice("仅查找可选文字。扫描件请先点「识别文字」。");
                return;
            }
            Result.Text = $"第 {selection.PageNumber} 页";
            _host.RevealText(selection);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (_request == request) Result.Text = "查找失败";
        }
        finally
        {
            if (_request == request) _request = null;
        }
    }
}
