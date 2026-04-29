using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IDocumentSessionStore
{
    DocumentTabSessionSnapshot? Load();
    void Save(DocumentTabSessionSnapshot snapshot);
}
