using System.IO;
using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    private static readonly object MultipleInks = new();
    private static InvalidDataException Overprint()
    {
        var error = Reject("检测到多色笔迹或印章");
        error.Data[MultipleInks] = true;
        return error;
    }

    // A coloured heading sometimes has a soft, grey shadow. Only accept
    // one vivid pigment over nearly white paper, with a consistent offset
    // at several parts of the line. Never infer hidden pixels on a photo.
    private static Result? SeparateShadow(Color[] data, int w, int h, Rect area, TextLine line, CancellationToken token)
    {
        if (line.Text.Length < 5 || w < h * 3 || h < 32 || data.Length > 750000) return null;
        static int Min(Color c) => Math.Min(c.R, Math.Min(c.G, c.B));
        static int Max(Color c) => Math.Max(c.R, Math.Max(c.G, c.B));
        int vivid = 0, white = 0;
        long r = 0, g = 0, b = 0;
        foreach (var c in data)
        {
            if (Min(c) >= 248) white++;
            if (Max(c) - Min(c) < 200) continue;
            r += c.R; g += c.G; b += c.B; vivid++;
        }
        if (white < data.Length * .35 || vivid < data.Length * .04) return null;
        var ink = Color.FromRgb(Clamp((double)r / vivid), Clamp((double)g / vivid), Clamp((double)b / vivid));
        int high = Max(ink), low = Min(ink);
        if (high - low < 185 || high < 225) return null;
        int Channel(Color c, int target) => ink.R == target ? c.R : ink.G == target ? c.G : c.B;
        var coverage = new byte[data.Length];
        var shadows = new List<int>();
        int dark = 0, main = 0, neutral = 0;
        for (int i = 0; i < data.Length; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            var c = data[i];
            int u = Channel(c, high), v = Channel(c, low);
            double amount = Math.Clamp((u - v) / (double)(high - low), 0, 1);
            if (u < 118 || v - u > 56 ||
                Math.Abs(c.R - u + (high - ink.R) * amount) > 56 ||
                Math.Abs(c.G - u + (high - ink.G) * amount) > 56 ||
                Math.Abs(c.B - u + (high - ink.B) * amount) > 56) return null;
            coverage[i] = Clamp(amount * 255);
            if (coverage[i] >= 96) main++;
            if (Min(c) >= 211 || Max(c) - Min(c) > 54) continue;
            shadows.Add(i);
            if (Min(c) < 170) dark++;
            if (Max(c) - Min(c) < 25) neutral++;
        }
        if (shadows.Count < data.Length * .012 || shadows.Count > main * .66 ||
            dark < shadows.Count * .08 || neutral < shadows.Count * .3) return null;

        int shift = 0, best = 0;
        Span<int> thirds = stackalloc int[3];
        for (int d = 1; d <= Math.Min(12, h / 9); d++)
        {
            int aligned = 0, deep = 0;
            thirds.Clear();
            foreach (var i in shadows)
            {
                if (i % w < d || i / w < d || coverage[i - d * (w + 1)] < 96) continue;
                aligned++;
                thirds[i % w * 3 / w]++;
                if (Min(data[i]) < 170) deep++;
            }
            if (aligned <= best || deep < dark * .93 || thirds[0] < 12 || thirds[1] < 12 || thirds[2] < 12) continue;
            best = aligned;
            shift = d;
        }
        if (best < shadows.Count * .85) return null;
        // Rule out separate marks, even when most other pixels look like
        // a shadow. Every strong neutral sample needs a nearby source.
        foreach (int i in shadows)
        {
            if (Min(data[i]) >= 190) continue;
            int cx = i % w - shift, cy = i / w - shift;
            var radius = Min(data[i]) < 170 ? 3 : 4;
            bool supported = false;
            for (int y = Math.Max(0, cy - radius); y <= Math.Min(h - 1, cy + radius) && !supported; y++)
                for (int x = Math.Max(0, cx - radius); x <= Math.Min(w - 1, cx + radius); x++)
                    if (coverage[y * w + x] >= 75) { supported = true; break; }
            if (!supported) return null;
        }
        var printed = new Color[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            printed[i] = coverage[i] >= 122 ? ink : Colors.White;
        }
        var result = AnalyzeInk(printed, w, h, area, line, true, token);
        // A non-recovered rule, neighbouring object or detached shadow
        // indicates an incomplete selection. Preserve the original.
        if (!result.Map.IsSolid || result.Map.RuleColors != null) return null;
        var distance = Distance(result.Map.Mask, w, 1, token);
        for (int i = 0; i < data.Length; i++)
        {
            if (result.Map.Mask[i] == 1) continue;
            // A descender can overshoot its underline by a few antialiased
            // samples. Do not sweep up a separate strong coloured mark.
            bool tip = result.Underline && i / w >= (result.Ink.Bottom - area.Top) * h / area.Height - 1 && coverage[i] < 160;
            if (coverage[i] >= 122 && distance[i] > (tip ? 4 : 2)) return null;
            // On nearly white paper allow for the extra pixels shared
            // between a subsampled JPEG colour pair and its neighbours.
            if (distance[i] <= shift + 6 || distance[i] <= shift + 11 && Min(data[i]) >= 235)
                result.Map.Mask[i] = 2;
            else if (result.Map.Mask[i] == 0 && Min(data[i]) < 216) return null;
        }
        return result with { Map = result.Map with { HasShadow = true } };
    }
}
