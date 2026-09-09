using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IWhiteboardRecoveryService
{
    void Save(string sourcePath, WhiteboardDocument document);
    WhiteboardDocument? LoadNewerThanSource(string sourcePath);
    void Delete(string sourcePath);
}
