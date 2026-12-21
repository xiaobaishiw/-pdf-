using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfEditComparison : UserControl
{
    private EditorViewModel.EditComparison? _pair;
    private CancellationTokenSource? _request;
    private PdfWorkspace? _workspace;
    private BitmapSource? _difference;
    private bool _showDifference;
    private string _draftId = "";

    public PdfEditComparison()
    {
        InitializeComponent();
        // The focus never leaves the workspace. Keep routed document actions
        // from escaping to the owning window while reviewing a pending edit.
        CommandManager.AddPreviewCanExecuteHandler(this, (_, e) =>
        {
            if (!IsVisible || e.Command != ApplicationCommands.Save && e.Command != ApplicationCommands.Undo &&
                e.Command != ApplicationCommands.Redo && e.Command != ApplicationCommands.Paste &&
                e.Command != ApplicationCommands.Delete) return;
            e.CanExecute = false;
            e.Handled = true;
        });
        Unloaded += (_, _) => Close(false);
        DataContextChanged += (_, _) => Close(false);
        IsVisibleChanged += (_, _) => { if (!IsVisible) Close(false); };
        SizeChanged += (_, _) =>
        {
            var compact = ActualWidth < 850;
            Frame.Margin = new Thickness(compact ? 6 : 20);
            Frame.Padding = compact ? new Thickness(10) : new Thickness(18,14,18,16);
            PageNumber.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    internal async void Open(PdfWorkspace workspace)
    {
        if (_request != null || DataContext is not EditorViewModel { EditTarget: { } target, HasDraftChanges: true, IsApplyingEdit: false, IsSaving: false } editor) return;
        _workspace = workspace;
        _draftId = target.Id;
        var request = _request = new CancellationTokenSource();
        var token = request.Token;
        Keep.Content = editor.IsScanDraft ? "保留原图" : "放弃修改";
        PageNumber.Text = $"第 {target.Page} 页";
        OriginalPlace.Visibility = DestinationPlace.Visibility = Visibility.Collapsed;
        Progress.Visibility = Busy.Visibility = Visibility.Visible;
        Busy.IsIndeterminate = true;
        Message.Text = "正在对照修改前后的页面…";
        Explanation.Text = "可以随时返回编辑，文档没有改变。";
        Hint.Text = "按 Esc 返回编辑";
        Commit.IsEnabled = Tools.IsEnabled = Changes.IsEnabled = false;
        Zoom.Text = "—";
        Visibility = Visibility.Visible;
        Return.Focus();
        try
        {
            var pair = await editor.CompareEditAsync(token);
            if (_request != request) return;
            _pair = pair;
            if (!pair.Original.IsEmpty && !pair.Destination.IsEmpty &&
                (pair.Destination.TopLeft-pair.Original.TopLeft).Length > 3)
                OriginalPlace.Visibility = DestinationPlace.Visibility = Visibility.Visible;
            Before.Source = Composite(pair.Before, pair.BeforeMarks, pair, editor, workspace);
            After.Source = Composite(pair.After, pair.AfterMarks, pair, editor, workspace);
            foreach (var image in new[] { Before, After, BeforeDifference, AfterDifference })
            {
                image.Width = pair.Space.Size.Width;
                image.Height = pair.Space.Size.Height;
            }
            Busy.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            Commit.IsEnabled = Tools.IsEnabled = true;
            Hint.Text = "拖动或滚轮同步查看两侧。应用后仍可撤销，保存才会写入文件。";
            Fit(View.Region);
            if (pair.Before is BitmapSource { IsFrozen: true } left && pair.After is BitmapSource { IsFrozen: true } right)
            {
                await LoadDifferenceAsync(left, right, request, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (_request != request) return;
            DebugLog.Write($"PDF comparison failed ({error.GetType().Name}).");
            ShowError(error is InvalidDataException ? error.Message : "无法生成页面预览，请返回编辑后重试。");
        }
    }

    // Match the workspace stack. Draw independent ink at the original page
    // scale, with the text anchors from the corresponding side of the edit.
    private static ImageSource Composite(ImageSource image, IReadOnlyList<PdfTextMark> marks,
        EditorViewModel.EditComparison pair, EditorViewModel editor, PdfWorkspace workspace)
    {
        var group = new DrawingGroup();
        var size = pair.Space.Size;
        var bounds = pair.Space.Bounds;
        using (var dc = group.Open())
        {
            dc.PushClip(new RectangleGeometry(bounds));
            dc.DrawImage(image, bounds);
            PdfMarkSurface.DrawMarks(dc, marks, pair.Page, pair.Space, size, false);
            if (editor.CurrentPageInkStrokes.Count > 0 && editor.CurrentPageLayoutWidth > 0 && editor.CurrentPageLayoutHeight > 0)
            {
                dc.PushTransform(new ScaleTransform(size.Width / editor.CurrentPageLayoutWidth, size.Height / editor.CurrentPageLayoutHeight));
                editor.CurrentPageInkStrokes.Draw(dc);
                dc.Pop();
            }
            void Layer(FrameworkElement element)
            {
                if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return;
                var brush = new VisualBrush(element)
                {
                    AutoLayoutContent = false, Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(element.RenderSize)
                };
                dc.DrawRectangle(brush, null, bounds);
            }
            if (editor.CurrentPageShapeAnnotations.Count > 0) Layer(workspace.ShapeLayer);
            if (editor.CurrentPageImageAnnotations.Count > 0) Layer(workspace.ImageAnnotationLayer);
            PdfMarkSurface.DrawMarks(dc, marks, pair.Page, pair.Space, size, true);
            if (editor.CurrentPageCommentAnnotations.Count > 0) Layer(workspace.CommentLayer);
            dc.Pop();
        }
        return new DrawingImage(group);
    }

    private async Task LoadDifferenceAsync(BitmapSource left, BitmapSource right, CancellationTokenSource request, CancellationToken token)
    {
        try
        {
            var mask = await Task.Run(() => PdfEditDifference.Create(left, right, token), token);
            if (_request != request) return;
            _difference = mask;
            Changes.IsEnabled = mask != null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // A visual aid should never invalidate the already checked pages.
            DebugLog.Write($"PDF comparison differences unavailable ({ex.GetType().Name}).");
        }
    }

    private void ToggleDifference(object sender, RoutedEventArgs e)
    {
        if (_difference == null || _pair == null) return;
        _showDifference = !_showDifference;
        BeforeDifference.Source = AfterDifference.Source = _showDifference ? _difference : null;
        Select(Changes, _showDifference);
        Hint.Text = _showDifference ? "橙色表示两侧正文的变化范围。关闭标记可查看原色。" :
            "拖动或滚轮同步查看两侧。应用后仍可撤销，保存才会写入文件。";
    }

    private void ShowError(string reason)
    {
        OriginalPlace.Visibility = DestinationPlace.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Busy.IsIndeterminate = false;
        Busy.Visibility = Visibility.Collapsed;
        Commit.IsEnabled = Tools.IsEnabled = false;
        Message.Text = "已保留原版";
        Explanation.Text = reason;
        Hint.Text = "修改还在编辑框中，可继续调整。";
    }

    private void Close(bool returnToText)
    {
        if (_request is not { } pending) return;
        _request = null;
        pending.Cancel();
        pending.Dispose();
        var workspace = _workspace;
        _workspace = null;
        _pair = null;
        _difference = null;
        _showDifference = false;
        EndPan();
        Before.Source = After.Source = BeforeDifference.Source = AfterDifference.Source = null;
        Busy.IsIndeterminate = false;
        Select(Changes, false);
        Visibility = Visibility.Collapsed;
        if (returnToText && workspace?.DataContext is EditorViewModel vm && vm.EditTarget?.Id == _draftId)
            workspace.BlockEditor.ReturnToText();
    }

    private void Back(object sender, RoutedEventArgs e) => Close(true);

    private void Discard(object sender, RoutedEventArgs e)
    {
        if (DataContext is EditorViewModel vm && vm.EditTarget?.Id == _draftId)
            vm.CancelEditStep();
        Close(false);
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (_pair == null || !Commit.IsEnabled) return;
        if (_pair.Apply()) Close(false);
        else ShowError("页面或选区已变化，请返回编辑后重新对照。");
    }

    internal void HandleKey(KeyEventArgs e)
    {
        if (e.Handled || _request == null) return;
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.System && e.SystemKey == Key.F4) return;
        if (IsKeyboardFocusWithin && (modifiers == ModifierKeys.None && e.Key is Key.Space or Key.Enter ||
            e.Key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)) return;
        e.Handled = true;
        if (e.Key == Key.Escape) Close(true);
        else if (modifiers == ModifierKeys.Control && e.Key == Key.Enter) Accept(this, e);
        else if (modifiers == ModifierKeys.Control && e.Key == Key.S) Hint.Text = "请先应用修改或继续编辑，再保存文档。";
        else if (Tools.IsEnabled && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            switch (e.Key)
            {
                case Key.D0: case Key.NumPad0: Fit(View.Page); break;
                case Key.D1: case Key.NumPad1: Fit(View.Region); break;
                case Key.D2: case Key.NumPad2: if (OriginalPlace.IsVisible) Fit(View.Original); break;
                case Key.D3: case Key.NumPad3: if (DestinationPlace.IsVisible) Fit(View.Destination); break;
                case Key.Add: case Key.OemPlus: ScaleBy(1.25); break;
                case Key.Subtract: case Key.OemMinus: ScaleBy(.8); break;
                case Key.D: if (!e.IsRepeat) ToggleDifference(this, e); break;
                case Key.Left: Pan(new(36,0)); break;
                case Key.Right: Pan(new(-36,0)); break;
                case Key.Up: Pan(new(0,36)); break;
                case Key.Down: Pan(new(0,-36)); break;
            }
        }
    }
}
