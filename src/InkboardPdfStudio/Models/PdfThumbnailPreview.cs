using System.Windows.Media;

namespace InkboardPdfStudio.Models;

public sealed record PdfThumbnailPreview(int PageNumber, ImageSource PreviewImage);
