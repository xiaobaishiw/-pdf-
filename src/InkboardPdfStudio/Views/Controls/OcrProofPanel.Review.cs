using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class OcrProofPanel
{
    internal static readonly RoutedCommand ReviewPages = new(nameof(ReviewPages), typeof(OcrProofPanel));
    private EditorViewModel.OcrReview? _queue;
    private CancellationTokenSource? _queueWork;
    internal Task ActiveReview { get; private set; } = Task.CompletedTask;

    internal void StartReview(int[]? selectedPages = null)
    {
        if (Editor is not { } vm || IsVisible || vm.BeginReview(selectedPages) is not { } review) return;
        _queue = review;
        _queueWork = new();
        Visibility = Visibility.Visible;
        Focus();
        ActiveReview = AdvanceAsync(vm,review,_queueWork.Token);
    }

    private async Task AdvanceAsync(EditorViewModel vm, EditorViewModel.OcrReview review, CancellationToken token)
    {
        Busy.Visibility = Visibility.Visible;
        Body.Visibility = Visibility.Collapsed;
        ReleaseRange();
        try
        {
            var range = await review.NextAsync(token);
            if (_queue != review || Editor != vm || token.IsCancellationRequested) return;
            if (range == null || !review.Valid)
            {
                string status = !review.Valid ? "页面已变化，请重新打开校对。" :
                    review.Confirmed + review.Skipped + review.Excluded == 0 ? "已识别的页面中没有需要逐行核对的文字。" :
                    $"已确认 {review.Confirmed} 行，排除 {review.Excluded} 行，跳过 {review.Skipped} 行。";
                if (review.Unavailable > 0) status += $" 有 {review.Unavailable} 处无法定位。";
                Close();
                vm.Notice(status,4800);
                return;
            }
            Present(vm,range,false);
            PageInfo.Text = $"第 {range.PageNumber} 页   ·   本页 {review.Current} / {review.Total}";
            Status.Text = SpacingHint(range) ?? "橙线标出存疑字符。图线误识别可排除，原图不变。跳过的行下次仍会列出。";
            await Pending;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (review != _queue) return;
            Close();
            vm.Notice("无法读取下一处文字，已确认的结果仍保留。");
        }
    }

    private void Advance(bool confirmed)
    {
        if (_queue is not { } review || Editor is not { } vm || _queueWork == null || _selection == null) return;
        if (confirmed) review.Confirmed++;
        else review.Skipped++;
        ActiveReview = AdvanceAsync(vm,review,_queueWork.Token);
    }

    private void ExcludeSelection(object sender, RoutedEventArgs e)
    {
        if (_selection is not { } selected || Editor is not { } vm) return;
        if (_queue is { Valid: false } || !ReferenceEquals(vm.ActiveTextRange, selected))
        {
            Close();
            vm.Notice("选区已变化，请重新选择。");
            return;
        }
        if (!vm.ExcludeOcrSelection(selected))
        {
            Status.Text = "暂时无法排除。请在保存结束后选中连续的识别文字再试。";
            return;
        }
        if (_queue is not { } review || _queueWork == null) { Close(); return; }
        review.Excluded++;
        ActiveReview = AdvanceAsync(vm, review, _queueWork.Token);
    }

    private void SkipRow(object sender, RoutedEventArgs e) => Advance(false);

    private static string? SpacingHint(PageTextRange range)
    {
        var spaces = range.Atoms.Count(a => a.IsSpace && a.IsUncertain && !a.Corrected);
        if (spaces == 0) return null;
        var both = range.Atoms.Any(a => !a.IsSpace && a.IsUncertain && !a.Corrected);
        return $"有 {spaces} 个空格" + (both ? "和其他字符" : "") +
            "待核对。请对照原图中的橙色标记，确认或修改文字。";
    }

    private void MarkUncertain(Func<Point, Point> at)
    {
        Cues.Data = null;
        if (_selection is not { IsUncertain:true } range || _quad != _initial || Layer.Source != null) return;
        var marks = new StreamGeometry();
        using (var pen = marks.Open())
        {
            foreach (var atom in range.Atoms.Where(a => a.IsUncertain && !a.Corrected))
            {
                var a = at(atom.Quad.BottomLeft);
                var b = at(atom.Quad.BottomRight);
                var normal = new Vector(a.Y-b.Y,b.X-a.X);
                if (normal.Length < .1) continue;
                normal.Normalize();
                if (atom.IsSpace)
                {
                    // Draw a bracket on the same baseline, including on turned pages.
                    pen.BeginFigure(a + 2 * normal, false, false);
                    pen.LineTo(a + 7 * normal, true, false);
                    pen.LineTo(b + 7 * normal, true, false);
                    pen.LineTo(b + 2 * normal, true, false);
                }
                else
                {
                    pen.BeginFigure(a + 3 * normal, false, false);
                    pen.LineTo(b + 3 * normal, true, false);
                }
            }
        }
        marks.Freeze();
        Cues.Data = marks;
    }
}
