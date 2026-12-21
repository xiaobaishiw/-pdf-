using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private PdfFileRevision? _pdfRevision;
    private Task<byte[]>? _editedContent;
    private bool _recognitionComplete;

    private HandwritingDocumentState ForPdfWrite(HandwritingDocumentState state) =>
        state with
        {
            FileRevision = _pdfRevision, EditedContent = _editedContent,
            RestoredLayout = _viewing != null && _editSource?.EngineDocument is { } verified
                ? PdfPagePlan.FromVersion(verified) : null
        };

    internal int PagesWithOcrText => _recognizedPages.Count(entry =>
        entry.Key > 0 && entry.Key <= TotalPages && entry.Value.Count > 0);

    // Avoid asking for a destination or starting a potentially long OCR
    // pass if the document cannot be exported in its current state.
    private bool CanRequestSearchCopy()
    {
        if (!IsPdfDocument || !HasDocument || IsOcrBusy || _ocrJob != null || IsExporting || IsPdfEditing) return false;
        if (PendingComment != null || IsCommentEditorOpen)
        {
            Notice("请先完成当前批注，再导出。");
            return false;
        }
        if (IsVersionBusy || IsPageOperationInProgress || IsSaving || IsApplyingEdit)
        {
            Notice("文档正在处理，请稍后再导出。");
            return false;
        }
        return CanModifyPdf();
    }

    internal void ChooseSearchableCopy(bool recognizeAll)
    {
        if (!CanRequestSearchCopy())
        {
            if (!IsExporting && _ocrJob == null) ActiveExport = Task.FromResult(false);
            return;
        }
        var version = ReviewRevision;
        try
        {
            var action = recognizeAll ? "识别全部后导出" : "仅使用已有识别结果";
            var destination = ChooseExportFile($"导出可搜索副本 · {action} · 保留全部 {TotalPages} 页",
                " - 可搜索", "PDF 文档", ".pdf");
            if (destination == null || version != ReviewRevision)
            {
                if (destination != null) Notice("文档或识别结果已更新，请重新选择导出。");
                ActiveExport = Task.FromResult(false);
                return;
            }
            ActiveExport = ExportSearchableCoreAsync(destination, recognizeAll, default);
        }
        catch (Exception)
        {
            ActiveExport = Task.FromResult(false);
            Notice("无法打开导出窗口，请检查文件名和目录。");
        }
    }

    public Task<bool> ExportSearchableAsync(string destination, CancellationToken cancellation = default) =>
        ExportSearchableCoreAsync(destination, true, cancellation);

    internal Task<bool> ExportAvailableTextAsync(string destination, CancellationToken cancellation = default) =>
        ExportSearchableCoreAsync(destination, false, cancellation);

    private async Task<bool> ExportSearchableCoreAsync(string destination, bool recognizeAll,
        CancellationToken cancellation)
    {
        if (!CanRequestSearchCopy() || _currentDocument is not { } original) return false;
        var path = DocumentPath;
        var start = _documentVersion;
        try
        {
            if (PathsEqual(destination, path))
                throw new InvalidOperationException("请为可搜索副本选择不同于原文件的名称。");
            var output = ExportFile.CheckName(path, destination, ".pdf");
            cancellation.ThrowIfCancellationRequested();
            if (recognizeAll)
            {
                _recognitionComplete = false;
                StartRecognition(Enumerable.Range(1, TotalPages));
                var scan = _ocrJob;
                using var registration = cancellation.Register(() =>
                {
                    try { scan?.Cancel(); }
                    catch (ObjectDisposedException) { }
                });
                await ActiveRecognition;
                if (!_recognitionComplete) return false;
            }
            else await _restoreOcr.WaitAsync(cancellation);

            if (start != _documentVersion || !ReferenceEquals(original, _currentDocument) || IsPdfEditing)
                return false;
            cancellation.ThrowIfCancellationRequested();
            var pages = _recognizedPages.Keys.Where(n => n > 0 && n <= TotalPages && HasAdditionalText(n)).Order().ToArray();
            if (!recognizeAll && pages.Length == 0)
                throw new InvalidOperationException("没有可用的识别结果。请先识别需要的页面或区域。");

            return await RunExportAsync("正在准备可搜索副本…", async token =>
            {
                FinalizeActiveInkGesture("export searchable");
                var revision = ReviewRevision;
                var lines = new Dictionary<int, TextLine[]>();
                for (int i = 0; i < pages.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var number = pages[i];
                    ShowExportProgress($"正在整理识别结果 {i + 1} / {pages.Length} · 原第 {number} 页", i);
                    var index = await ReadTextPageAsync(number, token);
                    if (index == null || revision != ReviewRevision || IsPdfEditing ||
                        !ReferenceEquals(original, _currentDocument))
                        throw new InvalidOperationException("导出期间文档已改变，请重新选择导出。");
                    if (!_recognizedPages.TryGetValue(number, out var cached) || cached.Space != index.Space)
                        throw new InvalidDataException($"第 {number} 页的尺寸或方向已改变，请重新识别后再导出。");
                    var rows = index.Lines.Where(l => l.HasOcr && !l.Excluded).ToArray();
                    if (rows.Length > 0) lines.Add(number, rows);
                }
                if (!recognizeAll && lines.Count == 0)
                    throw new InvalidOperationException("当前没有可以加入的识别文字。");
                token.ThrowIfCancellationRequested();
                var snapshot = ForPdfWrite(BuildHandwritingDocumentState());
                var total = TotalPages;
                ShowExportProgress("正在写入并检查可搜索副本…", pages.Length);
                var count = await Task.Run(() => PdfHandwritingPersistenceService.ExportSearchable(
                    path, output, snapshot, lines, token), token);
                return count > 0
                    ? $"已导出 {total} 页副本 · {lines.Count} 页加入 {count} 个可搜索字符"
                    : $"已导出 {total} 页副本 · 未发现可新增的识别文字";
            }, cancellation, sheets: pages.Length + 1);
        }
        catch (OperationCanceledException)
        {
            if (start == _documentVersion) Notice("已取消导出");
        }
        catch (Exception ex)
        {
            if (start == _documentVersion)
                Notice(ex is InvalidOperationException or InvalidDataException ? ex.Message :
                    "无法导出可搜索副本，请检查文件名和目录。", 8000);
        }
        return false;
    }
}
