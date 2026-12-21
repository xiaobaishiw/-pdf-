using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    private sealed record Strokes(List<Component> Parts, List<(int Left, int Right, int Top, int Bottom)> Fringes,
        int Count, bool LeftJunction, bool RightJunction, bool LeftEdge, bool RightEdge);

    // Eight-connected components are classified before any ink is removed.
    // Keep a separate record of neighbouring edges for the glyph fit check.
    private static Strokes Collect(Color[] data, ScanRestoration map, byte[] contrast, Rect expected,
        double size, bool jpeg, CancellationToken token, List<int>? guarded, bool withStems)
    {
        int w = map.Width, h = map.Height;
        var mask = map.Mask;
        var plain = map.IsSolid;
        var bg = map.TL;
        var queue = new int[data.Length];
        var components = new List<Component>();
        var fringes = new List<(int Left, int Right, int Top, int Bottom)>();
        var distances = new int[256];
        var hist = new int[3 * 256];
        var total = 0;
        var count = 0;
        bool leftJunction = false, rightJunction = false, leftEdge = false, rightEdge = false;
        for (int i = 0; i < data.Length; i++)
        {
            if (mask[i] != 1) continue;
            if (++count > 14000) throw Reject("文字区域包含过多细碎图形");
            var left = i % w; var top = i / w;
            int right = left, bottom = top, stop = 1;
            bool touchesRule = false;
            queue[0] = i; mask[i] = 3;
            Array.Clear(distances);
            for (int cursor = 0; cursor < stop; cursor++)
            {
                if ((cursor & 8191) == 0) token.ThrowIfCancellationRequested();
                var pt = queue[cursor]; int x = pt % w, y = pt / w;
                distances[contrast[pt]]++;
                left = Math.Min(x, left); right = Math.Max(x, right);
                top = Math.Min(y, top); bottom = Math.Max(y, bottom);
                for (int j = Math.Max(0, y - 1); j <= Math.Min(h - 1, y + 1); j++)
                    for (int k = Math.Max(0, x - 1); k <= Math.Min(w - 1, x + 1); k++)
                    {
                        var next = j * w + k;
                        if (mask[next] == 4) touchesRule = true;
                        if (mask[next] != 1) continue;
                        mask[next] = 3;
                        queue[stop++] = next;
                    }
            }

            var cx = (left + right + 1) * .5;
            var cy = (top + bottom + 1) * .5;
            int width = right - left + 1, height = bottom - top + 1;
            if (stop < Math.Max(2, size * size * .00018))
            {
                if (jpeg && stop <= 2 && !distances.Skip(85).Any(n => n > 0))
                    for (var n = 0; n < stop; n++) mask[queue[n]] = 0;
                continue;
            }
            // Keep border rules, nearby lines, arrows and bullets which sit
            // outside the recognized glyphs. Never sever a line crossing text.
            if (touchesRule && (height < size * .40 && width < size * .80 ||
                height < size * .60 && width < size * .32) &&
                (cx < expected.Left + size * .35 || cx > expected.Right - size * .35))
            {
                if (width < size * .32 && height >= size * .22)
                {
                    leftJunction |= cx <= expected.Left + size * .1;
                    rightJunction |= cx >= expected.Right - size * .1;
                }
                continue;
            }
            bool horizontal = width > size * 1.65 && height < size * .16 && width > height * 7;
            bool vertical = height > size * .87 && width < size * .16 && height > width * 5;
            // A tight OCR quad may put a printed I in the same size range
            // as a table divider. Only retain it provisionally. Its exact
            // position, ink and proportions must pass a separate font check.
            bool stem = vertical && withStems && !touchesRule && top > 0 && bottom < h - 1 &&
                width >= size * .048 && height <= size * 1.04 && stop >= width * height * .80 &&
                cy > expected.Top + size * .4 && cy < expected.Top + size * .6 &&
                cx >= expected.Left && cx <= expected.Right;
            if (horizontal || vertical && !stem)
            {
                if (horizontal && Math.Abs(cy - expected.Y - expected.Height * .5) < size * .26 &&
                    width > expected.Width * .55 || vertical && cx > expected.Left + size * .1 &&
                    cx < expected.Right - size * .1 && height >= h * .86)
                    throw Reject("线条穿过字形，无法单独移除文字");
                continue;
            }
            if (cx < expected.Left - size * .035 || cx > expected.Right + size * .035 ||
                cy < expected.Top + size * .01 || cy > expected.Bottom - size * .01) continue;
            bool edge = left == 0 || top == 0 || right == w - 1 || bottom == h - 1;
            if (edge)
            {
                // The outer rim may include a side of the surrounding table
                // or the curve of a diagram node. Keep these components whole.
                var rim = Math.Min(size * .28, expected.Width * .18);
                // An arrow or the edge of a diagram can enter the detector's
                // padding from outside. Protect the whole connected shape,
                // including its tip. The remaining glyphs must still fill
                // the recognized word before the edit can be accepted.
                var atSide = left == 0 && cx <= expected.Left + rim || right == w - 1 && cx >= expected.Right - rim;
                if (atSide && width < size * 1.5 && (height >= h * .88 || width >= size * .72 && width >= height * .85 ||
                    height < size * .34 && (right + 1 <= expected.Left + size * .56 || left >= expected.Right - size * .56)))
                {
                    leftEdge |= left == 0;
                    rightEdge |= right == w - 1;
                    continue;
                }
                if (right + 1 <= expected.Left + rim || left >= expected.Right - rim ||
                    bottom + 1 <= expected.Top + size * .17 || top >= expected.Bottom - size * .13) continue;
                if (height < size * .16 || width < size * .15 && (cx < expected.Left + size * .03 || cx > expected.Right - size * .03))
                    continue;
                string? boundary = height > size * 1.02 || width > size * 2.5 ? "文字与图片中的线条相连" :
                    (top == 0 || bottom == h - 1) && height > size * .27 ? "字形延伸至相邻行" :
                    (left == 0 || right == w - 1) && width > size * .15 ? "字形延伸至相邻列" : null;
                if (boundary != null)
                {
                    if (guarded == null || guarded.Count + stop > 100000) throw Boundary(boundary);
                    // Leave the entire connected component protected (mask 3).
                    // The caller still has to prove a gap and a complete word.
                    for (var n = 0; n < stop; n++) guarded.Add(queue[n]);
                }
                continue;
            }
            // A tick across a diagram connector can touch a number. Do not
            // erase a fragment of a branch which protrudes past its baseline.
            if (touchesRule && height > size * 1.03 &&
                (top < expected.Top - size * .06 || bottom + 1 > expected.Bottom + size * .06))
                throw Reject("图形线条与字形相接，无法单独移除文字");
            if (height > size * 1.18 || width > size * 4 && width > expected.Width * .62)
                throw Reject("检测到连续图形或边框");

            // Recover the solid colour from the deepest part of each connected
            // stroke. A word may change colour, but two inks crossing inside
            // the same component must be protected.
            int threshold = 255, actual = 0;
            while (threshold > 0 && (actual += distances[threshold]) < Math.Max(1, stop / 5)) threshold--;
            if (threshold < 63)
            {
                if (jpeg && !touchesRule && width <= 3 && (height >= size * .22 || height >= 3 && stop >= 8) &&
                    !distances.Skip(68).Any(n => n > 0))
                    fringes.Add((left, right, top, bottom));
                if (jpeg && stop < 8 && !distances.Skip(85).Any(n => n > 0))
                    for (var n = 0; n < stop; n++) mask[queue[n]] = 0;
                continue;
            }
            Array.Clear(hist);
            for (var n = 0; n < stop; n++)
            {
                int k = queue[n];
                if (contrast[k] < threshold) continue;
                var c = data[k];
                hist[c.R]++; hist[256 + c.G]++; hist[512 + c.B]++;
            }
            byte Median(int offset)
            {
                var sum = 0;
                for (int k = 0; k < 256; k++)
                    if ((sum += hist[offset + k]) > actual / 2) return (byte)k;
                return 255;
            }
            var ink = Color.FromRgb(Median(0), Median(256), Median(512));
            // A screenshot or a scan of subpixel-rendered type has opposite
            // colour fringes on the two sides of a neutral stroke. Check the
            // component as a whole before interpreting either as a second ink.
            bool neutralEdges = false;
            if (jpeg && Math.Max(ink.R, Math.Max(ink.G, ink.B)) - Math.Min(ink.R, Math.Min(ink.G, ink.B)) < 140)
            {
                int warm = 0, cool = 0;
                long red = 0, green = 0, blue = 0;
                for (var n = 0; n < stop; n++)
                {
                    var c = data[queue[n]];
                    if (c.R - c.B > 30) warm++;
                    if (c.B - c.R > 30) cool++;
                    red += c.R; green += c.G; blue += c.B;
                }
                var span = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                neutralEdges = warm >= stop * .02 && cool >= stop * .02 && span < stop * 52L;
                if (neutralEdges)
                {
                    var gray = Clamp((ink.R + 2 * ink.G + ink.B) / 4d);
                    ink = Color.FromRgb(gray, gray, gray);
                }
            }
            bool? subpixel = null;
            int bad = 0, grey = 0;
            bool vivid = jpeg && Math.Max(ink.R, Math.Max(ink.G, ink.B)) - Math.Min(ink.R, Math.Min(ink.G, ink.B)) > 160;
            for (var n = 0; n < stop; n++)
            {
                var k = queue[n];
                var c = data[k];
                var back = plain ? bg : map.At(k % w, k / w);
                // A broad grey patch under a vivid letter must pass the
                // displacement check for shadows. It is not JPEG ringing.
                if (vivid && c.G < 185 && Math.Abs(c.R - c.G) < 15 && Math.Abs(c.B - c.G) < 15 &&
                    Math.Min(back.R, Math.Min(back.G, back.B)) > 225 && ++grey > Math.Max(5, stop * .05))
                    throw Overprint();
                if (!SameInk(back, ink, c, jpeg, neutralEdges))
                {
                    subpixel ??= jpeg && PairedEdges(data, queue.AsSpan(0, stop), w, ink,
                        map.At((int)cx, (int)cy));
                    static bool Between(int c, int a, int b) => c >= Math.Min(a, b) - 56 && c <= Math.Max(a, b) + 56;
                    // A saturated stroke crossing neutral text is not
                    // explained by a phase shift of the RGB samples.
                    var coloredStroke = Difference(ink, Color.FromRgb(ink.G, ink.G, ink.G)) < 32 &&
                        Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 175 &&
                        Math.Abs(c.R + c.B - 2 * c.G) > 170;
                    if ((!subpixel.Value || coloredStroke || !Between(c.R, back.R, ink.R) || !Between(c.G, back.G, ink.G) ||
                        !Between(c.B, back.B, ink.B)) && ++bad > (jpeg ? Math.Max(2, stop / 60) : 1))
                        throw Overprint();
                }
                mask[k] = 2;
            }
            total += stop;
            components.Add(new(left, top, right, bottom, stop, ink) { NarrowStem = stem });
        }

        if (components.Count == 0 || total < Math.Max(9, expected.Width * size * .009) ||
            total > data.Length * .50) throw Reject("文字与图形无法可靠分开");
        return new(components, fringes, total, leftJunction, rightJunction, leftEdge, rightEdge);
    }

    // Short subpixel fringes have very little shape information. Only
    // connect them to a dark glyph if the same colour bias continues
    // through the one-pixel gap into the accepted edge, row by row.
    private static bool HasColourBridge(Color[] pixels, ScanRestoration map, byte[] contrast,
        int left, int right, int top, int bottom)
    {
        var paper = map.TL;
        if (!map.IsSolid || Math.Min(paper.R, Math.Min(paper.G, paper.B)) < 230) return false;
        var mask = map.Mask;
        int w = map.Width;
        int Tint(int i) => pixels[i].R - pixels[i].B - (paper.R - paper.B);

        bool Follows(int step, int side)
        {
            if (side + 2 * step < 0 || side + 2 * step >= w) return false;
            int sign = Math.Sign(Tint(top * w + side + step));
            if (sign == 0) return false;
            for (int y = top; y <= bottom; y++)
            {
                int gap = y * w + side + step, ink = gap + step;
                if (mask[ink] != 2 || contrast[ink] < 100 || mask[gap] != 0 ||
                    Tint(gap) * sign < 14 || Tint(ink) * sign < 18) return false;
                bool found = false;
                for (int x = left; x <= right; x++)
                {
                    int i = y * w + x;
                    if (mask[i] != 3) continue;
                    if (contrast[i] >= 68 || Tint(i) * sign < 14) return false;
                    found = true;
                }
                if (!found) return false;
            }
            return true;
        }

        return Follows(1, right) || Follows(-1, left);
    }

    // Subpixel-rendered type has opposite colour fringes on opposite
    // sides of a stem. Check that both polarities follow the horizontal
    // intensity gradient across the component. Normalize each channel
    // separately to handle coloured paper and coloured type.
    private static bool PairedEdges(Color[] data, ReadOnlySpan<int> pixels, int width, Color ink, Color paper)
    {
        double r = paper.R - ink.R, g = paper.G - ink.G, b = paper.B - ink.B;
        if (pixels.Length < 32 || Math.Abs(r) < 60 || Math.Abs(g) < 60 || Math.Abs(b) < 60) return false;
        double Density(Color c) => (paper.R - c.R) / r + (paper.G - c.G) / g + (paper.B - c.B) / b;
        int positive = 0, negative = 0;
        Span<int> agreement = stackalloc int[5];
        agreement.Clear();
        foreach (var i in pixels)
        {
            var c = data[i];
            double skew = (paper.R - c.R) / r - (paper.B - c.B) / b;
            if (Math.Abs(skew) < .23) continue;
            if (skew > 0) positive++; else negative++;
            int x = i % width;
            for (int j = 0; j < agreement.Length; j++)
            {
                var before = data[i - Math.Min(x, j + 1)];
                var after = data[i + Math.Min(width - 1 - x, j + 1)];
                var gradient = Density(before) - Density(after);
                if (Math.Abs(gradient) < .04) continue;
                agreement[j] += gradient * skew > 0 ? 1 : -1;
            }
        }
        int count = positive + negative;
        if (Math.Min(positive, negative) < Math.Max(4, pixels.Length * .045) || count < pixels.Length * .16) return false;
        foreach (var score in agreement)
            if (Math.Abs(score) >= count * .74) return true;
        return false;
    }

    private static bool SameInk(Color paper, Color ink, Color sample, bool jpeg, bool neutralEdges)
    {
        double r = paper.R - sample.R, g = paper.G - sample.G, b = paper.B - sample.B;
        double dr = paper.R - ink.R, dg = paper.G - ink.G, db = paper.B - ink.B;
        var len = dr * dr + dg * dg + db * db;
        if (len < 1) return false;
        var opacity = Math.Clamp((dr * r + dg * g + db * b) / len, 0, 1.2);
        var error = Math.Max(Math.Abs(r - dr * opacity), Math.Max(Math.Abs(g - dg * opacity), Math.Abs(b - db * opacity)));
        if (error <= (jpeg ? 44 : 32)) return true;
        if (!jpeg) return false;
        // The darkest samples in a blurred grey letter can be much darker
        // than its estimated median. They are still on the same colour ray.
        if (opacity >= 1.2 && Math.Abs(dr - dg) <= 8 && Math.Abs(db - dg) <= 8 &&
            Math.Abs(r - g) <= 12 && Math.Abs(b - g) <= 12) return true;
        if (neutralEdges && Math.Abs(r - b) < 176 && Math.Abs(r + b - 2 * g) < 112 &&
            Math.Max(Math.Abs(r - g), Math.Abs(b - g)) < 122) return true;
        // Chroma subsampling blurs colour much more than luminance. Accept
        // only samples on the same side of neutral, with compatible hue.
        var u = dr - dg; var v = db - dg;
        var norm = u * u + v * v;
        if (norm < 40 * 40) return false;
        var chroma = ((r - g) * u + (b - g) * v) / norm;
        if (norm > 115 * 115 && error < 72 && chroma > .30 && chroma <= 1.4 &&
            Math.Abs(r - g - chroma * u) < 58 && Math.Abs(b - g - chroma * v) < 58) return true;
        return chroma is >= -.08 and <= 1.45 &&
            Math.Abs(r - g - chroma * u) < 38 && Math.Abs(b - g - chroma * v) < 38 &&
            Math.Abs(chroma - opacity) < .86;
    }
}
