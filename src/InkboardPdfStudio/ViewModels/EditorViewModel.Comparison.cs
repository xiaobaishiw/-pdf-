using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    internal sealed record EditComparison(int Page, PageCoordinates Space, Rect Original, Rect Destination, ImageSource Before, ImageSource After,
        IReadOnlyList<PdfTextMark> BeforeMarks, IReadOnlyList<PdfTextMark> AfterMarks, Func<bool> Apply)
    {
        internal Rect Region => Rect.Union(Original, Destination);
    }

    // A rapid close/reopen can overlap ongoing PDF work. At most one pair of
    // page images is being prepared per editor. Only the current draft may reuse them.
    private readonly SemaphoreSlim _comparisonGate = new(1, 1);

    internal async Task<EditComparison> CompareEditAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_editTarget is not { } target || _editSource?.EngineDocument is not { } input ||
            !IsPdfEditing || IsApplyingEdit || !_draftChanged || IsSaving)
            throw new InvalidDataException("请先修改文字、样式或位置。");
        if (_boxDraft != null && string.IsNullOrWhiteSpace(_boxDraft.Text))
            throw new InvalidDataException("请输入替换文字。要移除整个文字块，请返回编辑并点「删除」。");
        var pending = CaptureEdit(target);
        const string changed = "页面或选区已变化，请返回编辑后重新对照。";
        await _comparisonGate.WaitAsync(token);
        try
        {
            var page = target.Page;
            var layout = input.PageLayouts[page - 1];
            var space = layout.Coordinates;
            // Avoid two full-resolution poster bitmaps on ordinary laptops.
            var scale = 0d;
            foreach (var candidate in new[] { 1.8, 1.35, 1.05, .8, .5 })
            {
                var plan = PagePreviewPlan.For(layout.Width, layout.Height, candidate);
                if ((long)plan.Width * plan.Height > 6_500_000 || Math.Max(plan.Width, plan.Height) > 6000) continue;
                scale = candidate;
                break;
            }
            if (scale == 0) throw new InvalidDataException("页面尺寸过大，无法并排预览。可以返回编辑，在原页检查。");

            var result = await PreflightAsync(pending, false, token) ?? throw new InvalidDataException(changed);
            var previous = pending.Previous == null ? input.Content : await pending.Previous.WaitAsync(token);
            async Task<ImageSource> Render(byte[] content)
            {
                token.ThrowIfCancellationRequested();
                var preview = pending.Source with
                {
                    EngineDocument = new PdfEngineDocument(input.FilePath, input.Title, input.PageCount, content, input.PageLayouts)
                };
                return await _pageImageService.RenderPageAsync(preview, page, scale, token);
            }

            if (!StillEditing(pending)) throw new InvalidDataException(changed);
            var job=_pendingWork;
            var before=job?.Before?.TryGetTarget(out var left)==true?left:await Render(previous);
            var after=job?.After?.TryGetTarget(out var right)==true?right:await Render(result.Content);
            if(job!=null && ReferenceEquals(job,_pendingWork) && StillEditing(pending) && StillEditing(job.Key))
            {
                job.Before=new(before);
                job.After=new(after);
            }
            token.ThrowIfCancellationRequested();
            if (!StillEditing(pending)) throw new InvalidDataException(changed);

            bool Apply()
            {
                if (token.IsCancellationRequested || !StillEditing(pending) || !_draftChanged ||
                    IsApplyingEdit || IsSaving || !ReadyToWrite(target)) return false;
                // Commit the very bytes on the right. No second font match,
                // PDF rewrite or additional undo entry for the comparison.
                PublishEdit(result);
                return true;
            }
            var destination = pending.Draft != null && result.State.Boxes.LastOrDefault() is { } printed
                ? printed.Bounds : pending.Bounds;
            if(pending.Draft?.SplitAt>0 && result.State.Boxes.Count>=2)
                destination=Rect.Union(destination,result.State.Boxes[^2].Bounds);
            var original = target.TextBox == null && target.Image == null ? destination : target.Bounds;
            return new(page, space, Rect.Intersect(original, space.Bounds), Rect.Intersect(destination, space.Bounds),
                before, after, pending.State.Marks, result.State.Marks, Apply);
        }
        finally { _comparisonGate.Release(); }
    }
}
