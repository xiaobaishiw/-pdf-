using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class OcrProofPanel : UserControl
{
    internal static readonly RoutedCommand Review = new(nameof(Review), typeof(OcrProofPanel));
    private CancellationTokenSource? _work;
    private PageTextRange? _selection;
    private ProofRegion? _crop;
    private OcrSuggestion? _suggestion;
    private TextQuad _initial, _quad, _downQuad;
    private bool _move, _convert;
    private double _zoom = 1, _scale;
    private Point _down;
    private Vector _origin;
    private EditorViewModel? Editor => DataContext as EditorViewModel;
    internal Task Pending { get; private set; } = Task.CompletedTask;

    public OcrProofPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Close();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Close(); };
    }

    internal void Open(bool convert)
    {
        if (Editor is not { ActiveTextRange: { } range, IsOcrBusy: false } vm) return;
        if (range.Lines.Count != 1 || range.Atoms.Count == 0 || range.Atoms.Any(a => !a.IsOcr))
        {
            vm.Notice("请选中一行识别文字进行校对。");
            return;
        }
        Close();
        Present(vm,range,convert);
    }

    private void Present(EditorViewModel vm, PageTextRange range, bool convert)
    {
        Busy.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        Skip.Visibility = NextRow.Visibility = _queue == null ? Visibility.Collapsed : Visibility.Visible;
        Confirm.Visibility = _queue == null ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = _queue == null ? "取消" : "结束校对";
        InvalidateProof();
        PreviewActions.Visibility = vm.CanRequestScanEdit ? Visibility.Visible : Visibility.Collapsed;
        PreviewButton.IsEnabled = false;
        _selection = range;
        _initial = _quad = ProofRegion.Frame(range);
        _zoom = 1;
        _convert = convert;
        _move = vm.CanAdjustProof(range);
        PageInfo.Text = $"第 {range.PageNumber} 页  ·  {range.Atoms.Count} 字符";
        if (_queue == null)
        {
            Continue.Background = new SolidColorBrush(Color.FromRgb(33,95,202));
            Continue.Foreground = Brushes.White;
        }
        else
        {
            Continue.ClearValue(BackgroundProperty);
            Continue.ClearValue(ForegroundProperty);
        }
        Continue.Content = convert ? "确认并转换" : "确认并编辑";
        Continue.Visibility = vm.CanRequestScanEdit ? Visibility.Visible : Visibility.Collapsed;
        ValueField.Text = range.Text;
        Changed(this, null!);
        Frame.Visibility = Visibility.Visible;
        RetryButton.Visibility = range.OnInsertedImage ? Visibility.Collapsed : Visibility.Visible;
        Adjustments.Visibility = _move ? Visibility.Visible : Visibility.Collapsed;
        Help.Text = range.OnInsertedImage ? "插入图片上的校对仅更新识别结果。" :
            _move ? "滚轮放大，拖动蓝框定位。只需围住文字，避开边框和邻字。" :
            "滚轮放大查看。需要调整位置或方向时，请选中完整一行。";
        Loading.Text = "正在放大原文…";
        Status.Text = SpacingHint(range) ?? "校对可撤销，不改原图。继续编辑时会检查字形、图线和笔迹。";
        RetryButton.IsEnabled = Adjustments.IsEnabled = false;
        Visibility = Visibility.Visible;
        ValueField.Focus();
        ValueField.SelectAll();
        _work = new();
        Pending = LoadAsync(vm, range, _work.Token);
    }

    private async Task LoadAsync(EditorViewModel vm, PageTextRange range, CancellationToken token)
    {
        try
        {
            var load = vm.LoadProof(range, token);
            if (load == null) { Loading.Text = "暂时无法放大，可直接校对原文。"; return; }
            var region = await load;
            if (token.IsCancellationRequested || !ReferenceEquals(_selection, range)) return;
            _crop = region;
            Magnifier.Source = region.Image;
            Loading.Text = "";
            Redraw();
            PreviewButton.IsEnabled = RetryButton.IsEnabled = Adjustments.IsEnabled = true;
            if (_queue == null && _move && (range.IsUncertain || range.Text.Length <= 4))
                await ReadAsync(region, _quad, true, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!token.IsCancellationRequested) Loading.Text = "暂时无法放大，可直接校对原文。"; }
    }

    private void Redraw()
    {
        if (_crop is not { } crop || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0) return;
        _scale = Math.Min(Viewport.ActualWidth / crop.Bounds.Width, Viewport.ActualHeight / crop.Bounds.Height) * _zoom;
        var center = _zoom == 1 ? new Point(crop.Bounds.X + crop.Bounds.Width / 2, crop.Bounds.Y + crop.Bounds.Height / 2) : _initial.Center;
        _origin = new Vector(Viewport.ActualWidth / 2 - center.X * _scale, Viewport.ActualHeight / 2 - center.Y * _scale);
        Point At(Point p) => new(p.X * _scale + _origin.X, p.Y * _scale + _origin.Y);
        var corner = At(crop.Bounds.TopLeft);
        Canvas.SetLeft(Magnifier, corner.X);
        Canvas.SetTop(Magnifier, corner.Y);
        Magnifier.Width = crop.Bounds.Width * _scale;
        Magnifier.Height = crop.Bounds.Height * _scale;
        Canvas.SetLeft(Layer, corner.X);
        Canvas.SetTop(Layer, corner.Y);
        Layer.Width = Magnifier.Width;
        Layer.Height = Magnifier.Height;
        Guide.Points = new([At(_quad.TopLeft), At(_quad.TopRight), At(_quad.BottomRight), At(_quad.BottomLeft)]);
        MarkUncertain(At);
        Guide.Cursor = _move ? Cursors.SizeAll : Cursors.Arrow;
        Confirm.Content = _quad != _initial || ValueField.Text != _selection?.Text ? "应用校对" : "确认识别无误";
    }

    private void Resize(object sender, SizeChangedEventArgs e) => Redraw();
    private void Zoom(object sender, MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.24 : 1/1.24), 1, 7);
        Redraw();
        e.Handled = true;
    }

    private void Set(TextQuad q)
    {
        if (_crop == null || !_move) return;
        if (!ProofRegion.Valid(_initial, q, _crop.Bounds))
        {
            Status.Text = "已到微调范围边缘。其他位置请重新框选。";
            return;
        }
        InvalidateProof();
        _quad = q;
        _suggestion = null;
        Recommendation.Visibility = Visibility.Collapsed;
        Status.Text = "蓝框已调整。校对后仍会核对原图中的笔画。";
        Redraw();
    }

    private void Step(object sender, RoutedEventArgs e)
    {
        var key = (string)((Button)sender).Tag;
        if (key == "reset") { _zoom = 1; Set(_initial); return; }
        var factor = key.EndsWith('+') ? 1.04 : 1/1.04;
        var angle = key switch { "a+" => 1, "a-" => -1, "turn" => 90, _ => 0 };
        var q = ProofRegion.Adjust(_quad, default, key[0]=='w' ? factor : 1, key[0]=='h' ? factor : 1, angle);
        if (key == "turn") q = new(_quad.BottomLeft, _quad.TopLeft, _quad.BottomRight, _quad.TopRight);
        Set(q);
    }

    private void Start(object sender, MouseButtonEventArgs e)
    {
        if (!_move || _crop == null || _scale <= 0 || !ReferenceEquals(e.OriginalSource, Guide)) return;
        _down = e.GetPosition(Viewport);
        _downQuad = _quad;
        Viewport.CaptureMouse();
        e.Handled = true;
    }
    private void Drag(object sender, MouseEventArgs e)
    {
        if (!Viewport.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var shift = (e.GetPosition(Viewport) - _down) / _scale;
        Set(_downQuad.Map(p => p + shift));
    }
    private void End(object sender, MouseButtonEventArgs e) { if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture(); }
    private void Release(object sender, MouseEventArgs e) { _downQuad = default; }

    private void Retry(object sender, RoutedEventArgs e)
    {
        if (_crop == null || _work == null) return;
        Pending = ReadAsync(_crop, _quad, sender == Locate, _work.Token);
    }

    private async Task ReadAsync(ProofRegion crop, TextQuad frame, bool locate, CancellationToken token)
    {
        RetryButton.IsEnabled = Locate.IsEnabled = false;
        Recommendation.Visibility = Visibility.Collapsed;
        Status.Text = "正在本机重读蓝框中的文字…";
        try
        {
            var best = await NeuralOcrEngine.ReviewAsync(crop, frame, locate, token);
            if (token.IsCancellationRequested || _quad != frame) return;
            if (best == null || best.Score < .35)
            {
                Status.Text = "没有得到可靠建议。可手动校对或调整蓝框。";
                return;
            }
            var move = _move && locate && ProofRegion.Valid(_initial, best.Frame, crop.Bounds);
            _suggestion = best with { Frame = move ? best.Frame : frame };
            Status.Text = "请核对放大的原文。选择「采用建议」才会更新输入框。";
            Suggestion.Text = $"局部识别   {best.Value}   ·   {best.Score:P0}";
            Recommendation.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!token.IsCancellationRequested) Status.Text = "暂时无法重新识别，可手动校对。"; }
        finally { if (!token.IsCancellationRequested) RetryButton.IsEnabled = Locate.IsEnabled = true; }
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (_suggestion is not { } picked) return;
        ValueField.Text = picked.Value;
        if (_move) Set(picked.Frame);
        Recommendation.Visibility = Visibility.Collapsed;
        Status.Text = "已填入建议，点确认后生效。";
    }
    private void Changed(object sender, TextChangedEventArgs e)
    {
        if (Layer?.Source != null || _inspection != null || ShowOverlay?.Visibility == Visibility.Visible)
        {
            InvalidateProof();
            Status.Text = "内容已变化，请重新检查分离范围。";
        }
        if (Confirm != null) Confirm.Content = _quad != _initial || ValueField.Text != _selection?.Text ? "应用校对" : "确认识别无误";
    }

    private void Submit(object sender, RoutedEventArgs e)
    {
        var text = ValueField.Text.Trim();
        if (string.IsNullOrEmpty(text) || text.Any(char.IsControl))
        {
            Status.Text = "请填写一行识别文字。";
            return;
        }
        if (Editor is not { } vm || !ReferenceEquals(_selection, vm.ActiveTextRange))
        {
            Close();
            Editor?.Notice("选区已变化，请重新选择。");
            return;
        }
        if (_queue is { Valid:false })
        {
            Close();
            vm.Notice("页面已变化，请重新打开校对。");
            return;
        }
        if (!vm.CorrectOcrSelection(text, _move ? _quad : null, sender != NextRow))
        {
            Status.Text = "请检查蓝框与邻字的位置，或等识别与保存结束后再试。";
            return;
        }
        if (sender == NextRow) { Advance(true); return; }
        Close();
        if (sender == Continue && vm.CanRequestScanEdit)
        {
            if (_convert) vm.ConvertSelectedToTextBox();
            else vm.EditSelectedText();
        }
    }

    private void Annotate(object sender, RoutedEventArgs e)
    {
        if (Editor is not { } vm || !ReferenceEquals(_selection,vm.ActiveTextRange)) { Close(); return; }
        var value = ValueField.Text.Trim();
        if (value.Length==0 || value.Any(char.IsControl)) { Status.Text="请填写一行文字。"; return; }
        Close();
        vm.BeginAddText(value);
        if (vm.IsPlacingText) vm.Notice("请点选要放置副本的位置。原图和识别结果保持不变。",4800);
    }
    private void Cancel(object sender, RoutedEventArgs e) => Close();
    private void Close()
    {
        if (_selection == null && _queue == null) return;
        _queue = null;
        _queueWork?.Cancel();
        _queueWork?.Dispose();
        _queueWork = null;
        ReleaseRange();
        Visibility = Visibility.Collapsed;
    }

    private void ReleaseRange()
    {
        InvalidateProof();
        _selection = null;
        _work?.Cancel();
        _work?.Dispose();
        _work = null;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        _suggestion = null;
        _crop = null;
        Suggestion.Text = ValueField.Text = "";
        Magnifier.Source = null;
        Recommendation.Visibility = Visibility.Collapsed;
        Guide.Points = null;
        Cues.Data = null;
        Locate.IsEnabled = true;
    }
    internal void HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_selection != null) Submit(_queue != null ? NextRow : Continue.IsVisible ? Continue : Confirm, e);
            e.Handled = true;
        }
    }
}
