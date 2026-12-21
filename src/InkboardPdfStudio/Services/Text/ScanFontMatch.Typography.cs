using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanFontMatch
{
    // A wide heading may have extra space between letters, wider glyphs, or
    // both. Fit a single tracking value for the entire line. The stricter
    // source/glyph safety checks keep the original classifier's score.
    internal readonly record struct Typography(Choice Face, double Tracking);

    internal static bool ConfirmsWord(Choice face, double tracking, string text, int start, int limit,
        System.Windows.Rect line, System.Windows.Rect word, double tolerance)
    {
        if (start < 0 || limit > text.Length || limit <= start || text.Length > 60 ||
            text.Any(c => !char.IsAsciiLetterOrDigit(c) && c != ' ') || Typeface(face) is not { } type) return false;
        using var font = new SKFont(type, 96) { LinearMetrics = true, Hinting = SKFontHinting.None };
        if (!font.ContainsGlyphs(text)) return false;
        font.MeasureText(text, out var all);
        font.MeasureText(text.AsSpan(start,limit-start), out var ink);
        var width = all.Width + (text.Length-1)*96*tracking;
        if (width <= 0 || ink.Width <= 0) return false;
        var advance = font.MeasureText(text.AsSpan(0,start)) - all.Left;
        var left = line.Left + (advance + ink.Left + start*96*tracking) * line.Width/width;
        var right = line.Left + (advance + ink.Right + (limit-1)*96*tracking) * line.Width/width;
        return Math.Abs(left-word.Left) <= tolerance && Math.Abs(right-word.Right) <= tolerance;
    }

    internal static Typography Refine(Choice original, string text, byte[] mask, byte[] contrast, int stride,
        int left, int top, int width, int height, CancellationToken token)
    {
        var fallback = new Typography(original, 0);
        if (height < 17 || width < 42 || text.Length is < 4 or > 60 || text.Length != text.Trim().Length ||
            text.Any(c => char.IsSurrogate(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) ||
            text.Count(char.IsLetterOrDigit) < 4) return fallback;
        bool eastAsian = text.Any(c => c >= 0x2e80);
        var rows = Math.Min(22, height);
        var cols = Math.Min(width, Math.Clamp((int)Math.Round(width * (double)rows / height), 12, 704));
        var target = Coverage(mask, contrast, stride, left, top, width, height, rows, cols, token);
        if (target == null) return fallback;
        using var bitmap = new SKBitmap(cols*2,rows*2,SKColorType.Alpha8,SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        var chars = text.Select(c => c.ToString()).ToArray();
        var offsets = new float[chars.Length];
        double initial = double.PositiveInfinity, best = double.PositiveInfinity;
        var model = fallback;
        foreach (var choice in Choices(original,eastAsian).Distinct())
        {
            if (!PdfEditFonts.Available.Contains(choice.Family) || Typeface(choice) is not { } match) continue;
            token.ThrowIfCancellationRequested();
            const int size = 128;
            using var font = new SKFont(match,size)
            {
                Edging = SKFontEdging.Antialias, Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None
            };
            if (!font.ContainsGlyphs(text)) continue;
            float advance = 0;
            for (int i=0; i<chars.Length; i++)
            {
                offsets[i] = advance;
                advance += font.MeasureText(chars[i]);
            }
            font.MeasureText(text, out var box, paint);
            if (box.Height <= 1 || box.Width <= 1) continue;

            double Score(double tracking)
            {
                var extent = box.Width + (chars.Length - 1) * size * tracking;
                if (extent < 1) return double.PositiveInfinity;
                var ratio = extent * height / (width * box.Height);
                if (ratio is < .65 or > 1.51) return double.PositiveInfinity;
                canvas.Clear(SKColors.Transparent);
                canvas.Save();
                canvas.Scale((float)(bitmap.Width/extent), bitmap.Height / box.Height);
                for (int i = 0; i < chars.Length; i++)
                    if (chars[i] != " ") canvas.DrawText(chars[i], offsets[i] - box.Left + (float)(i*size*tracking),
                        -box.Top, SKTextAlign.Left, font, paint);
                canvas.Restore();
                var p = bitmap.GetPixelSpan();
                double error = 0, density = 0;
                for (int y=0; y<rows; y++)
                for (int x=0; x<cols; x++)
                {
                    var j = 2*y*bitmap.RowBytes + 2*x;
                    var c = (p[j] + p[j+1] + p[j+bitmap.RowBytes] + p[j+bitmap.RowBytes+1])/1020d;
                    var diff = c-target[y*cols+x];
                    error += diff*diff;
                    density += diff;
                }
                return (error + .12*Math.Abs(density))/target.Length + .015*Math.Abs(Math.Log(ratio)) +
                    .012*Math.Abs(tracking) + (tracking == 0 ? 0 : .002);
            }

            var cost = Score(0);
            var spacing = 0d;
            if (choice == original) initial = cost;
            void Try(double candidate)
            {
                if (candidate < -.032 || candidate > .155 || Math.Abs(candidate)<.014) return;
                var score = Score(candidate);
                if (score < cost) { cost=score; spacing=candidate; }
            }
            // Coarse search followed by two local refinements. A consistently
            // better fit is required to change an existing unspaced family.
            if (cost > .012)
            {
                for (var i=-1; i<=5; i++) Try(.03*i);
                if (spacing != 0 && cost <= Math.Min(.14,best+.012))
                {
                    var center = spacing;
                    for (var i=-2; i<=2; i++) if (i!=0) Try(center+.0075*i);
                    center=spacing;
                    for (var i=-2; i<=2; i++) if (i!=0) Try(center+.002*i);
                }
            }
            if (cost<best)
            {
                best=cost;
                model=new(choice,Math.Round(spacing,4));
            }
            if (best < .008) break;
        }
        return best <= .104 && best < initial - .004 && best < initial * .94 ? model : fallback;
    }

    private static IEnumerable<Choice> Choices(Choice first, bool eastAsian)
    {
        yield return first;
        if (eastAsian)
        {
            foreach (var name in new[] { "Microsoft YaHei", "Microsoft YaHei Light", "Microsoft JhengHei", "SimSun", "SimHei", "KaiTi", "DengXian" })
            {
                yield return new(name,false,false);
                if (name is "Microsoft YaHei" or "Microsoft JhengHei") yield return new(name,true,false);
            }
            yield break;
        }
        foreach (var name in new[] { "Arial Black", "Impact", "Segoe UI Light", "Segoe UI Semibold", "Calibri Light" })
        {
            yield return new(name,false,false);
            if (name is "Segoe UI Semibold" or "Calibri Light") yield return new(name,false,true);
        }
        foreach (var name in new[] { "Trebuchet MS", "Arial", "Times New Roman", "Georgia", "Calibri", "Segoe UI" })
        {
            yield return new(name,first.Bold,first.Italic);
            yield return new(name,!first.Bold,first.Italic);
            if (name == "Trebuchet MS")
            {
                yield return new(name,false,!first.Italic);
                yield return new(name,true,!first.Italic);
            }
        }
    }
}
