using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IWhiteboardDocumentService
{
    WhiteboardDocument Create(string path, WhiteboardCreationOptions? options = null);
    WhiteboardDocument Load(string path);
    void Save(string path, WhiteboardDocument document);
}
