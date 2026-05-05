using System.IO;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using WpfColor = System.Windows.Media.Color;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PageOperationService : IPageOperationService
{
    public void InsertBlankPage(string pdfPath, int afterPage, double width, double height)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        var page = pdfDoc.AddNewPage(new PageSize((float)width, (float)height));
        var targetIndex = Math.Min(afterPage + 1, pdfDoc.GetNumberOfPages());
        if (targetIndex < pdfDoc.GetNumberOfPages())
        {
            pdfDoc.MovePage(pdfDoc.GetNumberOfPages(), targetIndex);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void InsertLinedPage(string pdfPath, int afterPage, double width, double height, double lineSpacing)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        var page = pdfDoc.AddNewPage(new PageSize((float)width, (float)height));
        var canvas = new PdfCanvas(page);

        canvas.SaveState();
        canvas.SetStrokeColor(new DeviceRgb(200, 200, 210));
        canvas.SetLineWidth(0.5f);

        var margin = 40f;
        var y = (float)height - margin;
        while (y > margin)
        {
            canvas.MoveTo(margin, y);
            canvas.LineTo((float)width - margin, y);
            y -= (float)lineSpacing;
        }

        canvas.Stroke();
        canvas.RestoreState();

        var targetIndex = Math.Min(afterPage + 1, pdfDoc.GetNumberOfPages());
        if (targetIndex < pdfDoc.GetNumberOfPages())
        {
            pdfDoc.MovePage(pdfDoc.GetNumberOfPages(), targetIndex);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void InsertPageFromImage(string pdfPath, int afterPage, string imagePath)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        var imageData = ImageDataFactory.Create(imagePath);
        var pageWidth = imageData.GetWidth();
        var pageHeight = imageData.GetHeight();
        var page = pdfDoc.AddNewPage(new PageSize(pageWidth, pageHeight));
        var canvas = new PdfCanvas(page);
        var imageXObject = new iText.Kernel.Pdf.Xobject.PdfImageXObject(imageData);
        canvas.AddXObjectWithTransformationMatrix(imageXObject, pageWidth, 0, 0, pageHeight, 0, 0);

        var targetIndex = Math.Min(afterPage + 1, pdfDoc.GetNumberOfPages());
        if (targetIndex < pdfDoc.GetNumberOfPages())
        {
            pdfDoc.MovePage(pdfDoc.GetNumberOfPages(), targetIndex);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void DeletePage(string pdfPath, int pageNumber)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        if (pageNumber < 1 || pageNumber > pdfDoc.GetNumberOfPages())
        {
            return;
        }

        pdfDoc.RemovePage(pageNumber);
        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void MovePage(string pdfPath, int fromPage, int toPage)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        var pageCount = pdfDoc.GetNumberOfPages();
        if (fromPage < 1 || fromPage > pageCount || toPage < 1 || toPage > pageCount || fromPage == toPage)
        {
            return;
        }

        pdfDoc.MovePage(fromPage, toPage);
        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void CopyPage(string pdfPath, int pageNumber, int insertAfterPage)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        if (pageNumber < 1 || pageNumber > pdfDoc.GetNumberOfPages())
        {
            return;
        }

        var sourcePage = pdfDoc.GetPage(pageNumber);
        var pageSize = sourcePage.GetPageSize();
        var newPage = pdfDoc.AddNewPage(new PageSize(pageSize.GetWidth(), pageSize.GetHeight()));

        var formXObject = sourcePage.CopyAsFormXObject(pdfDoc);
        var canvas = new PdfCanvas(newPage);
        canvas.AddXObjectAt(formXObject, 0, 0);

        var targetIndex = Math.Min(insertAfterPage + 1, pdfDoc.GetNumberOfPages());
        if (targetIndex < pdfDoc.GetNumberOfPages())
        {
            pdfDoc.MovePage(pdfDoc.GetNumberOfPages(), targetIndex);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void AddWhiteMargin(string pdfPath, int pageNumber, double marginSize, string direction, WpfColor color)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        if (pageNumber < 1 || pageNumber > pdfDoc.GetNumberOfPages())
        {
            return;
        }

        ApplyMarginToPage(pdfDoc, pageNumber, marginSize, direction, color);
        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void AddWhiteMarginToAll(string pdfPath, double marginSize, string direction, WpfColor color)
    {
        using var reader = new PdfReader(pdfPath);
        using var writer = new PdfWriter(pdfPath + ".tmp");
        using var pdfDoc = new PdfDocument(reader, writer);

        var pageCount = pdfDoc.GetNumberOfPages();
        for (var i = 1; i <= pageCount; i++)
        {
            ApplyMarginToPage(pdfDoc, i, marginSize, direction, color);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    private static void ApplyMarginToPage(PdfDocument pdfDoc, int pageNumber, double marginSize, string direction, WpfColor color)
    {
        var sourcePage = pdfDoc.GetPage(pageNumber);
        var oldSize = sourcePage.GetPageSize();
        var oldWidth = oldSize.GetWidth();
        var oldHeight = oldSize.GetHeight();
        var margin = (float)marginSize;

        float newWidth, newHeight, offsetX, offsetY;
        switch (direction)
        {
            case "right":
                newWidth = oldWidth + margin;
                newHeight = oldHeight;
                offsetX = 0;
                offsetY = 0;
                break;
            case "left":
                newWidth = oldWidth + margin;
                newHeight = oldHeight;
                offsetX = margin;
                offsetY = 0;
                break;
            case "top":
                newWidth = oldWidth;
                newHeight = oldHeight + margin;
                offsetX = 0;
                offsetY = 0;
                break;
            case "bottom":
                newWidth = oldWidth;
                newHeight = oldHeight + margin;
                offsetX = 0;
                offsetY = margin;
                break;
            default:
                return;
        }

        // Create a new page with the larger size
        var newPage = pdfDoc.AddNewPage(new PageSize(newWidth, newHeight));
        var canvas = new PdfCanvas(newPage);

        // Fill the entire new page with the margin color
        canvas.SaveState();
        var r = color.R / 255.0f;
        var g = color.G / 255.0f;
        var b = color.B / 255.0f;
        canvas.SetFillColor(new DeviceRgb(r, g, b));
        canvas.Rectangle(0, 0, newWidth, newHeight);
        canvas.Fill();
        canvas.RestoreState();

        // Draw original page content at the offset position
        var formXObject = sourcePage.CopyAsFormXObject(pdfDoc);
        canvas.AddXObjectAt(formXObject, offsetX, offsetY);

        // Replace the original page with the new one
        var newPageIndex = pdfDoc.GetPageNumber(newPage);
        pdfDoc.RemovePage(pageNumber);
        // After removing the old page, the new page index shifts
        var correctedIndex = newPageIndex > pageNumber ? newPageIndex - 1 : newPageIndex;
        pdfDoc.MovePage(correctedIndex, Math.Min(pageNumber, pdfDoc.GetNumberOfPages()));
    }

    private static void ReplaceFile(string pdfPath)
    {
        var tmpPath = pdfPath + ".tmp";
        if (!File.Exists(tmpPath))
        {
            return;
        }

        File.Copy(tmpPath, pdfPath, overwrite: true);
        File.Delete(tmpPath);
    }
}
