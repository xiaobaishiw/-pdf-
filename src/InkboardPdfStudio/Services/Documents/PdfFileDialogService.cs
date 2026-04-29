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
}
