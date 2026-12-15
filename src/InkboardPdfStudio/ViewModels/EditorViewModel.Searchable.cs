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
        state with { FileRevision = _pdfRevision, EditedContent = _editedContent };

    public async Task<bool> ExportSearchableAsync(string destination, CancellationToken cancellation = default)
    {
        if (!IsPdfDocument || !HasDocument || _currentDocument is not { } original ||
            IsOcrBusy || IsPdfEditing || IsPageOperationInProgress) return false;
        var path = DocumentPath;
        if (!CanModifyPdf()) return false;
        var start = _documentVersion;
        if (PathsEqual(destination, path))
        {
            Notice("请为可搜索副本选择不同于原文件的名称");
            return false;
        }
        try
        {
            using var registration = cancellation.Register(() => _ocrJob?.Cancel());
            cancellation.ThrowIfCancellationRequested();
            _recognitionComplete = false;
            StartRecognition(Enumerable.Range(1, TotalPages));
            await ActiveRecognition;
            if (!_recognitionComplete || start != _documentVersion || !ReferenceEquals(original, _currentDocument)) return false;
            cancellation.ThrowIfCancellationRequested();

            var version = _documentChangeVersion;
            using var job = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var token = job.Token;
            var generation = ++_recognitionGeneration;
            ++_noticeGeneration;
            _ocrJob = job;
            IsOcrBusy = true;
            RecognitionMessage = "正在为副本加入可搜索文字…";
            OcrProgressValue = 0;
            try
            {
                var lines = new Dictionary<int, TextLine[]>();
                var total = TotalPages;
                for (var p = 1; p <= total; p++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!HasAdditionalText(p)) continue;
                    var index = await ReadTextPageAsync(p, token);
                    if (index is null) return false;
                    lines[p] = index.Lines.Where(l => l.HasOcr).ToArray();
                    OcrProgressValue = p * 80d / total;
                }
                await _saveGate.WaitAsync(token);
                try
                {
                    if (start != _documentVersion || version != _documentChangeVersion)
                        throw new InvalidOperationException("导出期间文档已改变，请重试。");
                    var snapshot = ForPdfWrite(BuildHandwritingDocumentState());
                    var count = await Task.Run(() =>
                        PdfHandwritingPersistenceService.ExportSearchable(path, destination, snapshot, lines, token), token);
                    if (generation != _recognitionGeneration) return true;
                    OcrProgressValue = 100;
                    Notice($"已导出 {Path.GetFileName(destination)} · 新增 {count} 个可搜索字符", 6500);
                    return true;
                }
                finally { _saveGate.Release(); }
            }
            finally
            {
                if (generation == _recognitionGeneration)
                {
                    _ocrJob = null;
                    IsOcrBusy = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (start == _documentVersion) Notice("已取消导出");
        }
        catch (Exception ex)
        {
            if (start == _documentVersion)
                Notice(ex is InvalidOperationException or InvalidDataException ? ex.Message :
                    "无法导出可搜索副本，请检查可用空间和目标文件的写入权限。", 8000);
        }
        return false;
    }
}
