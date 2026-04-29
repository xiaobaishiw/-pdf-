using System.Windows;

namespace InkboardPdfStudio.Services.Documents;

public sealed class MessageBoxUnsavedChangesPromptService : IUnsavedChangesPromptService
{
    public bool ShouldSaveChanges(string documentTitle)
    {
        var title = string.IsNullOrWhiteSpace(documentTitle) ? "当前文档" : documentTitle;
        var result = MessageBox.Show(
            FormattableString.Invariant($"“{title}” 还有未保存的更改，是否先保存？"),
            "保存更改",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);

        return result == MessageBoxResult.Yes;
    }
}
