using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using Microsoft.Win32;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private CancellationTokenSource? _exportJob;
    private string _exportStatus = "";
    private int _exportSheets;
    public bool ExportIndeterminate => _exportSheets == 0;
    public double ExportProgressValue { get; private set; }
    public string WorkspaceMessage => IsExporting ? _exportStatus : RecognitionMessage;
    public bool IsExporting => _exportJob != null;
    internal Task<bool> ActiveExport { get; private set; } = Task.FromResult(false);
    internal Func<SaveFileDialog, bool?> ShowExportDialog { get; set; } = dialog => dialog.ShowDialog();

    private bool ExportBoard => IsEmbeddedWhiteboardDocument
        ? _embeddedWhiteboardSnapshot?.ParentDocumentKind == DocumentKind.Whiteboard : IsWhiteboardDocument;

    internal string? ChooseExportFile(string title, string suffix, string format, string extension)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = $"{format} (*{extension})|*{extension}",
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(DocumentPath) + suffix + extension
        };
        return ShowExportDialog(dialog) == true ? dialog.FileName : null;
    }

    private void ExportDocument()
    {
        if (!HasDocument || !ExportDocumentCommand.CanExecute(null)) return;
        var version = _documentVersion;
        try
        {
            var board = ExportBoard;
            var target = ChooseExportFile("导出可编辑副本", " - 副本", board ? "Inkboard 白板" : "PDF 文件",
                board ? WhiteboardDocumentService.FileExtension : ".pdf");
            ActiveExport = target == null || _documentVersion != version
                ? Task.FromResult(false) : ExportCopyAsync(target);
        }
        catch (Exception)
        {
            Notice("无法打开导出窗口，请检查文件名和目录。");
            ActiveExport = Task.FromResult(false);
        }
    }

    internal Task<bool> ExportCopyAsync(string destination, CancellationToken token = default)
        => RunExportAsync("正在导出副本…", async ct =>
        {
            var source = DocumentPath;
            var output = ExportFile.CheckName(source, destination, ExportBoard ? WhiteboardDocumentService.FileExtension : ".pdf");
            if (IsPdfEditing && HasDraftChanges)
            {
                await _blocksReady.WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (HasDraftChanges && !await ApplyEditAsync())
                    throw new InvalidDataException(RecognitionMessage);
            }
            ct.ThrowIfCancellationRequested();
            var snapshot = PrepareDocumentSave(forCopy: true) ?? throw new InvalidDataException("当前文档无法生成副本。");
            var unchanged = !HasUnsavedChanges && !IsEmbeddedWhiteboardDocument;
            await Task.Run(() =>
            {
                if (snapshot.Whiteboard is { } board)
                    WhiteboardDocumentService.ExportCopy(source, output, board, EnsureWhiteboardSaveMatches, ct);
                else if (snapshot.Handwriting is { } state)
                    PdfHandwritingPersistenceService.ExportCopy(source, output, state, unchanged, ct);
                else throw new InvalidDataException("无法确认副本内容，已停止导出。");
            }, ct);
            return "已导出副本 · 当前文档的保存状态不变";
        }, token);

    internal void CancelExport()
    {
        if (_exportJob == null || _exportJob.IsCancellationRequested) return;
        _exportJob.Cancel();
        ShowExportProgress("正在取消导出…");
    }

    internal void ShowExportProgress(string message, int? completedSheets = null)
    {
        if (_exportJob == null) return;
        if (_exportSheets > 0 && completedSheets.HasValue)
        {
            ExportProgressValue = Math.Clamp(completedSheets.Value * 100d / _exportSheets, 0, 100);
            RaisePropertyChanged(nameof(ExportProgressValue));
        }
        _exportStatus = message;
        RaisePropertyChanged(nameof(WorkspaceMessage));
    }

    // Own one snapshot and the same write gate as Save and page operations.
    // No CompleteDocumentSave, relocation, version creation or recovery cleanup.
    internal async Task<bool> RunExportAsync(string message, Func<CancellationToken, Task<string>> export,
        CancellationToken cancellation, int sheets = 0)
    {
        if (!HasDocument || IsExporting || IsOcrBusy || cancellation.IsCancellationRequested) return false;
        if (PendingComment != null || IsCommentEditorOpen)
        {
            Notice("请先完成当前批注，再导出。");
            return false;
        }
        if (!ExportBoard && !CanModifyPdf()) return false;
        if (IsVersionBusy || IsPageOperationInProgress || IsSaving || IsApplyingEdit || !_saveGate.Wait(0))
        {
            Notice("文档正在处理，请稍后再导出。");
            return false;
        }
        var version = _documentVersion;
        string result;
        bool completed = false;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        try
        {
            _exportJob = job;
            _exportSheets = sheets;
            ExportProgressValue = 0;
            RaisePropertyChanged(nameof(ExportIndeterminate));
            RaisePropertyChanged(nameof(ExportProgressValue));
            RaisePropertyChanged(nameof(IsExporting));
            ExportDocumentCommand.RaiseCanExecuteChanged();
            ShowExportProgress(message);
            result = await export(job.Token);
            completed = true;
        }
        catch (OperationCanceledException) { result = "已取消导出"; }
        catch (Exception error)
        {
            result = (error is InvalidOperationException or InvalidDataException) && !string.IsNullOrWhiteSpace(error.Message)
                ? error.Message : "导出失败。请检查剩余空间、目录权限及文件是否被占用。";
        }
        finally
        {
            _exportJob = null;
            _exportStatus = "";
            _saveGate.Release();
            RaisePropertyChanged(nameof(IsExporting));
            _exportSheets = 0;
            ExportProgressValue = 0;
            RaisePropertyChanged(nameof(ExportIndeterminate));
            RaisePropertyChanged(nameof(ExportProgressValue));
            ExportDocumentCommand.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(WorkspaceMessage));
        }
        if (version == _documentVersion && !IsOcrBusy) Notice(result, completed ? 4800 : 7500);
        return completed;
    }
}
