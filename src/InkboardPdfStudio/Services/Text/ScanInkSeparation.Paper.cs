using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // Estimate an RGB plane using a robust, bounded sample of the strip.
    // Restrict the fit to a smooth field. Photos and patterned backgrounds
    // must never be filled with a single inferred colour.
    private static ScanRestoration Paper(Color[] data, int width, int height, Rect area)
    {
        var stride = Math.Max(1, data.Length / 18000);
        var bins = new int[4096];
        int Bin(Color c) => (c.R >> 4) * 256 + (c.G >> 4) * 16 + (c.B >> 4);
        for (var i = 0; i < data.Length; i += stride) bins[Bin(data[i])]++;
        int peak = Array.IndexOf(bins, bins.Max());
        var hist = new int[768];
        var count = 0;
        for (var i = 0; i < data.Length; i += stride)
        {
            var c = data[i];
            if (Bin(c) != peak) continue;
            hist[c.R]++;
            hist[c.G + 256]++;
            hist[c.B + 512]++;
            count++;
        }
        byte Median(int start)
        {
            var total = 0;
            for (int i = 0; i < 256; i++)
                if ((total += hist[start + i]) > count / 2) return (byte)i;
            return 255;
        }
        var initial = Color.FromRgb(Median(0), Median(256), Median(512));
        var mask = new byte[data.Length];
        var map = new ScanRestoration(area, width, height, mask, initial, initial, initial, initial);
        // Solve the centred least-squares equations for each channel. Reject
        // large residuals on the second pass so outlines do not tint the paper.
        for (var pass = 0; pass < 3; pass++)
        {
            var limit = pass switch { 0 => 48, 1 => 18, _ => 9 };
            double n = 0, xx = 0, xy = 0, yy = 0, x = 0, y = 0;
            var sum = new double[3];
            var xs = new double[3];
            var ys = new double[3];
            for (int i = 0; i < data.Length; i += stride)
            {
                var c = data[i];
                var col = i % width;
                var row = i / width;
                if (Difference(c, map.At(col, row)) > limit) continue;
                var u = (double)col / (width - 1);
                var v = (double)row / (height - 1);
                x += u; y += v; n++;
                xx += u * u; xy += u * v; yy += v * v;
                sum[0] += c.R; sum[1] += c.G; sum[2] += c.B;
                xs[0] += c.R * u; xs[1] += c.G * u; xs[2] += c.B * u;
                ys[0] += c.R * v; ys[1] += c.G * v; ys[2] += c.B * v;
            }
            if (n * stride < data.Length * (pass == 2 ? .40 : .34))
                throw Boundary("文字所在区域背景纹理过多");
            xx -= x * x / n; xy -= x * y / n; yy -= y * y / n;
            var determinant = xx * yy - xy * xy;
            if (!(determinant > 1e-6)) throw Reject("没有足够的空白估计底色");
            byte Channel(int j, double u, double v)
            {
                var mx = xs[j] - sum[j] * x / n;
                var my = ys[j] - sum[j] * y / n;
                var a = (mx * yy - my * xy) / determinant;
                var b = (my * xx - mx * xy) / determinant;
                return Clamp(sum[j] / n + (u - x / n) * a + (v - y / n) * b);
            }
            Color At(double u, double v) => Color.FromRgb(Channel(0, u, v), Channel(1, u, v), Channel(2, u, v));
            var tl = At(0, 0); var tr = At(1, 0); var bl = At(0, 1); var br = At(1, 1);
            if (pass == 2)
            {
                var variation = Math.Max(Difference(tl, br), Difference(tr, bl));
                if (variation > 84) throw Boundary("文字所在区域的底色变化过大");
                if (variation < 4) return map with { TL = initial, TR = initial, BL = initial, BR = initial };
            }
            map = map with { TL = tl, TR = tr, BL = bl, BR = br };
        }
        return map;
    }

    // On a dense table the two rules can occupy more area than all
    // exposed paper between the glyphs. Recover only bright, uniform
    // stock bracketed by continuous solid rules. Never infer white from
    // text colour alone or fill through a rule.
    private static ScanRestoration? RuledPaper(Color[] data, int w, int h, Rect area, out bool[] rows)
    {
        rows = [];
        if (w < h * 1.8 || h < 18 || h > 1024) return null;
        var bands = new bool[h];
        int first = -1, last = h;
        for (int y = 0; y < h; y++)
        {
            int offset = y * w;
            var refColor = data[offset + w / 2];
            int support = 0;
            for (int x = 0; x < w; x++)
            {
                var c = data[offset + x];
                if (Math.Min(c.R, Math.Min(c.G, c.B)) <= 205 && Difference(c, refColor) <= 32) support++;
            }
            if (support < w * .86) continue;
            if (y < h * .33) first = y;
            else if (y > h * .67) last = Math.Min(last, y);
            else return null;
            bands[y] = true;
        }
        if (first < 0 && last == h || last - first < h * .42) return null;
        int good = 0;
        int neutral = 0;
        long nr = 0, ng = 0, nb = 0;
        long red = 0, green = 0, blue = 0;
        for (int y = first + 1; y < last; y++)
            for (int i = y * w; i < (y + 1) * w; i++)
            {
                var c = data[i];
                if (Math.Min(c.R, Math.Min(c.G, c.B)) < 222) continue;
                good++;
                red += c.R; green += c.G; blue += c.B;
                var low = Math.Min(c.R, Math.Min(c.G, c.B));
                if (low >= 242 && Math.Max(c.R, Math.Max(c.G, c.B)) - low <= 12)
                {
                    nr += c.R; ng += c.G; nb += c.B; neutral++;
                }
            }
        int inside = (last - first - 1) * w;
        if (good < inside * .39) return null;
        var paper = Color.FromRgb(Clamp((double)red / good), Clamp((double)green / good), Clamp((double)blue / good));
        if (Math.Min(paper.R, Math.Min(paper.G, paper.B)) < 232) return null;
        int supported = 0;
        for (int i = (first + 1) * w; i < last * w; i++)
            if (Difference(paper, data[i]) < 15) supported++;
        if (supported < inside * (first < 0 || last == h ? .46 : .34)) return null;
        if (neutral >= inside * .08)
            paper = Color.FromRgb(Clamp((double)nr / neutral), Clamp((double)ng / neutral), Clamp((double)nb / neutral));
        rows = bands;
        return new(area, w, h, new byte[data.Length], paper, paper, paper, paper);
    }
}
