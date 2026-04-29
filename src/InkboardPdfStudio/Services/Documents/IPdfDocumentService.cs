using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services.Documents;

public interface IPdfDocumentService
{
    PdfDocumentInfo LoadInitialDocument();
    PdfDocumentInfo LoadDocument(string path);
}
