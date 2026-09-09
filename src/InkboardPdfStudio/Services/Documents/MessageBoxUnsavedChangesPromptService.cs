using System.Windows;

namespace InkboardPdfStudio.Services.Documents;

public sealed class MessageBoxUnsavedChangesPromptService : IUnsavedChangesPromptService
{
    public UnsavedChangesDecision ConfirmClose(string documentTitle)
    {
        var title = string.IsNullOrWhiteSpace(documentTitle) ? "当前文件" : documentTitle;
        var result = MessageBox.Show(
            FormattableString.Invariant($"“{title}”还有未保存的更改。\n\n是否在关闭前保存？"),
            "保存文件",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Yes);

        return result switch
        {
            MessageBoxResult.Yes => UnsavedChangesDecision.Save,
            MessageBoxResult.No => UnsavedChangesDecision.DontSave,
            _ => UnsavedChangesDecision.Cancel,
        };
    }
}
