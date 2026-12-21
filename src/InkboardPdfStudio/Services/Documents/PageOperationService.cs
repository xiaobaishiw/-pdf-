using System.IO;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using WpfColor = System.Windows.Media.Color;
using FilePath = System.IO.Path;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PageOperationService : IPageOperationService
{
    private const double MaximumPdfPageDimension = 14400;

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

        if (!double.IsFinite(lineSpacing) || lineSpacing < 1 || !double.IsFinite(height) ||
            height <= 0 || height > MaximumPdfPageDimension || !double.IsFinite(width) || width <= 0 ||
            width > MaximumPdfPageDimension) throw new ArgumentOutOfRangeException(nameof(lineSpacing));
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

        // iText takes an insertion boundary in the original page tree.
        pdfDoc.MovePage(fromPage, fromPage < toPage ? toPage + 1 : toPage);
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

        // Copy the page tree from a separate reader so the new page owns
        // its resources, rotation, crop, annotations and marked text streams.
        using (var copyReader = new PdfReader(pdfPath))
        using (var source = new PdfDocument(copyReader))
        {
            var page = source.GetPage(pageNumber);
            if (page.GetAnnotations().Any(a => a.GetSubtype()?.Equals(PdfName.Widget) == true))
                throw new InvalidDataException("本页含交互表单，无法可靠复制控件关联。");
            var targetIndex = Math.Clamp(insertAfterPage + 1, 1, pdfDoc.GetNumberOfPages()+1);
            source.CopyPagesTo(pageNumber, pageNumber, pdfDoc, targetIndex);
        }

        pdfDoc.Close();
        ReplaceFile(pdfPath);
    }

    public void AddWhiteMargin(string pdfPath, int pageNumber, double marginSize, string direction, WpfColor color)
    {
        RewriteWithWhiteMargin(pdfPath, new[] { pageNumber }, marginSize, direction, color);
    }

    public void AddWhiteMarginToAll(string pdfPath, double marginSize, string direction, WpfColor color)
    {
        RewriteWithWhiteMargin(pdfPath, null, marginSize, direction, color);
    }

    private static void RewriteWithWhiteMargin(
        string pdfPath,
        IReadOnlyCollection<int>? selectedPages,
        double marginSize,
        string direction,
        WpfColor color)
    {
        var fullPath = FilePath.GetFullPath(pdfPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        ValidateMarginSize(marginSize);
        var normalizedDirection = NormalizeDirection(direction);
        var temporaryPath = FilePath.Combine(
            FilePath.GetDirectoryName(fullPath) ?? FilePath.GetTempPath(),
            $".{FilePath.GetFileName(fullPath)}.{Guid.NewGuid():N}.margin.tmp");

        try
        {
            using (var reader = new PdfReader(fullPath))
            using (var writer = new PdfWriter(temporaryPath))
            using (var pdfDoc = new PdfDocument(reader, writer))
            {
                var pageCount = pdfDoc.GetNumberOfPages();
                var pages = selectedPages is null
                    ? Enumerable.Range(1, pageCount).ToArray()
                    : selectedPages.Distinct().OrderBy(page => page).ToArray();

                if (pages.Any(page => page < 1 || page > pageCount))
                {
                    throw new ArgumentOutOfRangeException(nameof(selectedPages), "The selected page is outside the PDF page range.");
                }

                foreach (var page in pages)
                {
                    ApplyMarginToPage(pdfDoc, page, marginSize, normalizedDirection, color);
                }
            }

            ReplaceFile(fullPath, temporaryPath);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private static void ApplyMarginToPage(PdfDocument pdfDoc, int pageNumber, double marginSize, string direction, WpfColor color)
    {
        var page = pdfDoc.GetPage(pageNumber);
        var oldSize = page.GetPageSize();
        var oldWidth = oldSize.GetWidth();
        var oldHeight = oldSize.GetHeight();
        var margin = (float)marginSize;
        var rawDirection = MapVisibleDirectionToRawDirection(direction, page.GetRotation());

        var newLeft = oldSize.GetLeft();
        var newBottom = oldSize.GetBottom();
        var newWidth = oldWidth;
        var newHeight = oldHeight;
        Rectangle marginRectangle;
        switch (rawDirection)
        {
            case "right":
                newWidth += margin;
                marginRectangle = new Rectangle(oldSize.GetRight(), oldSize.GetBottom(), margin, oldHeight);
                break;
            case "left":
                newLeft -= margin;
                newWidth += margin;
                marginRectangle = new Rectangle(newLeft, oldSize.GetBottom(), margin, oldHeight);
                break;
            case "top":
                newHeight += margin;
                marginRectangle = new Rectangle(oldSize.GetLeft(), oldSize.GetTop(), oldWidth, margin);
                break;
            case "bottom":
                newBottom -= margin;
                newHeight += margin;
                marginRectangle = new Rectangle(oldSize.GetLeft(), newBottom, oldWidth, margin);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(direction));
        }

        if (newWidth > MaximumPdfPageDimension || newHeight > MaximumPdfPageDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(marginSize),
                $"The resulting page cannot exceed {MaximumPdfPageDimension:0} PDF points on either side.");
        }

        var expandedPageSize = new Rectangle(newLeft, newBottom, newWidth, newHeight);
        page.SetMediaBox(expandedPageSize);
        page.SetCropBox(expandedPageSize);

        // Draw only the new strip behind the existing page content. Keeping the
        // original page object preserves links, forms, native annotations, rotation,
        // resources, and document outlines while avoiding an O(n) page move.
        var canvas = new PdfCanvas(page.NewContentStreamBefore(), page.GetResources(), pdfDoc);
        canvas.SaveState();
        var r = color.R / 255.0f;
        var g = color.G / 255.0f;
        var b = color.B / 255.0f;
        canvas.SetFillColor(new DeviceRgb(r, g, b));
        canvas.Rectangle(
            marginRectangle.GetLeft(),
            marginRectangle.GetBottom(),
            marginRectangle.GetWidth(),
            marginRectangle.GetHeight());
        canvas.Fill();
        canvas.RestoreState();
    }

    internal static string MapVisibleDirectionToRawDirection(string direction, int rotation)
    {
        var normalizedRotation = ((rotation % 360) + 360) % 360;
        return normalizedRotation switch
        {
            90 => direction switch
            {
                "left" => "bottom",
                "right" => "top",
                "top" => "left",
                "bottom" => "right",
                _ => direction,
            },
            180 => direction switch
            {
                "left" => "right",
                "right" => "left",
                "top" => "bottom",
                "bottom" => "top",
                _ => direction,
            },
            270 => direction switch
            {
                "left" => "top",
                "right" => "bottom",
                "top" => "right",
                "bottom" => "left",
                _ => direction,
            },
            _ => direction,
        };
    }

    private static void ValidateMarginSize(double marginSize)
    {
        if (!double.IsFinite(marginSize) || marginSize <= 0 || marginSize > MaximumPdfPageDimension)
        {
            throw new ArgumentOutOfRangeException(
                nameof(marginSize),
                $"Margin size must be greater than zero and no more than {MaximumPdfPageDimension:0} PDF points.");
        }
    }

    private static string NormalizeDirection(string direction)
        => direction?.Trim().ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            "top" => "top",
            "bottom" => "bottom",
            _ => throw new ArgumentException("Margin direction must be left, right, top, or bottom.", nameof(direction)),
        };

    private static void ReplaceFile(string pdfPath, string temporaryPath)
    {
        try
        {
            File.Replace(temporaryPath, pdfPath, null);
        }
        catch (PlatformNotSupportedException)
        {
            File.Move(temporaryPath, pdfPath, overwrite: true);
        }
        catch (IOException)
        {
            File.Move(temporaryPath, pdfPath, overwrite: true);
        }
    }

    private static void ReplaceFile(string pdfPath)
    {
        var temporaryPath = pdfPath + ".tmp";
        if (File.Exists(temporaryPath))
        {
            ReplaceFile(pdfPath, temporaryPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup only. The original PDF has already remained valid.
        }
    }
}
