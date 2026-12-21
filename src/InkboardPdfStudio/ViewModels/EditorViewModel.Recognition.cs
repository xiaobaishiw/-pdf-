using System.Windows;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private readonly Dictionary<int, RecognizedPage> _recognizedPages = [];
    private readonly Dictionary<int, PageTextIndex> _mergedText = [];
    private CancellationTokenSource? _ocrJob;
    private bool _isOcrBusy;
    private string _recognitionMessage = "";
    private double _ocrProgress;
    private bool _selectOcrArea;
    private bool _forceOcrArea;
    private int _orientation = -1;
    private int _noticeGeneration;
    private long _recognitionGeneration;

    public bool IsOcrBusy
    {
        get => _isOcrBusy;
        private set
        {
            if (SetProperty(ref _isOcrBusy, value))
            {
                RaisePropertyChanged(nameof(OcrButtonText));
                ExportDocumentCommand?.RaiseCanExecuteChanged();
                RaisePropertyChanged(nameof(CanRequestScanEdit));
            }
        }
    }
    public string OcrButtonText => IsOcrBusy ? "取消识别" : "识别文字";
    public double OcrProgressValue { get => _ocrProgress; private set => SetProperty(ref _ocrProgress, value); }
    public string RecognitionMessage
    {
        get => _recognitionMessage;
        private set
        {
            if (SetProperty(ref _recognitionMessage, value)) RaisePropertyChanged(nameof(WorkspaceMessage));
        }
    }
    public bool IsChoosingOcrArea
    {
        get => _selectOcrArea;
        private set
        {
            if (!value) _forceOcrArea = false;
            SetProperty(ref _selectOcrArea, value);
        }
    }
    public int OcrOrientation { get => _orientation; set => SetProperty(ref _orientation, value); }
    public bool CurrentPageHasSelectableText => CurrentPageHasNativeText || HasAdditionalText(CurrentPageNumber);
    public bool HasAdditionalText(int page) => _recognizedPages.TryGetValue(page, out var cached) && cached.Count > 0;
    public bool HasPageRecognition(int page) => _recognizedPages.ContainsKey(page);
    public Task ActiveRecognition { get; private set; } = Task.CompletedTask;
    public event EventHandler? TextSurfaceChanged;

    public static IReadOnlyList<int> ParsePageRange(string range, int pages)
    {
        var result = new SortedSet<int>();
        foreach (var (first, last) in ParsePageIntervals(range, pages))
            result.UnionWith(Enumerable.Range(first, last - first + 1));
        return result.ToArray();
    }

    // OCR needs individual pages. Filtering a review list needs only membership
    // in the typed intervals, even for a large document or overlapping ranges.
    internal static (int First, int Last)[] ParsePageIntervals(string range, int pages)
    {
        var result = new List<(int, int)>();
        var text = range.Replace('，', ',').Replace('、', ',').Replace('–', '-').Replace('—', '-')
            .Replace('－', '-').Replace('至', '-');
        if (text.Any(c => c is >= '０' and <= '９'))
            text = new string(text.Select(c => c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c).ToArray());
        foreach (var part in text.Split(','))
        {
            var bounds = part.Trim().Split('-');
            if (bounds.Length > 2 || !int.TryParse(bounds[0], out var first) ||
                !int.TryParse(bounds[^1], out var last) || first <= 0 || last < first || last > pages)
                throw new FormatException($"请输入 1 至 {pages} 之间的页码，例如 1-3, 5。");
            result.Add((first, last));
        }
        return result.ToArray();
    }

    public void StartRecognition(IEnumerable<int> pages, bool force = false, Rect? region = null)
    {
        if (!HasDocument || !IsPdfDocument || IsOcrBusy || IsExporting || _currentDocument is null) return;
        if (IsPdfEditing) { Notice("请完成 PDF 编辑后再识别文字"); return; }
        var targets = pages.Distinct().Where(p => p >= 1 && p <= TotalPages).ToArray();
        if (targets.Length == 0) return;
        IsChoosingOcrArea = false;
        var pendingAreaLookup = false;
        if (!force && region is { } area && targets.Length == 1 && _textSelectionService is PdfTextSelectionService native)
        {
            // Normal box selection on a known page is synchronous. Do not create a
            // recognition job, reset its progress or discard the user's corrections.
            ++_noticeGeneration;
            IsRecognitionModeEnabled = false;
            RecognitionMessage = "";
            var page = targets[0];
            if (!_restoreOcr.IsCompleted || !native.TryGetPage(_currentDocument, page, out var analysis, out var index))
                pendingAreaLookup = true;
            else if (TrySelectKnownArea(page, area, analysis, index, OcrOrientation))
                return;
        }
        ActiveRecognition = RunRecognitionAsync(targets, force, region, pendingAreaLookup);
    }

    public void ChooseOcrArea(bool force = false)
    {
        if (!HasDocument || !IsPdfDocument || IsOcrBusy || IsPdfEditing) return;
        if (SelectedTool != EditorToolKind.Select) ToggleSelectionTool();
        ClearTextRange();
        _forceOcrArea = force;
        IsChoosingOcrArea = true;
        IsRecognitionModeEnabled = true;
        ++_noticeGeneration;
        RecognitionMessage = force ? "框选要重新识别的区域，按 Esc 取消" : "框选文字，未识别的区域将自动识别。按 Esc 取消";
    }

    public void RecognizeArea(int page, Rect displayRect, Size view)
    {
        if (_currentDocument?.EngineDocument is not { } engine || page < 1 || page > TotalPages ||
            view.Width <= 0 || view.Height <= 0) return;
        if (displayRect.Width < 6 || displayRect.Height < 6)
        {
            CancelRecognition();
            return;
        }
        var layout = engine.PageLayouts[page - 1];
        var space = new PageCoordinates(0, 0, layout.Width, layout.Height, 0);
        var area = Rect.Intersect(space.Bounds, space.FromView(displayRect, view));
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) { CancelRecognition(); return; }
        StartRecognition([page], _forceOcrArea, area);
    }

    public void CancelRecognition()
    {
        _ocrJob?.Cancel();
        if (_ocrJob is null) RecognitionMessage = "";
        else RecognitionMessage = "正在取消识别…";
        IsChoosingOcrArea = false;
        IsRecognitionModeEnabled = false;
    }

    public void ClearRecognition()
    {
        CancelRecognition();
        ForgetCorrections();
        _openPageHistory?.ClearRecognition();
        if (_latestWorkspace is { } live)
        {
            // Returning from an earlier save must not resurrect cleared OCR.
            RemoveCorrections(live.Undo);
            RemoveCorrections(live.Redo);
            _latestWorkspace = live with { Recognition = [], Lines = [], Pictures = [], Corrections = false };
        }
        _recognizedPages.Clear();
        _editedScanLines.Clear();
        _pictureText.Clear();
        InvalidateTextIndex();
        ClearTextRange();
        _pageTextSelections.Clear();
        NotifyTextSurface();
        if (IsPdfEditing && !HasEditTarget && !IsPlacingText)
        {
            _checkedScans.Add(CurrentPageNumber);
            RequestEditBlocks();
        }
        if (HasStoredOcr || !_restoreOcr.IsCompleted)
            _ = ForgetStoredOcr(clearSession: true);
        else Notice("已清除当前文档的临时识别结果");
    }

    internal void ReleaseTextSession()
    {
        if (!_applyingVersion) ResetLocalVersions();
        ResetOcrCache();
        _recognitionGeneration++;
        ++_noticeGeneration;
        _ocrJob?.Cancel();
        _ocrJob = null;
        if (_textSelectionService is PdfTextSelectionService native) native.Invalidate(_currentDocument?.EngineDocument);
        _recognizedPages.Clear();
        _editedScanLines.Clear();
        _pictureText.Clear();
        InvalidateTextIndex();
        _activeRange = null;
        IsChoosingOcrArea = IsOcrBusy = IsRecognitionModeEnabled = false;
        RecognitionMessage = "";
        ResetStudio();
        NotifyTextSurface();
    }

    private void NotifyTextSurface()
    {
        RaisePropertyChanged(nameof(CurrentPageHasSelectableText));
        MarkStateChanged();
        RaisePropertyChanged(nameof(ActiveTextRange));
        RaisePropertyChanged(nameof(HasTextRange));
        RaisePropertyChanged(nameof(HasOcrSelection));
        RaisePropertyChanged(nameof(CanCopySelectionToBox));
        RaisePropertyChanged(nameof(HasUncertainText));
        RaisePropertyChanged(nameof(CanRequestScanEdit));
        RaisePropertyChanged(nameof(SelectionEditLabel));
        RaisePropertyChanged(nameof(SelectionEditHint));
        RaisePropertyChanged(nameof(EditNoticeAtBottom));
        TextSurfaceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Notice(string message, int milliseconds = 3800)
    {
        var generation = ++_noticeGeneration;
        RecognitionMessage = message;
        if (milliseconds > 0) _ = ResetNoticeAsync(generation, milliseconds);
    }

    private async Task ResetNoticeAsync(int version, int delay)
    {
        await Task.Delay(delay);
        if (_noticeGeneration == version && !IsOcrBusy) RecognitionMessage = "";
    }

    private async Task RunRecognitionAsync(int[] targets, bool force, Rect? region, bool pendingAreaLookup, CancellationToken cancellation = default)
    {
        if (_currentDocument is not { } document || _textSelectionService is not PdfTextSelectionService native ||
            _offlineOcrService is not IPageOcrEngine recognizer) return;
        _recognitionComplete = false;
        var generation = ++_recognitionGeneration;
        var startTool = SelectedTool;
        var initialPage = CurrentPageNumber;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        _ocrJob = job;
        var token = job.Token;
        ++_noticeGeneration;
        var completed = 0;
        var count = 0;
        var failures = 0;
        var cached = 0;
        var updated = false;
        string final;
        try
        {
            await _restoreOcr.WaitAsync(token);
            if (generation != _recognitionGeneration || !ReferenceEquals(document, _currentDocument)) return;
            var orientation = OcrOrientation;
            if (!force && region is null && targets.All(n => _recognizedPages.TryGetValue(n, out var saved)
                    && saved.IsWholePage && MatchesInput(saved, GetOcrImages(n), orientation)))
            {
                // A confirmed hit needs no page analysis or progress indicator.
                _recognitionComplete = true;
                if (startTool == SelectedTool && CurrentPageNumber == initialPage && targets.Contains(initialPage) &&
                    SelectedTool != EditorToolKind.Select && CurrentPageHasSelectableText)
                    ToggleSelectionTool();
                Notice(targets.Length > 1 ? $"已复用 {targets.Length} 页识别结果" :
                    HasAdditionalText(targets[0]) ? "已使用本页识别结果，直接拖选即可复制" :
                    "此页已识别，未找到新的图片文字。可尝试「重新识别区域」。");
                return;
            }
            // A large document can evict the native index while keeping OCR
            // results. Rebuild just the index before deciding whether to scan.
            (PdfPageAnalysis Analysis, PageTextIndex Index)? prepared = null;
            if (pendingAreaLookup && region is { } area)
            {
                var version = ++_textSelectionVersion;
                var page = targets[0];
                prepared = await native.ReadPageAsync(document, page, token);
                token.ThrowIfCancellationRequested();
                if (generation != _recognitionGeneration || version != _textSelectionVersion ||
                    !ReferenceEquals(document, _currentDocument)) return;
                if (TrySelectKnownArea(page, area, prepared.Value.Analysis, prepared.Value.Index, orientation))
                    return;
            }
            if(recognizer is WindowsOfflineOcrService && !pendingAreaLookup &&
                document.EngineDocument is { } engine && targets.Length>0 &&
                !engine.PageLayouts[targets[0]-1].HasNativeText)
                NeuralOcrEngine.PrepareForPage();
            IsOcrBusy = IsRecognitionModeEnabled = true;
            OcrProgressValue = 0;
            foreach (var number in targets)
            {
                token.ThrowIfCancellationRequested();
                var num = completed;
                var label = targets.Length > 1 ? $"{num + 1}/{targets.Length} · 第 {number} 页" : $"第 {number} 页";
                RecognitionMessage = $"{label} · 分析页面";
                var progress = new Progress<OcrProgress>(p =>
                {
                    if (generation != _recognitionGeneration || token.IsCancellationRequested || !IsOcrBusy || completed != num) return;
                    var ratio = p.Total > 0 ? (double)p.Completed / p.Total : 0;
                    OcrProgressValue = Math.Max(OcrProgressValue, (num + ratio) * 100 / targets.Length);
                    RecognitionMessage = $"{label} · {p.Stage}" + (p.Total > 1 ? $" {p.Completed}/{p.Total}" : "");
                });
                try
                {
                    var result = prepared ?? await native.ReadPageAsync(document, number, token);
                    token.ThrowIfCancellationRequested();
                    var snapshots = GetOcrImages(number);
                    if (!force && _recognizedPages.TryGetValue(number, out var existing) &&
                        existing.IsWholePage && MatchesInput(existing, snapshots, orientation))
                    {
                        cached++;
                    }
                    else
                    {
                        var read = await OcrPageReader.ReadAsync(document, number, result.Analysis, recognizer, snapshots,
                            region, orientation, progress, token);
                        token.ThrowIfCancellationRequested();
                        if (generation != _recognitionGeneration || !ReferenceEquals(document, _currentDocument)) return;
                        if (region is { } patch && _recognizedPages.TryGetValue(number, out var old))
                        {
                            var sameInput = MatchesInput(old, snapshots, orientation);
                            read = read with
                            {
                                Lines = ApplyPatches(old.Lines, read.Lines),
                                IsWholePage = sameInput && old.IsWholePage,
                                CoveredAreas = !sameInput ? [patch] : old.IsWholePage ? [] :
                                    old.CoveredAreas.Where(r => !patch.Contains(r)).Append(patch).ToArray(),
                                Inserted = CombineImages(old, read)
                            };
                            if (!force) read = KeepCorrections(read, old);
                        }
                        else if (!force && _recognizedPages.TryGetValue(number, out var partial))
                            read = KeepCorrections(read, partial);
                        ForgetCorrections(number);
                        _recognizedPages[number] = read;
                        updated = true;
                        InvalidateTextIndex(number);
                        if (_activeRange?.PageNumber == number) ClearTextRange();
                    }
                    var selectedIndex = MergedPage(number, result.Index);
                    count += selectedIndex.Lines.Count(l => l.HasOcr);
                    if (region.HasValue)
                        SetTextRange(selectedIndex.Within(number, region.Value), selectedIndex);
                    NotifyTextSurface();
                }
                catch (Exception error) when (targets.Length > 1 && error is not OperationCanceledException)
                {
                    failures++;
                    DebugLog.Write($"OCR page {number} failed ({error.GetType().Name}).");
                }
                completed++;
                OcrProgressValue = 100d * completed / targets.Length;
            }

            if (startTool == SelectedTool && CurrentPageNumber == initialPage && targets.Contains(initialPage) &&
                SelectedTool != EditorToolKind.Select && CurrentPageHasSelectableText)
                ToggleSelectionTool();
            _recognitionComplete = failures == 0 && generation == _recognitionGeneration;
            final = failures > 0 ? $"完成 {completed - failures} 页，{failures} 页未能识别" :
                targets.Length > 1 ? $"已处理 {completed} 页 · 识别 {count} 行" :
                region.HasValue ? HasTextRange ? "已选中框内文字" : "框内未找到文字，可尝试扩大范围" :
                cached > 0 && count > 0 ? "已使用本页识别结果，直接拖选即可复制" :
                count > 0 && IsPdfEditing ? $"识别出 {count} 行文字，单击文字即可编辑" :
                count > 0 ? $"识别 {count} 行文字 · 现在可以拖选复制" :
                CurrentPageHasNativeText ? "已有可选文字，没有发现新的图片文字" : "未找到清晰文字，可尝试「重新识别区域」";
        }
        catch (OperationCanceledException) { final = $"识别已取消，保留已完成的 {completed} 页"; }
        catch (Exception error)
        {
            DebugLog.Write($"Offline OCR failed ({error.GetType().Name}).");
            final = error is System.IO.InvalidDataException ? error.Message : "识别失败，请检查本地模型是否完整或框选较小区域重试";
        }
        finally
        {
            if (generation == _recognitionGeneration)
            {
                IsOcrBusy = IsRecognitionModeEnabled = false;
                _ocrJob = null;
                if (updated) _ = SaveOcrSnapshot();
            }
        }
        if (generation == _recognitionGeneration && !cancellation.IsCancellationRequested) Notice(final, failures > 0 ? 8000 : 4000);
    }

    private static bool MatchesInput(RecognizedPage cached, IReadOnlyList<OcrImage> pictures, int orientation)
        => cached.Orientation == orientation && cached.Inserted.Select(i => i.Id).SequenceEqual(pictures.Select(i => i.Id));

    private bool TrySelectKnownArea(int page, Rect area, PdfPageAnalysis analysis, PageTextIndex native, int orientation)
    {
        var pictures = GetOcrImages(page);
        var covered = _recognizedPages.TryGetValue(page, out var cached) &&
            MatchesInput(cached, pictures, orientation) && cached.Covers(area);
        var index = MergedPage(page, native);
        var selection = index.Within(page, area);
        // A native heading alone does not cover an unrecognized picture in the
        // same rectangle. In that case, still recognize the mixed region.
        if (!covered)
        {
            if (selection is null || selection.HasOcr) return false;
            if (pictures.Any(p => PictureQuad(p).Bounds.IntersectsWith(area))) return false;
            if (analysis.Images.Any(p => p.Quad.Bounds.IntersectsWith(area)) &&
                !selection.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr)) return false;
        }
        SetTextRange(selection, index);
        if (selection is null) Notice("框内没有可选文字。如有遗漏，请用「重新识别区域」");
        return true;
    }

    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static TextQuad PictureQuad(OcrImage image) =>
        new PageTextOverlays.Picture(image.Id, image.Box, image.Angle).Quad;

    private static RecognizedImage[] CombineImages(RecognizedPage old, RecognizedPage page) =>
        page.Inserted.Select(next =>
        {
            var previous = old.Inserted.FirstOrDefault(x => x.Id == next.Id);
            if (previous is null) return next;
            return new RecognizedImage(next.Id, ApplyPatches(previous.LocalLines, next.LocalLines));
        }).ToArray();

    private OcrImage[] GetOcrImages(int number)
    {
        if (!_pageImageAnnotations.TryGetValue(number, out var images)) return [];
        return images.Where(i => i.Image is BitmapSource).Select(i => new OcrImage(i.ImageId,
            (BitmapSource)i.Image!, new(i.BaseX, i.BaseY, i.BaseWidth, i.BaseHeight), i.Rotation)).ToArray();
    }

    private PageTextIndex MergedPage(int page, PageTextIndex native)
    {
        if (_mergedText.TryGetValue(page, out var merged)) return merged;
        if (!_recognizedPages.TryGetValue(page, out var recognized)) return native;
        var pictures = GetOcrImages(page).Select(i => new PageTextOverlays.Picture(i.Id, i.Box, i.Angle)).ToArray();
        merged = PageTextOverlays.Merge(native, recognized, pictures);
        if (_mergedText.Count >= 24) _mergedText.Remove(_mergedText.Keys.First());
        return _mergedText[page] = merged;
    }
}
