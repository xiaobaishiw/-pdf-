using System.Globalization;
using System.IO;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Models;
using WpfColor = System.Windows.Media.Color;
using FilePath = System.IO.Path;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfDocumentCreationService : IPdfDocumentCreationService
{
    public void Create(string path, PdfCreationOptions options)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("PDF file path cannot be empty.", nameof(path));
        }

        var fullPath = FilePath.GetFullPath(path);
        if (!string.Equals(FilePath.GetExtension(fullPath), ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            fullPath += ".pdf";
        }

        var directory = FilePath.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var width = (float)Math.Clamp(options.Width, 144, 2880);
        var height = (float)Math.Clamp(options.Height, 144, 2880);
        var margin = (float)Math.Clamp(options.Margin, 0, Math.Min(width, height) / 2f);
        var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(options.BackgroundColor);

        using var writer = new PdfWriter(fullPath);
        using var document = new PdfDocument(writer);
        document.GetDocumentInfo().SetMoreInfo("InkboardMarginPoints", margin.ToString(CultureInfo.InvariantCulture));
        document.GetDocumentInfo().SetMoreInfo("InkboardBackgroundColor", options.BackgroundColor);
        var page = document.AddNewPage(new PageSize(width, height));
        var canvas = new PdfCanvas(page);
        canvas.SetFillColor(new DeviceRgb(color.R, color.G, color.B));
        canvas.Rectangle(0, 0, width, height);
        canvas.Fill();

        if (margin > 0.1f)
        {
            DrawMarginGuide(canvas, width, height, margin);
        }
    }

    private static void DrawMarginGuide(PdfCanvas canvas, float width, float height, float margin)
    {
        var contentWidth = Math.Max(0, width - (margin * 2));
        var contentHeight = Math.Max(0, height - (margin * 2));
        if (contentWidth <= 0 || contentHeight <= 0)
        {
            return;
        }

        canvas.SaveState();
        canvas.SetStrokeColor(new DeviceRgb(210, 218, 228));
        canvas.SetLineWidth(0.5f);
        canvas.SetLineDash(3f, 3f);
        canvas.Rectangle(margin, margin, contentWidth, contentHeight);
        canvas.Stroke();
        canvas.RestoreState();
    }
}



