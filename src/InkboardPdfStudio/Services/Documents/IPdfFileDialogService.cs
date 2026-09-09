namespace InkboardPdfStudio.Services.Documents;

public interface IPdfFileDialogService
{
    string? PickPdfFile();

    string? PickDocumentFile() => PickPdfFile();

    string? PickNewWhiteboardPath() => null;

    string? PickNewPdfPath() => null;

    // Keep the parameterless members so existing integrations and test doubles remain compatible.
    string? PickNewWhiteboardPath(string? initialDirectory) => PickNewWhiteboardPath();

    string? PickNewPdfPath(string? initialDirectory) => PickNewPdfPath();
}
