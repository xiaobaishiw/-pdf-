using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Documents;

internal static class PdfImageSourceConverter
{
    public static Task<ImageSource> ConvertToBitmapSourceAsync(SKBitmap bitmap, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var pixelFormat = bitmap.ColorType switch
        {
            SKColorType.Bgra8888 => PixelFormats.Bgra32,
            SKColorType.Rgba8888 => PixelFormats.Pbgra32,
            _ => PixelFormats.Bgra32,
        };

        var stride = bitmap.RowBytes;
        var size = stride * bitmap.Height;
        var writableBitmap = new WriteableBitmap(bitmap.Width, bitmap.Height, 96, 96, pixelFormat, null);
        writableBitmap.WritePixels(new Int32Rect(0, 0, bitmap.Width, bitmap.Height), bitmap.GetPixels(), size, stride);
        writableBitmap.Freeze();
        return Task.FromResult<ImageSource>(writableBitmap);
    }
}
