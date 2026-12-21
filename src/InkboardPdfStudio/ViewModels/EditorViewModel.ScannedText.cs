using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private CancellationTokenSource? _inspection;
    internal void CancelPendingInspection() => _inspection?.Cancel();
    public bool CanRequestScanEdit => HasTextRange && _activeRange is { Lines.Count: > 0 and <= PdfScanTextEditor.MaxLines, OnInsertedImage: false, Atoms.Count: > 0 } range &&
        (range.Atoms.All(a => a.Origin == TextOrigin.Recognized) || range.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr)) &&
        !IsPdfEditing && !IsOcrBusy;
    public bool IsScanDraft => _editTarget?.ScanChange != null;

    // The reading toolbar and edit surface share the same pixel checks and
    // inline editor. The optional callback supports reviewed text supplied by a caller.
    public Task<bool> EditScanLineAsync(Func<string, string?>? review = null, bool convert = false) =>
        EditScanSelectionAsync(review, convert, null);

    internal Task<bool> MoveSelectedScanTextAsync(PageTextRange selection, Vector offset)
    {
        if (!ReferenceEquals(selection, _activeRange) || !CanRequestScanEdit ||
            !double.IsFinite(offset.X + offset.Y) || offset.LengthSquared < .0001) return Task.FromResult(false);
        var job = EditScanSelectionAsync(null, true, offset);
        _openingSelection = job;
        return job;
    }

    private async Task<bool> EditScanSelectionAsync(Func<string, string?>? review, bool convert, Vector? initialMove)
    {
        var range = _activeRange;
        if (!CanModifyPdf()) return false;
        if (!CanRequestScanEdit || range == null)
        {
            Notice("请选同一段内的印刷文字，最多 16 行。旋转或倾斜的文字请一次选一行。原图和隐藏文字层未更改。", 6000);
            return false;
        }
        PageTextIndex? page;
        try { page = await ReadTextPageAsync(range.PageNumber); }
        catch (OperationCanceledException) { return false; }
        catch (Exception)
        {
            if (ReferenceEquals(_activeRange, range)) Notice("无法读取当前页，已保留原版。");
            return false;
        }
        if (!ReferenceEquals(_activeRange, range)) return false;
        var selected = range.Atoms.ToHashSet();
        var lines = page?.Lines.Where(l => l.Atoms.Any(selected.Contains)).ToArray();
        if (lines == null || lines.Length != range.Lines.Count ||
            range.Atoms.Except(lines.SelectMany(l => l.Atoms)).Any())
        {
            Notice("文字位置已变化，请重新选择。");
            return false;
        }
        ScanTextFragment? fragment = null;
        if (convert && lines.Any(l => l.Atoms.Any(a => !a.IsSpace && !selected.Contains(a))))
        {
            if (lines.Length != 1 || (fragment = ScanTextFragment.Create(lines[0], range.Atoms)) is null)
            {
                Notice("局部转换适用于同一行的识别文字。请选完整行，或点“编辑文字”。", 5600);
                return false;
            }
        }
        var text = string.Join("\n", lines.Select(l => l.Text));
        var (start, length) = SelectionOffsets(text, lines, range);
        return await OpenScanDraftAsync(range.PageNumber, lines[0], start, length, range, review, lines, convert, fragment, initialMove);
    }

    // A click on a line of a large multi-line heading should move the title
    // together. Never merge a list or paragraph just because it is nearby.
    private TextLine[] HeadingAt(TextLine hit)
    {
        static bool Heading(TextLine line) => line.Text.Count(char.IsUpper) >= 4 &&
            !line.Text.Any(char.IsLower) && line.Confidence >= .9;
        if (!Heading(hit)) return [hit];
        var options = _editBlocks.Where(b => b.IsRecognition && b.Editable).SelectMany(b => b.SourceLines)
            .Where(l => Heading(l) && Math.Abs(l.Bounds.Left - hit.Bounds.Left) <= hit.Bounds.Height * .2 &&
                Math.Abs(l.Bounds.Height - hit.Bounds.Height) < hit.Bounds.Height * .16)
            .OrderBy(l => l.Bounds.Top).ToArray();
        var first = Array.IndexOf(options, hit);
        if (first < 0) return [hit];
        var last = first;
        while (first > 0 && PdfScanTextEditor.CanFollow(options[first - 1], options[first])) first--;
        while (last + 1 < options.Length && PdfScanTextEditor.CanFollow(options[last], options[last + 1])) last++;
        return last - first is 1 or 2 ? options[first..(last + 1)] : [hit];
    }

    private static bool SameScanLine(TextLine? left, TextLine right) =>
        left != null && left.Text == right.Text && left.Bounds == right.Bounds &&
        left.Atoms[0].Origin == right.Atoms[0].Origin;

    private async Task<bool> OpenScanDraftAsync(int number, TextLine line, int start, int length,
        PageTextRange? selection = null, Func<string, string?>? review = null, TextLine[]? selectedLines = null, bool convert = false,
        ScanTextFragment? fragment = null, Vector? initialMove = null)
    {
        if (_currentDocument?.EngineDocument is not { } source) return false;
        if (!_recognizedPages.TryGetValue(number, out var result) && line.Atoms[0].Origin != TextOrigin.EmbeddedOcr)
            return false;
        var state = _studio;
        var version = _documentVersion;
        var request = _blockRequest;
        var fromSelection = selection != null;
        var lines = selectedLines ?? HeadingAt(line);
        var original = _editSource?.EngineDocument ?? source;
        _inspection?.Cancel();
        using var job = new CancellationTokenSource();
        _inspection = job;
        var token = job.Token;
        bool Valid() => !token.IsCancellationRequested && version == _documentVersion && ReferenceEquals(state, _studio)
            && (fromSelection ? ReferenceEquals(_activeRange, selection) :
                request == _blockRequest && IsPdfEditing && number == CurrentPageNumber && !_draftChanged);
        Notice("正在检查文字边缘和相邻内容…", 0);
        var notice = _noticeGeneration;
        try
        {
            var current = await ReadTextPageAsync(number, token);
            if (!Valid()) return false;
            var inserted = GetOcrImages(number);
            IReadOnlyList<TextLine> neighbors = line.Atoms[0].Origin == TextOrigin.EmbeddedOcr && current != null
                ? current.Lines : result?.Lines ?? [];
            if (current == null || lines.Any(l => !current.Lines.Any(other => SameScanLine(other, l)) ||
                inserted.Any(i => i.Box.IntersectsWith(l.Bounds))))
                throw new InvalidDataException("选区与其他对象重叠。已保留原图。");
            PdfScanTextEditor.Candidate candidate;
            try
            {
                candidate = await Task.Run(() => PdfScanTextEditor.Inspect(original.Content, number,
                    lines, neighbors, state, token, fragment), token);
            }
            catch (InvalidDataException) when (selection != null && !convert && review == null && lines.Length == 1)
            {
                // A diagram may cross a different word of the same row. The
                // edit command may open just the selected word in that case,
                // with all of the same pixel and hidden-layer safeguards.
                var part = ScanTextFragment.Create(line, selection.Atoms);
                if (part is not { HasWordGaps: true } || part.Remaining().Length == 0) throw;
                token.ThrowIfCancellationRequested();
                fragment = part;
                candidate = await Task.Run(() => PdfScanTextEditor.Inspect(original.Content, number,
                    lines, neighbors, state, token, fragment), token);
            }
            catch (InvalidDataException) when (!fromSelection && lines.Length > 1)
            {
                // Grouping a heading is only a suggestion. If a neighbouring row
                // is unsafe or uses another style, keep just the clicked row.
                lines = [line];
                candidate = await Task.Run(() => PdfScanTextEditor.Inspect(original.Content, number,
                    lines, neighbors, state, token, fragment), token);
            }
            if (!Valid()) return false;
            var text = review == null ? candidate.Box.Text : review(candidate.Box.Text)?.ReplaceLineEndings("\n");
            if (string.IsNullOrWhiteSpace(text) || !Valid()) return false;

            _inspection = null;
            if (fromSelection)
            {
                if (CurrentPageNumber != number) SelectPage(number);
                EnterPdfEditing();
                if (!IsPdfEditing) return false;
                request = _blockRequest;
                var action = _editAction;
                await _blocksReady;
                if (!IsPdfEditing || request != _blockRequest || _editAction != action ||
                    !ReferenceEquals(state, _studio) || HasEditTarget || IsPlacingText) return false;
            }
            var sourceBlock = _editBlocks.FirstOrDefault(b => b.IsRecognition && SameScanLine(b.SourceLines.FirstOrDefault(), line));
            if (sourceBlock == null) { Notice("当前文字位置已变化，请重新选择"); return false; }
            var box = candidate.Box;
            if (fragment is not null)
            {
                lines = [fragment.Selected];
                start = 0;
                length = box.Text.Length;
            }
            DiscardDraftHistory();
            _manualLineWidth = false;
            _boxDraft = box;
            _editTarget = sourceBlock with
            {
                TextBox = box, Bounds = box.Bounds, ScanPatches = candidate.Changes,
                SourceLines = lines, ConvertOnApply = convert,
                TextAreas = box.IsOblique
                    ? lines.SelectMany(l => l.Atoms).Where(a => !a.IsSpace).Select(a => a.Quad.Bounds).ToArray()
                    : candidate.Changes.Select(c => c.Region).Distinct().ToArray()
            };
            // The move and the implicit conversion are one gesture. Preserve the source
            // bounds for paper recovery, highlights and undo, even across a mode change.
            if (initialMove is { } delta && PageSpace(number) is { } space)
                _boxDraft = box with
                {
                    X = Math.Clamp(box.X + delta.X, 0, Math.Max(0, space.Size.Width - box.Bounds.Width)),
                    Y = Math.Clamp(box.Y + delta.Y, 0, Math.Max(0, space.Size.Height - box.Bounds.Height))
                };
            _draftBounds = _boxDraft.Bounds;
            _draftChanged = HasPendingEdit();
            InitialCharacter = review != null ? 0 : Math.Clamp(start, 0, text.Length);
            InitialLength = review != null ? box.Text.Length : Math.Clamp(length, 0, text.Length - InitialCharacter);
            // Conversion is a deliberate change even without a single keystroke.
            // Undo returns to the unmodified scan and redo reopens the same draft.
            if (convert) RecordDraftStep(new(null, null, Rect.Empty, false, 0, 0));
            if (text != box.Text) UpdateDraft(text, box.Style, null, 0, text.Length, false);
            NotifyDraft();
            Notice(_draftNote = candidate.Changes.Any(c=>c.Restore?.HasShadow==true)
                ? "应用后会移除原字和投影，新文字不带阴影。按 Esc 保留原图。"
                : initialMove is not null
                ? "已移到预览位置 · 点“应用”确认 · Esc 保留原图"
                : convert
                ? fragment is not null ? "只转换选中的字词 · 可直接修改或拖动 · Esc 取消"
                    : "请核对文字、字体和颜色 · 点“应用”完成转换，按 Esc 取消"
                : fragment != null
                ? "整行无法安全分离 · 仅编辑选中的字词 · Esc 保留原图"
                : lines.Length > 1
                ? $"已选中 {lines.Length} 行 · 可直接改字或拖动 · Esc 保留原图"
                : "已在原位打开 · 可直接改字或拖动 · Esc 保留原图", 3600);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (Valid()) Notice(ex is InvalidDataException ? ex.Message : "无法安全改写选区，已保留原图。", 6700);
            return false;
        }
        finally
        {
            if (_inspection == job) _inspection = null;
            if (notice == _noticeGeneration && version == _documentVersion) Notice("");
        }
    }
}
