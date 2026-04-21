using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Docnet.Core;
using Docnet.Core.Models;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Services;

public sealed class LocalPdfPreviewRenderService
{
    private readonly IDocLib _docLib = DocLib.Instance;

    public PdfRenderResult RenderPagePreview(string pdfPath, int pageNumber)
    {
        if (!File.Exists(pdfPath))
        {
            return new PdfRenderResult
            {
                Success = false,
                Message = "The selected PDF file does not exist."
            };
        }

        try
        {
            var pdfBytes = File.ReadAllBytes(pdfPath);
            using var docReader = _docLib.GetDocReader(pdfBytes, new PageDimensions(2.0));
            var pageCount = docReader.GetPageCount();
            if (pageCount == 0)
            {
                return new PdfRenderResult
                {
                    Success = false,
                    Message = "The PDF does not contain any pages."
                };
            }

            var safeIndex = Math.Clamp(pageNumber - 1, 0, pageCount - 1);
            using var pageReader = docReader.GetPageReader(safeIndex);
            var width = pageReader.GetPageWidth();
            var height = pageReader.GetPageHeight();
            var bgraBytes = pageReader.GetImage();

            var bitmap = BitmapSource.Create(
                width,
                height,
                144,
                144,
                PixelFormats.Bgra32,
                null,
                bgraBytes,
                width * 4);
            bitmap.Freeze();

            var previewRoot = Path.Combine(Path.GetTempPath(), "InkboardPdfStudio", "PreviewCache");
            Directory.CreateDirectory(previewRoot);
            var outputImagePath = Path.Combine(
                previewRoot,
                $"{Path.GetFileNameWithoutExtension(pdfPath)}-page{safeIndex + 1}.png");

            using (var stream = File.Create(outputImagePath))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
            }

            return new PdfRenderResult
            {
                Success = true,
                OutputImagePath = outputImagePath,
                PixelWidth = width,
                PixelHeight = height,
                Message = $"PDF page {safeIndex + 1} was rendered with the local PDF engine."
            };
        }
        catch (Exception exception)
        {
            return new PdfRenderResult
            {
                Success = false,
                Message = $"The local PDF renderer failed: {exception.Message}"
            };
        }
    }
}
