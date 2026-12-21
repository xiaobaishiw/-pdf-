using System.Collections.Concurrent;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// Compare a small coverage map of the actual strokes with locally available
/// faces. Only use recognized glyphs, never surrounding rules or annotations.
/// The choice is an approximation and is still editable in the toolbar.
/// </summary>
internal static partial class ScanFontMatch
{
    internal readonly record struct Choice(string Family, bool Bold, bool Italic);

    // Only the fixed installed families below enter this bounded cache. Typeface
    // data are immutable; every comparison uses its own font, bitmap and canvas.
    private static readonly ConcurrentDictionary<Choice, Lazy<SKTypeface?>> Faces = new();
    private static SKTypeface? Typeface(Choice key) => Faces.GetOrAdd(key, static k => new(() =>
        PdfEditFonts.IsSpecialFace(k.Family) && PdfEditFonts.LocalFaceFile(k.Family,k.Bold,k.Italic) is { } file
            ? SKTypeface.FromFile(file)
            : SKTypeface.FromFamilyName(k.Family == "Arial Narrow" ? "Arial" : k.Family,
            k.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            k.Family == "Arial Narrow" ? SKFontStyleWidth.Condensed : SKFontStyleWidth.Normal,
            k.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright))).Value;

    internal static List<System.Windows.Rect> PredictedStems(Choice choice, string text, int left, int top, int width, int height)
    {
        var result = new List<System.Windows.Rect>();
        if (choice.Italic || text.Length > 180 || Typeface(choice) is not { } face) return result;
        using var font = new SKFont(face, 96) { LinearMetrics = true, Hinting = SKFontHinting.None };
        if (!font.ContainsGlyphs(text)) return result;
        font.MeasureText(text, out var all);
        if (all.Width <= 0 || all.Height <= 0) return result;
        var sx = width / all.Width;
        var sy = height / all.Height;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('I' or 'l')) continue;
            var advance = font.MeasureText(text.AsSpan(0, i));
            font.MeasureText(text.AsSpan(i, 1), out var rect);
            result.Add(new(left + (advance + rect.Left - all.Left) * sx, top + (rect.Top - all.Top) * sy,
                rect.Width * sx, rect.Height * sy));
        }
        return result;
    }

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
        // Preserve thin stems when the raster and the reference cell grid do
        // not divide evenly. Each pixel is shared by at most four cells.
        int rows = Math.Min(height, text.Length <= 2 ? 12 : 20);
        int cols = Math.Min(width, Math.Clamp((int)Math.Round(width * (double)rows / height), 8, 768));
        var target = Coverage(mask, contrast, stride, left, top, width, height, rows, cols, token);
        if (target is null) return best;

        // A slightly different tracking value can make an oblique font look
        // like a better global match. Estimate the slant independently by
        // checking how well strong vertical strokes stack when de-skewed.
        var italicStems = latin && height >= 14 && width >= height * 2 &&
            Slanted(mask, contrast, stride, left, top, width, height);
        double min = double.MaxValue;
        var reference = new double[target.Length];
        var smallLatin = latin && height < 16 && text.Length > 2;
        var shifted = smallLatin ? new double[target.Length] : null;
        using var bitmap = new SKBitmap(cols * 2, rows * 2, SKColorType.Alpha8, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        string[] families = latin
            ? [preferred, "Courier New", "Times New Roman", "Consolas", "Calibri", "Cambria",
                "Segoe UI", "Georgia", "Tahoma", "Verdana", "Arial Narrow"]
            : [preferred, "SimSun", "Microsoft JhengHei", "DengXian", "KaiTi", "FangSong", "SimHei"];
        var shortLabel = text.Length <= 2;
        foreach (var family in families.Distinct().Where(PdfEditFonts.Available.Contains))
        {
            // A couple of glyphs rarely distinguish neighbouring faces. Keep
            // those decisions conservative, especially on tiny diagram labels.
            if (shortLabel && family != preferred && family is not ("Courier New" or "Times New Roman" or "Consolas" or "SimSun"))
                continue;
            var styles = family is "SimSun" or "SimHei" or "FangSong" or "KaiTi" ? 1 :
                !latin || shortLabel || family == "Tahoma" ? 2 : 4;
            for (int variant = 0; variant < styles; variant++)
            {
                token.ThrowIfCancellationRequested();
                var bold = (variant & 1) != 0;
                var italic = styles == 4 ? variant >= 2 : shortLabel && italicStems;
                var typeface = Typeface(new(family, bold, italic));
                if (typeface == null) continue;
                using var font = new SKFont(typeface, 96)
                {
                    Edging = SKFontEdging.Antialias, Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None
                };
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
                        reference[y * cols + x] = coverage;
                        error += difference * difference;
                        bias += difference;
                    }
                // Aspect and density prevent a much heavier or narrower face
                // winning on just a couple of similar strokes.
                var prior = (smallLatin ? .13 : .20) * Math.Abs(bias) / target.Length +
                    (smallLatin ? .075 : .124) * Math.Abs(Math.Log(ratio)) +
                    (family == preferred ? 0 : shortLabel ? .012 : .002) +
                    (italic == italicStems ? 0 : .003);
                if (prior >= min) continue;
                if (latin && !shortLabel && cols >= 16)
                {
                    var spacing = FitSpacing(target, reference, rows, cols);
                    // In small print a fraction of a pixel can shift the entire
                    // baseline. Test a single offset for the whole word so a
                    // candidate cannot independently deform individual glyphs.
                    if (shifted != null)
                    {
                        for (int direction = -1; direction <= 1; direction += 2)
                        {
                            for (int j = 0; j < shifted.Length; j++)
                            {
                                int other = j + direction * cols;
                                shifted[j] = .65 * reference[j] + ((uint)other < reference.Length ? .35 * reference[other] : 0);
                            }
                            spacing = Math.Min(spacing, FitSpacing(target, shifted, rows, cols) + .002 * target.Length);
                        }
                    }
                    error = .10 * error + .90 * spacing;
                }
                var score = error / target.Length + prior;
                if (score >= min) continue;
                min = score;
                best = new(family, bold, italic);
            }
        }
        errorScore = min;
        return best;
    }

    // Kerning and fractional advances in an original slide rarely agree
    // exactly with a local font. Allow up to two columns of drift, with a
    // penalty for changing the offset and both ends anchored at the margin.
    private static double FitSpacing(double[] target, double[] reference, int rows, int cols)
    {
        const int radius = 2, count = radius * 2 + 1;
        Span<double> previous = stackalloc double[count];
        Span<double> costs = stackalloc double[count];
        previous.Fill(double.PositiveInfinity);
        previous[radius] = 0;
        for (int x = 0; x < cols; x++)
        {
            for (int k = 0; k < count; k++)
            {
                var best = previous[k];
                if (k > 0) best = Math.Min(best, previous[k - 1] + .065 * rows);
                if (k < count - 1) best = Math.Min(best, previous[k + 1] + .065 * rows);
                int dx = k - radius;
                if (x + dx < 0 || x + dx >= cols) { costs[k] = double.PositiveInfinity; continue; }
                double error = .002 * rows * dx * dx;
                for (int i = x; i < target.Length; i += cols)
                {
                    // Use half-column steps first on low-resolution labels.
                    double value = reference[i + dx];
                    if (rows < 16 && dx != 0)
                        value = (value + reference[i + dx - Math.Sign(dx)]) * .5;
                    var delta = value - target[i];
                    error += delta * delta;
                }
                costs[k] = best + error;
            }
            costs.CopyTo(previous);
        }
        return previous[radius];
    }

    private static double[]? Coverage(byte[] mask, byte[] contrast, int stride, int left, int top, int width, int height,
        int rows, int cols, CancellationToken token)
    {
        var cells = new double[cols * rows];
        var histogram = new int[256];
        double sx = (double)cols / width, sy = (double)rows / height;
        int count = 0;
        for (int y = 0; y < height; y++)
        {
            if ((y & 63) == 0) token.ThrowIfCancellationRequested();
            int row = y * rows / height, offset = row * cols;
            var dy = row + 1 < rows ? Math.Max(0, (y + 1) * sy - (row + 1)) : 0;
            for (int x = 0; x < width; x++)
            {
                int i = (y + top) * stride + left + x;
                if (mask[i] != 2) continue;
                double value = contrast[i];
                histogram[contrast[i]]++;
                count++;
                int col = x * cols / width, cell = offset + col;
                var dx = col + 1 < cols ? Math.Max(0, (x + 1) * sx - (col + 1)) : 0;
                cells[cell] += value * (sx - dx) * (sy - dy);
                if (dx > 0) cells[cell + 1] += value * dx * (sy - dy);
                if (dy > 0)
                {
                    cells[cell + cols] += value * (sx - dx) * dy;
                    if (dx > 0) cells[cell + cols + 1] += value * dx * dy;
                }
            }
        }
        if (count == 0) return null;
        int strength = 255, covered = 0;
        while (strength > 1 && (covered += histogram[strength]) < count * (height < 16 ? .045 : .12)) strength--;
        for (int i = 0; i < cells.Length; i++) cells[i] = Math.Min(1, cells[i] / strength);
        return cells;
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
