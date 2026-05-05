using System.Collections.ObjectModel;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IRecentDocumentsService
{
    ObservableCollection<DocumentCardItem> RecentDocuments { get; }
    void RecordOpened(PdfDocumentInfo document);
    void RecordClosed(PdfDocumentInfo document);
    void RemoveDocument(string filePath);
}
