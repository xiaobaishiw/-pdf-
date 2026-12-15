using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// Compare a small coverage map of the actual strokes with locally available
/// faces. Only use recognized glyphs, never surrounding rules or annotations.
/// The choice is an approximation and is still editable in the toolbar.
/// </summary>
internal static class ScanFontMatch
{
    internal readonly record struct Choice(string Family, bool Bold, bool Italic);

    internal static Choice Match(string text, byte[] mask, byte[] contrast, int stride,
        int left, int top, int width, int height, CancellationToken token)
        => Match(text, mask, contrast, stride, left, top, width, height, token, out _);

    internal static Choice Match(string text, byte[] mask, byte[] contrast, int stride,
        int left, int top, int width, int height, CancellationToken token, out double errorScore)
    {
        errorScore = double.PositiveInfinity;
        var latin = text.All(c => c < 0x250 || c is >= '\u2000' and <= '\u206f' or '∙' or '●' or '→');
        var preferred = latin && PdfEditFonts.Available.Contains("Arial") ? "Arial" :
            PdfEditFonts.Available.FirstOrDefault() ?? "Arial";
        var best = new Choice(preferred, false, false);
        if (text.Length is < 1 or > 180 || width < (text.Length <= 2 ? 7 : 16) || height < 8 ||
            !text.Any(char.IsLetterOrDigit)) return best;
        int cols = Math.Clamp((int)Math.Round(width * 10d / height), text.Length <= 2 ? 8 : 16, 512);
        const int rows = 12;
        var target = new double[cols * rows];
        var count = new int[target.Length];
        double strength = 0;
        int strokes = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int k = (y + top) * stride + x + left;
                int cell = (y * rows / height) * cols + x * cols / width;
                count[cell]++;
                if (mask[k] != 2) continue;
                target[cell] += contrast[k];
                strength += contrast[k];
                strokes++;
            }
        var normal = Math.Min(255, 1.24 * strength / Math.Max(1, strokes));
        if (normal < 1) return best;
        for (int i = 0; i < target.Length; i++) target[i] = Math.Min(1, target[i] / (Math.Max(1, count[i]) * normal));

        // A slightly different tracking value can make an oblique font look
        // like a better global match. Estimate the slant independently by
        // checking how well strong vertical strokes stack when de-skewed.
        var italicStems = latin && height >= 14 && width >= height * 2 &&
            Slanted(mask, contrast, stride, left, top, width, height);
        double min = double.MaxValue;
        using var bitmap = new SKBitmap(cols * 2, rows * 2, SKColorType.Alpha8, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        string[] families = latin ? [preferred, "Courier New", "Times New Roman", "Consolas"] : [preferred, "SimSun"];
        foreach (var family in families.Distinct().Where(PdfEditFonts.Available.Contains))
            foreach (var bold in new[] { false, true })
            {
                token.ThrowIfCancellationRequested();
                var italic = italicStems;
                using var typeface = SKTypeface.FromFamilyName(family, bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                    SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
                if (typeface == null) continue;
                using var font = new SKFont(typeface, 54) { Edging = SKFontEdging.Antialias, Subpixel = true };
                if (!font.ContainsGlyphs(text)) continue;
                font.MeasureText(text, out var bounds, paint);
                if (bounds.Width < 1 || bounds.Height < 1) continue;
                var ratio = bounds.Width / bounds.Height / ((double)width / height);
                canvas.Clear(SKColors.Transparent);
                canvas.Save();
                canvas.Scale(bitmap.Width / bounds.Width, bitmap.Height / bounds.Height);
                canvas.DrawText(text, -bounds.Left, -bounds.Top, SKTextAlign.Left, font, paint);
                canvas.Restore();
                var pixels = bitmap.GetPixelSpan();
                double error = 0, bias = 0;
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < cols; x++)
                    {
                        int index = y * 2 * bitmap.RowBytes + x * 2;
                        var coverage = (pixels[index] + pixels[index + 1] + pixels[index + bitmap.RowBytes] + pixels[index + bitmap.RowBytes + 1]) / 1020d;
                        var difference = coverage - target[y * cols + x];
                        error += difference * difference;
                        bias += difference;
                    }
                // Aspect and density prevent a much heavier or narrower face
                // winning on just a couple of similar strokes.
                var score = (error + Math.Abs(bias) * .26) / target.Length + .20 * Math.Abs(Math.Log(ratio)) +
                    (family == preferred ? 0 : .012);
                if (score >= min) continue;
                min = score;
                best = new(family, bold, italic);
            }
        errorScore = min;
        return best;
    }

    private static bool Slanted(byte[] mask, byte[] contrast, int stride, int left, int top, int width, int height)
    {
        int[] baseline = new int[width], shifted = new int[width + height / 4 + 1];
        for (int y = 0; y < height; y++)
        {
            int dx = (y + 2) / 5, row = (top + y) * stride + left;
            for (int x = 0; x < width; x++)
            {
                if (mask[row + x] != 2 || contrast[row + x] < 75) continue;
                baseline[x]++;
                shifted[x + dx]++;
            }
        }
        return shifted.Sum(c => (long)c * c) > baseline.Sum(c => (long)c * c) * 1.028;
    }
}
