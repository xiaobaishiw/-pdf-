namespace InkboardPdfStudio.Services.Documents;

public interface IUnsavedChangesPromptService
{
    UnsavedChangesDecision ConfirmClose(string documentTitle);
}

public enum UnsavedChangesDecision
{
    Save,
    DontSave,
    Cancel,
}
