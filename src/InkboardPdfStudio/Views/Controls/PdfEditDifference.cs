using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InkboardPdfStudio.Views.Controls;

// A navigation aid only. It never decides whether a replacement is safe.
// Compare the rendered RGB values in strips so neither full page is copied.
internal static class PdfEditDifference
{
    internal static BitmapSource? Create(BitmapSource before, BitmapSource after, CancellationToken token)
    {
        const int step = 4;
        var w = before.PixelWidth;
        var h = before.PixelHeight;
        if (after.PixelWidth != w || after.PixelHeight != h || before.Format != after.Format ||
            (before.Format != PixelFormats.Bgra32 && before.Format != PixelFormats.Pbgra32) ||
            (long)w * h > 7_000_000) return null;
        var columns = (w + step - 1) / step;
        var rows = (h + step - 1) / step;
        var tile = new byte[columns * rows];
        var stride = w * 4;
        var left = new byte[step * stride];
        var right = new byte[left.Length];
        var any = false;
        for (var y = 0; y < h; y += step)
        {
            token.ThrowIfCancellationRequested();
            var strip = new Int32Rect(0, y, w, Math.Min(step, h-y));
            before.CopyPixels(strip, left, stride, 0);
            after.CopyPixels(strip, right, stride, 0);
            for (var i = 0; i < strip.Height * stride; i += 4)
            {
                if (Math.Abs(left[i]-right[i]) < 12 && Math.Abs(left[i+1]-right[i+1]) < 12 &&
                    Math.Abs(left[i+2]-right[i+2]) < 12) continue;
                // Both bitmaps fill the same page. Locate the pixel centre
                // on that page even if the last strip is only one pixel wide.
                var px = i / 4 % w;
                var py = y + i / stride;
                var col = (int)((2L*px+1)*columns / (2L*w));
                var row = (int)((2L*py+1)*rows / (2L*h));
                var at = row * columns + col;
                if (tile[at] != 0) continue;
                tile[at] = 1;
                any = true;
            }
        }
        if (!any) return null;
        // One tile of padding outlines fine strokes without painting over them.
        var pixels = new int[tile.Length];
        for (var y = 0; y < rows; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < columns; x++)
            {
                var p = y * columns + x;
                if (tile[p] != 0) { pixels[p] = 0x2AFF9C22; continue; }
                if (x > 0 && tile[p-1] != 0 || x+1 < columns && tile[p+1] != 0 ||
                    y > 0 && tile[p-columns] != 0 || y+1 < rows && tile[p+columns] != 0)
                    pixels[p] = unchecked((int)0xA0F68F16);
            }
        }
        var result = BitmapSource.Create(columns, rows, 96, 96, PixelFormats.Bgra32, null, pixels, columns*4);
        result.Freeze();
        return result;
    }
}
