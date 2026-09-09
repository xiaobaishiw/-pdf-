using System.IO;
using Microsoft.Win32;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfFileDialogService : IPdfFileDialogService
{
    public string? PickPdfFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "\u6253\u5F00 PDF",
            Filter = "PDF \u6587\u4EF6 (*.pdf)|*.pdf",
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickDocumentFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开文档",
            Filter = "支持的文档 (*.pdf;*.inkboard)|*.pdf;*.inkboard|白板文件 (*.inkboard)|*.inkboard|PDF 文件 (*.pdf)|*.pdf",
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickNewWhiteboardPath()
        => PickNewWhiteboardPath(null);

    public string? PickNewWhiteboardPath(string? initialDirectory)
    {
        var dialog = new SaveFileDialog
        {
            Title = "新建白板",
            Filter = "Inkboard 白板 (*.inkboard)|*.inkboard",
            DefaultExt = ".inkboard",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = "未命名白板.inkboard",
        };

        SetInitialDirectory(dialog, initialDirectory);
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickNewPdfPath()
        => PickNewPdfPath(null);

    public string? PickNewPdfPath(string? initialDirectory)
    {
        var dialog = new SaveFileDialog
        {
            Title = "新建空白 PDF",
            Filter = "PDF 文件 (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = "未命名文档.pdf",
        };

        SetInitialDirectory(dialog, initialDirectory);
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static void SetInitialDirectory(FileDialog dialog, string? initialDirectory)
    {
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }
    }
}
