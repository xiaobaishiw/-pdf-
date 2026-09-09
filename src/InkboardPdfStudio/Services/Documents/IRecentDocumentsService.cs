using System.Collections.ObjectModel;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IRecentDocumentsService
{
    ObservableCollection<DocumentCardItem> RecentDocuments { get; }
    void RecordOpened(PdfDocumentInfo document);
    void RecordClosed(PdfDocumentInfo document);
    void RemoveDocument(string filePath);

    void ReplaceDocumentPath(string previousPath, string currentPath, string? title = null)
    {
    }

    void RecordOpened(string filePath, string title)
        => RecordOpened(new PdfDocumentInfo(filePath, title, 1, false));

    void RecordClosed(string filePath, string title)
        => RecordClosed(new PdfDocumentInfo(filePath, title, 1, false));
}
