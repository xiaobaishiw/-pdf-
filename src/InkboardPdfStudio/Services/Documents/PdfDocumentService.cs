using System.IO;
using iText.Kernel.Pdf;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfDocumentService : IPdfDocumentService
{
    private readonly string _samplePath;

    public PdfDocumentService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio",
            "Samples",
            "inkboard-acceptance-sample-v2.pdf"))
    {
    }

    internal PdfDocumentService(string samplePath)
    {
        _samplePath = Path.GetFullPath(samplePath);
    }

    public InkPdfDocumentInfo LoadInitialDocument()
    {
        var samplePath = SamplePdfGenerator.EnsureSamplePdf(_samplePath);
        return LoadDocumentCore(samplePath);
    }

    public InkPdfDocumentInfo LoadDocument(string path) => LoadDocumentCore(path);

    private InkPdfDocumentInfo LoadDocumentCore(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        var pageCount = GetPageCount(fullPath);
        return new InkPdfDocumentInfo(
            fullPath,
            Path.GetFileName(fullPath),
            pageCount,
            string.Equals(fullPath, _samplePath, StringComparison.OrdinalIgnoreCase));
    }

    private static int GetPageCount(string fullPath)
    {
        using var reader = new PdfReader(fullPath);
        using var document = new PdfDocument(reader);
        return document.GetNumberOfPages();
    }
}
