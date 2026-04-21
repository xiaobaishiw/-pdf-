using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using Size = System.Windows.Size;

namespace InkboardPdfStudio.Services;

public sealed class PdfDocumentInspectionService
{
    public int EstimatePageCount(string pdfPath)
    {
        if (!File.Exists(pdfPath))
        {
            return 0;
        }

        try
        {
            var bytes = File.ReadAllBytes(pdfPath);
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new PdfReader(stream);
            using var document = new PdfDocument(reader);
            return Math.Max(document.GetNumberOfPages(), 1);
        }
        catch
        {
            return 1;
        }
    }

    public Size GetPageSize(string pdfPath, int pageNumber)
    {
        if (!File.Exists(pdfPath))
        {
            return Size.Empty;
        }

        try
        {
            var bytes = File.ReadAllBytes(pdfPath);
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new PdfReader(stream);
            using var document = new PdfDocument(reader);
            var totalPages = document.GetNumberOfPages();
            if (totalPages <= 0)
            {
                return Size.Empty;
            }

            var safePage = Math.Clamp(pageNumber, 1, totalPages);
            var pageSize = document.GetPage(safePage).GetPageSize();
            return new Size(pageSize.GetWidth(), pageSize.GetHeight());
        }
        catch
        {
            return Size.Empty;
        }
    }
}
