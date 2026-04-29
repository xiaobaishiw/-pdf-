namespace InkboardPdfStudio.Services.Documents;

public interface IUnsavedChangesPromptService
{
    bool ShouldSaveChanges(string documentTitle);
}
