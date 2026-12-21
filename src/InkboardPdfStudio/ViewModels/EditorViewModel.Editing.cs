using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private PdfDocumentInfo? _editSource;
    private PageDisplayMode _displayBeforeEditing;
    private EditorToolKind _toolBeforeEditing;
    private bool _isPdfEditing;
    private bool _isApplyingEdit;
    private string? _placeText;
    private PdfEditBlock? _editTarget;
    private PdfTextBox? _boxDraft;
    private Rect _draftBounds;
    private bool _draftChanged;
    private long _blockRequest;
    private long _editAction;
    private Task _blocksReady = Task.CompletedTask;
    private string? _draftNote;
    private bool _manualLineWidth;
    private CancellationTokenSource? _editRead;
    private Task _openingSelection = Task.CompletedTask;
    private readonly HashSet<int> _checkedScans = [];
    private long _previewRequest;
    private CancellationTokenSource? _blockJob;
    private IReadOnlyList<PdfEditBlock> _editBlocks = [];

    public bool IsPdfEditing
    {
        get => _isPdfEditing;
        private set
        {
            if (SetProperty(ref _isPdfEditing, value))
            {
                RaisePropertyChanged(nameof(EditButtonText));
                RaisePropertyChanged(nameof(ShowTextBar));
            }
        }
    }
    public bool EditNoticeAtBottom => IsPdfEditing
        ? !HasEditTarget || _draftBounds.Top < (PageSpace(CurrentPageNumber)?.Size.Height ?? 0) * .5
        : HasTextRange && _activeRange is { Quads.Count: > 0 } range &&
          range.Quads[0].Bounds.Top < _rangeSpace.Size.Height * .5;
    public string EditButtonText => IsPdfEditing ? "完成编辑" : "编辑 PDF";
    public bool IsApplyingEdit
    {
        get => _isApplyingEdit;
        private set { if (SetProperty(ref _isApplyingEdit, value)) { RaiseHistoryStateChanged(); RefreshObjectUI(); } }
    }
    public IReadOnlyList<PdfEditBlock> EditBlocks => _editBlocks;
    public PdfEditBlock? EditTarget => _editTarget;
    public PdfTextBox? BoxDraft => _boxDraft;
    public Rect DraftBounds => _draftBounds;
    public bool HasEditTarget => _editTarget is not null;
    public bool HasTextDraft => _boxDraft is not null;
    public bool HasDraftChanges => _draftChanged;
    public bool IsPlacingText => _placeText is not null;
    public bool CanRemoveEdit => _boxDraft?.SplitAt is not > 0 &&
        !(_editTarget?.JoinedIds!=null && _studio.Boxes.Any(b=>b.Id==_editTarget.Id)) &&
        (IsScanDraft || _editTarget is { Kind: PdfBlockKind.Text, TextBox: not null });
    public bool CanReadEditPage => IsPdfEditing && !ObjectMode && !IsOcrBusy && !HasEditTarget && !IsPlacingText &&
        _editBlocks.Any(b => b.Kind is PdfBlockKind.Scan or PdfBlockKind.Picture) &&
        (!_recognizedPages.TryGetValue(CurrentPageNumber, out var read) || !read.IsWholePage);
    public string EditInstruction => ObjectMode ? "拖动框选 · Ctrl 增减 · Alt 暂停吸附" : IsPlacingText ? "单击空白处添加文字 · Esc 取消" :
        _editTarget?.ScanPatches.Any(c => c.Restore?.HasShadow == true) == true ? "新文字不带阴影 · Esc 保留原图" :
        _editTarget?.ScanChange?.Fragment is not null ? "只转换选中的字词 · Ctrl+Enter 应用 · Esc 取消" :
        _boxDraft?.SplitAt > 0 ? "应用后拆为两个文本框 · 点对照检查" :
        _editTarget?.JoinedIds!=null && _editTarget.ConvertOnApply ? "应用后合为一个文本框 · Esc 取消" :
        PictureDraft && _editTarget?.ConvertOnApply==true ? "图片预览 · 应用后可撤销" :
        _editTarget?.ConvertOnApply == true ? "应用后转为可编辑文字 · Esc 取消" :
        IsScanDraft ? "拖动手柄移动 · Ctrl+Enter 原位替换" :
        HasTextDraft ? "拖动蓝色手柄移动 · Ctrl+Enter 应用" :
        HasEditTarget ? "拖动图片移动 · 拖动控制点缩放" :
        IsOcrBusy ? "正在识别本页图片文字 · Esc 取消" : "单击文字直接修改 · 拖动手柄移动或调整大小";
    public Task ActiveEditLoad => _openingSelection.IsCompleted ? _blocksReady : _openingSelection;
    public Task ContentPreview { get; private set; } = Task.CompletedTask;
    internal event EventHandler? EditViewportChanging;
    public event EventHandler? EditSurfaceChanged;
    public event EventHandler? DraftGeometryChanged;
    public int InitialCharacter { get; private set; }
    public int InitialLength { get; private set; }
    private bool SelectionIsImageText => _activeRange?.Atoms.Any(a => a.IsImageText) == true;
    public bool CanCopySelectionToBox => HasTextRange && SelectionIsImageText;
    public string SelectionEditLabel => "编辑文字";
    public string SelectionEditHint => SelectionIsImageText
        ? "点此编辑整行。要单独改字，请点“转为文本框”。也可以直接拖动选中的识别文字。"
        : "在原位置修改文字、字号、粗体、斜体及背景色";

    partial void ResetEditing()
    {
        DiscardSavePreparation();
        _blockRequest++;
        _previewRequest++;
        _editRead?.Cancel();
        _blockJob?.Cancel();
        _blockJob = null;
        _editSource = null;
        _picked=[]; _copiedBoxes=[]; _arranging=false;
        _blocksReady = _openingSelection = Task.CompletedTask;
        _checkedScans.Clear();
        _editedContent = null;
        _recentContent.Clear();
        _preparedContent = null;
        _editBlocks = [];
        if (IsPdfEditing)
        {
            PageDisplayMode = _displayBeforeEditing;
            RaisePropertyChanged(nameof(IsSinglePageMode));
            RaisePropertyChanged(nameof(IsContinuousPageMode));
        }
        IsPdfEditing = false;
        IsApplyingEdit = false;
        ResetDraft();
    }

    public void TogglePdfEditing()
    {
        if (IsPdfEditing) FinishEditing();
        else EnterPdfEditing();
    }

    public void EnterPdfEditing()
    {
        if (IsPdfEditing || !HasDocument || !IsPdfDocument || _currentDocument?.EngineDocument is null) return;
        if (!CanModifyPdf()) return;
        if (IsOcrBusy || IsPageOperationInProgress || IsSaving)
        {
            Notice("请在当前任务结束后进入编辑模式");
            return;
        }
        CancelRecognition();
        _editSource ??= _currentDocument;
        _displayBeforeEditing = PageDisplayMode;
        if (IsContinuousPageMode) EditViewportChanging?.Invoke(this, EventArgs.Empty);
        _toolBeforeEditing = SelectedTool;
        ClearAnnotationSelections();
        ClearTextRange();
        if (SelectedTool != EditorToolKind.Select) SelectTool(EditorToolKind.Select);
        SetPageDisplayMode(PageDisplayMode.SinglePage);
        SelectedRibbonTab = EditorRibbonTab.Edit;
        IsPdfEditing = true;
        RequestEditBlocks();
    }

    private bool CanModifyPdf()
    {
        if (_currentDocument?.EngineDocument?.IsWriteProtected != true) return true;
        Notice("此文件已加密或包含签名。请在有编辑权限的未签名副本中修改。", 7000);
        return false;
    }

    public void FinishEditing()
    {
        if (!IsPdfEditing || IsApplyingEdit || !FlushEditDraft()) return;
        if (PageDisplayMode != _displayBeforeEditing) EditViewportChanging?.Invoke(this, EventArgs.Empty);
        _blockRequest++;
        _editRead?.Cancel();
        _blockJob?.Cancel();
        _blockJob = null;
        _editBlocks = [];
        _picked=[]; _arranging=false;
        IsPdfEditing = false;
        ResetDraft();
        if (PageDisplayMode != _displayBeforeEditing) SetPageDisplayMode(_displayBeforeEditing);
        if (SelectedTool != _toolBeforeEditing) SelectTool(_toolBeforeEditing);
        RecognitionMessage = "";
    }

    public void CancelEditStep()
    {
        if (IsApplyingEdit) return;
        if (ObjectMode) { ClearPicked(_picked.Count==0); return; }
        if (HasEditTarget || IsPlacingText) ResetDraft();
        else FinishEditing();
    }

    private void RequestEditBlocks(bool preserveDraft = false)
    {
        DropPendingWork();
        if (!IsPdfEditing) return;
        if (_seekingHistory)
        {
            _refreshHistoryBlocks = true;
            if (HasEditTarget || IsPlacingText) ResetDraft();
            return;
        }
        var pending = _editRead == null ? Task.CompletedTask : ActiveRecognition;
        _editRead?.Cancel();
        _blockJob?.Cancel();
        _editBlocks = [];
        _picked=[];
        if (!preserveDraft) ResetDraft();
        if (_editSource?.EngineDocument is not { } original || CurrentPageNumber < 1 || CurrentPageNumber > original.PageCount) return;
        var page = CurrentPageNumber;
        var state = _studio;
        var job = new CancellationTokenSource();
        _blockJob = job;
        _blocksReady = FetchAsync(++_blockRequest);

        async Task FetchAsync(long request)
        {
            try
            {
                await pending.WaitAsync(job.Token);
                await _restoreOcr.WaitAsync(job.Token);
                async Task<IReadOnlyList<PdfEditBlock>> ReadBlocks()
                {
                    var ocr = _recognizedPages.TryGetValue(page, out var cached) ? cached.Lines : [];
                    return await Task.Run(() => PdfEditBlocks.Read(original.Content, page, state, ocr, job.Token), job.Token);
                }
                var result = await ReadBlocks();
                job.Token.ThrowIfCancellationRequested();
                if (result.Any(b => b.Kind == PdfBlockKind.Scan) && !result.Any(b => b.Kind is PdfBlockKind.Text or PdfBlockKind.Recognized) &&
                    !_recognizedPages.ContainsKey(page) && !IsOcrBusy && !IsPlacingText && !HasEditTarget &&
                    _checkedScans.Add(page))
                {
                    await ReadForEditingAsync(page, job.Token);
                    job.Token.ThrowIfCancellationRequested();
                    if (_recognizedPages.ContainsKey(page)) result = await ReadBlocks();
                }
                if (request != _blockRequest || !IsPdfEditing || page != CurrentPageNumber || job.IsCancellationRequested) return;
                _editBlocks = result;
                RaisePropertyChanged(nameof(EditBlocks));
                RaisePropertyChanged(nameof(CanReadEditPage));
                RaisePropertyChanged(nameof(EditInstruction));
                EditSurfaceChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                DebugLog.Write($"Page analysis failed ({ex.GetType().Name}).");
                if (request == _blockRequest) Notice("本页结构复杂，无法安全定位可编辑区块，已保留原版");
            }
            finally
            {
                if (_blockJob == job) _blockJob = null;
                job.Dispose();
            }
        }
    }

    private async Task ReadForEditingAsync(int number, CancellationToken token)
    {
        if (!IsPdfEditing || number != CurrentPageNumber || IsOcrBusy || IsApplyingEdit) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _editRead = request;
        try
        {
            ActiveRecognition = RunRecognitionAsync([number], false, null, false, request.Token);
            RaisePropertyChanged(nameof(CanReadEditPage));
            RaisePropertyChanged(nameof(EditInstruction));
            await ActiveRecognition;
        }
        finally
        {
            if (_editRead == request) _editRead = null;
            if (request.IsCancellationRequested && !_recognizedPages.ContainsKey(number)) _checkedScans.Remove(number);
            RaisePropertyChanged(nameof(EditInstruction));
            RaisePropertyChanged(nameof(CanReadEditPage));
        }
    }

    public async Task ReadEditPageAsync()
    {
        if (!CanReadEditPage) return;
        var page = CurrentPageNumber;
        var version = _blockRequest;
        _checkedScans.Add(page);
        await ReadForEditingAsync(page, CancellationToken.None);
        if (version != _blockRequest || !IsPdfEditing || HasEditTarget || IsPlacingText) return;
        RequestEditBlocks();
        await _blocksReady;
    }

    public void EditSelectedText()
    {
        var range = _activeRange;
        if (range == null || range.Atoms.Count == 0) return;
        if (SelectionIsImageText)
        {
            _openingSelection = EditScanLineAsync();
            return;
        }
        if (range.PageNumber != CurrentPageNumber) SelectPage(range.PageNumber);
        EnterPdfEditing();
        if (IsPdfEditing) _openingSelection = SelectNativeRangeAsync(range, _blockRequest, _editAction);
    }

    public void ConvertSelectedToTextBox()
    {
        if (_activeRange == null || !SelectionIsImageText) return;
        _openingSelection = EditScanLineAsync(convert: true);
    }

    public void CopySelectedToTextBox()
    {
        if (_activeRange is not { } range) return;
        if (range.PageNumber != CurrentPageNumber) SelectPage(range.PageNumber);
        BeginAddText(range.Text);
        if (IsPlacingText) Notice("正在添加副本，原图保持不变。若要修改原图，请按 Esc 后选择“编辑文字”。", 4500);
    }

    private async Task SelectNativeRangeAsync(PageTextRange range, long version, long action)
    {
        bool Current() => IsPdfEditing && version == _blockRequest && _editAction == action && !HasEditTarget && !IsPlacingText;
        try
        {
            await _blocksReady;
            if (!Current()) return;
            var first = range.Atoms[0].Quad.Center;
            var target = _editBlocks.Where(b => b.TextBox != null && (b.Contains(first) || b.Covers(first)))
                .OrderByDescending(b => b.Covers(first)).ThenByDescending(b => b.Editable)
                .ThenBy(b => b.Bounds.Width * b.Bounds.Height).FirstOrDefault();
            if (target != null && !target.Editable)
            {
                Notice(target.ReadOnlyReason!, 6200);
                return;
            }
            if (target == null || range.Atoms.Any(a => !a.IsSpace && !target.Covers(a.Quad.Center) &&
                    (target.SourceLines.Count > 0 || !target.Contains(a.Quad.Center))))
            {
                target = PdfParagraphs.JoinSelection(_editBlocks, range);
                if (target == null)
                {
                    Notice("选区跨越不同栏、表格或独立区块，请在同一段内选择。", 6200);
                    return;
                }
            }
            var lines = target.SourceLines;
            if (lines.Count == 0 && await ReadTextPageAsync(range.PageNumber) is { } page)
                lines = page.Lines.Where(l => l.Atoms.Any(a => target.Contains(a.Quad.Center))).ToArray();
            if (!Current()) return;
            var (start, length) = SelectionOffsets(target.TextBox!.Text, lines, range);
            if (target.JoinedIds != null && length == 0)
            {
                Notice("无法精确定位这段文字，请缩小选择范围。");
                return;
            }
            SelectVerifiedBlock(target, start, length);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            DebugLog.Write($"Inline edit selection failed ({ex.GetType().Name}).");
            if (Current()) Notice("文字位置已变化，请重新单击要修改的文字。");
        }
    }

    private static (int Start, int Length) SelectionOffsets(string text, IReadOnlyList<TextLine> lines, PageTextRange range)
    {
        var selected = string.Concat(range.Atoms.Select(a => a.Value).SelectMany(s => s).Where(c => !char.IsWhiteSpace(c)));
        if (selected.Length == 0) return (0, 0);
        var offsets = Enumerable.Range(0, text.Length).Where(i => !char.IsWhiteSpace(text[i])).ToArray();
        var compact = new string(offsets.Select(i => text[i]).ToArray());
        var start = compact.IndexOf(selected, StringComparison.Ordinal);
        if (start < 0) return (0, 0);
        if (compact.IndexOf(selected, start+1, StringComparison.Ordinal) >= 0)
        {
            // Repeated words are resolved by their glyph position, not by the
            // first equal substring. PDF and paragraph whitespace can differ.
            var point = range.Atoms.First(a => !a.IsSpace).Quad.Center;
            var centers = lines.SelectMany(l => l.Atoms)
                .SelectMany(a => a.Value.Where(c => !char.IsWhiteSpace(c)).Select(_ => a.Quad.Center)).ToArray();
            if (centers.Length == compact.Length)
            {
                var best = double.PositiveInfinity;
                for (var i = start; i >= 0; i = compact.IndexOf(selected, i+1, StringComparison.Ordinal))
                {
                    var distance = (point - centers[i]).LengthSquared;
                    if (distance < best) { start = i; best = distance; }
                }
            }
        }
        return (offsets[start], offsets[start + selected.Length - 1] - offsets[start] + 1);
    }

    public void BeginAddText(string initial = "")
    {
        if (!IsPdfEditing) EnterPdfEditing();
        if (!IsPdfEditing || IsApplyingEdit || !FlushEditDraft()) return;
        ResetDraft();
        _arranging=false; _picked=[];
        _placeText = initial.ReplaceLineEndings("\n");
        NotifyDraft();
    }

    public void PlaceText(Point location)
    {
        if (!IsPdfEditing || _placeText is null || PageSpace(CurrentPageNumber) is not { } space) return;
        var text = _placeText;
        var size = Math.Min(14, Math.Max(5, space.Size.Height * .09));
        var width = Math.Min(Math.Max(125, size * Math.Min(24, Math.Max(14, text.Length + 1))), space.Size.Width);
        var height = Math.Min(Math.Max(size * 1.55, size * 1.22 * (1 + text.Count(c => c == '\n'))), space.Size.Height);
        var left = Math.Clamp(location.X, 0, space.Size.Width - width);
        var top = Math.Clamp(location.Y, 0, space.Size.Height - height);
        var style = PdfTextStyle.Default with { Family = PdfEditFonts.Available.FirstOrDefault() ?? "Arial", Size = size };
        var box = new PdfTextBox(Guid.NewGuid().ToString("N"), CurrentPageNumber, text, left, top, width, height, style);
        _placeText = null;
        _editTarget = new(box.Id, CurrentPageNumber, box.Bounds, PdfBlockKind.Text, null);
        _boxDraft = box;
        _draftBounds = box.Bounds;
        _draftChanged = HasPendingEdit();
        SchedulePdfRecovery();
        InitialCharacter = text.Length;
        InitialLength = 0;
        if (_draftChanged) RecordDraftStep(new(null, null, Rect.Empty, false, 0, 0));
        NotifyDraft();
    }

    public bool SelectEditBlock(PdfEditBlock block, int start = 0, int length = 0) =>
        _editBlocks.Contains(block) && SelectVerifiedBlock(block, start, length);

    private bool SelectVerifiedBlock(PdfEditBlock block, int start, int length)
    {
        if (!IsPdfEditing || IsApplyingEdit || block.Page != CurrentPageNumber) return false;
        if (!block.Editable) { Notice(block.ReadOnlyReason!); return false; }
        if (block.TextBox?.Locked==true)
        {
            Notice("文本框已锁定，请在「多选」中选中后点「解锁」。");return false;
        }
        if (ObjectMode)ClearPicked(true);
        if (_editTarget == block) return true;
        if (_draftChanged) { Notice("请先应用当前更改，或按 Esc 放弃"); return false; }
        _editAction++;
        _inspection?.Cancel();
        _placeText = null;
        if (block.IsRecognition)
        {
            if (block.SourceLines.Count == 0) return false;
            _openingSelection = OpenScanDraftAsync(block.Page, block.SourceLines[0], start, length);
            return true;
        }
        DiscardDraftHistory();
        ClearDraftNote();
        _manualLineWidth = false;
        _editTarget = block;
        _boxDraft = block.TextBox;
        _draftBounds = block.Bounds;
        InitialCharacter = start;
        InitialLength = length;
        NotifyDraft();
        if (block.FontNote != null) Notice(_draftNote = block.FontNote, 5500);
        return true;
    }

    public void SetDraftPosition(Rect bounds)
    {
        if (!HasEditTarget || IsApplyingEdit || bounds == _draftBounds || bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1 ||
            !double.IsFinite(bounds.X + bounds.Y + bounds.Width + bounds.Height) ||
            PageSpace(CurrentPageNumber) is not { } space) return;
        var limit = space.Bounds;
        limit.Inflate(.05, .05);
        if (!limit.Contains(bounds)) return;
        if (!space.Bounds.Contains(bounds)) bounds.Intersect(space.Bounds);
        if (bounds == _draftBounds) return;
        PdfTextBox? next = null;
        if (_boxDraft is { } box)
        {
            // An oblique rectangle cannot be recovered from its envelope
            // (at 45 degrees there are infinitely many solutions). Envelope
            // gestures translate only. The grips pass script coordinates.
            if (box.IsOblique)
            {
                if (Math.Abs(bounds.Width - box.Bounds.Width) > .05 ||
                    Math.Abs(bounds.Height - box.Bounds.Height) > .05) return;
                var moved = box with { X = bounds.X, Y = bounds.Y };
                ChangeFrame(moved.Bounds, moved);
                return;
            }
            var vertical = Math.Abs(box.Rotation) == 90;
            next = box with
            {
                X = bounds.X, Y = bounds.Y,
                Width = vertical ? bounds.Height : bounds.Width,
                Height = vertical ? bounds.Width : bounds.Height
            };
        }
        ChangeFrame(bounds, next);
    }

    internal void SetObliqueFrame(PdfTextBox start, Rect local)
    {
        if (!HasEditTarget || IsApplyingEdit || _boxDraft is not { IsOblique: true } current ||
            start.Id != current.Id || start.Rotation != current.Rotation || local.IsEmpty ||
            local.Width < 1 || local.Height < 1 || !double.IsFinite(local.X + local.Y + local.Width + local.Height) ||
            PageSpace(current.PageNumber) is not { } page) return;
        var box = start.Reframe(local);
        if (box == current || !page.Bounds.Contains(box.Bounds)) return;
        ChangeFrame(box.Bounds, box);
    }

    private void ChangeFrame(Rect bounds, PdfTextBox? frame)
    {
        var before = CaptureDraft();
        if (_boxDraft != null && frame != null && Math.Abs(_boxDraft.Width - frame.Width) > .05)
            _manualLineWidth = true;
        _draftBounds = bounds;
        _boxDraft = frame;
        DraftChanged();
        RecordDraftStep(before);
        RaisePropertyChanged(nameof(EditNoticeAtBottom));
        DraftGeometryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateDraft(string text, PdfTextStyle style, IReadOnlyList<TextStyleSpan>? spans = null) =>
        UpdateDraft(text, style, spans, text.Length, 0, false);

    internal void UpdateDraft(string text, PdfTextStyle style, IReadOnlyList<TextStyleSpan>? spans,
        int start, int length, bool typing)
    {
        if (_boxDraft is not { } box || IsApplyingEdit) return;
        var value = text.ReplaceLineEndings("\n");
        var formatting = spans ?? (text == box.Text && box.Style == style ? box.Formatting : []);
        if (value == box.Text && style == box.Style && box.Formatting.SequenceEqual(formatting)) return;
        var before = CaptureDraft();
        var next = box with { Text = value, Style = style, Formatting = formatting, SplitAt = value == box.Text ? box.SplitAt : 0 };
        _boxDraft = FitSingleLine(next);
        _draftBounds = _boxDraft.Bounds;
        SetDraftSelection(start, length);
        DraftChanged();
        var position = Math.Min(start, before.Start);
        var longer = value.Length > box.Text.Length ? value : box.Text;
        RecordDraftStep(before, typing && Math.Abs(value.Length - box.Text.Length) == 1 &&
            before.Length == 0 && length == 0 && Math.Abs(start - before.Start) <= 1 &&
            (uint)position < longer.Length && longer[position] != '\n' && style == box.Style);
        if (box.Width != _boxDraft.Width || box.Style != style || box.Tracking != 0)
            DraftGeometryChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool HasPendingEdit()
    {
        if (_editTarget is not { } target) return false;
        if (_boxDraft is not { } box) return target.ConvertOnApply || _draftBounds != target.Bounds;
        if (target.ConvertOnApply) return true;
        // Position and style are provisional until there is text to insert. In-place
        // scan edits also remove pixels, so they must never be treated as an insertion.
        if (target.TextBox is not { } original)
            return target.ScanChange is not null || !string.IsNullOrWhiteSpace(box.Text);
        return _draftBounds != target.Bounds || box.Text != original.Text || box.Style != original.Style ||
            box.LineSpacing != original.LineSpacing || box.FirstBaseline != original.FirstBaseline ||
            box.TrackingEm != original.TrackingEm || box.Paragraph != original.Paragraph || box.SplitAt != original.SplitAt ||
            !box.Formatting.SequenceEqual(original.Formatting);
    }

    private void DraftChanged()
    {
        ClearEditWarning();
        var wasChanged = _draftChanged;
        _draftChanged = HasPendingEdit();
        SchedulePdfRecovery();
        PrepareWhenIdle();
        if (_draftChanged != wasChanged) RaisePropertyChanged(nameof(EditInstruction));
        RaisePropertyChanged(nameof(HasDraftChanges));
        RaisePropertyChanged(nameof(CanFitOriginalWidth));
        RaisePropertyChanged(nameof(CanFitParagraph));
        RaisePropertyChanged(nameof(CanFlowParagraph));
        RaisePropertyChanged(nameof(HasUnsavedChanges));
    }

    private void ClearDraftNote()
    {
        if (_draftNote != null && _draftNote == RecognitionMessage) Notice("", 0);
        _draftNote = null;
    }

    private void ResetDraft()
    {
        DropPendingWork();
        DiscardDraftHistory();
        ClearDraftNote();
        ++_editAction;
        _inspection?.Cancel();
        ClearEditWarning();
        _placeText = null;
        _manualLineWidth = false;
        _editTarget = null;
        _boxDraft = null;
        _draftBounds = Rect.Empty;
        _draftChanged = false;
        SchedulePdfRecovery();
        InitialCharacter = InitialLength = 0;
        NotifyDraft();
    }

    private void NotifyDraft()
    {
        RefreshObjectUI();
        foreach (var name in new[] {nameof(EditNoticeAtBottom),nameof(IsPlacingText),nameof(PictureDraft),nameof(EditTarget),nameof(HasEditTarget),nameof(BoxDraft),
            nameof(CanFitOriginalWidth),nameof(CanFitParagraph),nameof(CanFlowParagraph),nameof(HasTextDraft),nameof(EditInstruction),nameof(IsScanDraft),nameof(CanReadEditPage),nameof(CanRemoveEdit),nameof(HasDraftChanges),nameof(HasUnsavedChanges)})
            RaisePropertyChanged(name);
        EditSurfaceChanged?.Invoke(this, EventArgs.Empty);
    }
}
