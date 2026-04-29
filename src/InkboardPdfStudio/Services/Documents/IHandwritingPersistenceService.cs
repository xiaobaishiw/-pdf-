using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Documents;

public interface IHandwritingPersistenceService
{
    HandwritingDocumentState LoadEditableState(string pdfPath);
    void SaveEditableState(string pdfPath, HandwritingDocumentState state);
    void MergeIntoPdf(string pdfPath, HandwritingDocumentState state);
}
