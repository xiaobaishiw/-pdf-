using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfDocumentCreationService
{
    void Create(string path, PdfCreationOptions options);
}

