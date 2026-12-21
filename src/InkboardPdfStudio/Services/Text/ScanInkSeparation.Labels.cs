using System.Windows;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // A bend in a connector can touch two borders of the inspection window
    // while never touching the word inside it. A failed inspection gets this
    // fallback only after both the ordinary and expanded windows were tried.
    private static IReadOnlyList<Rect> VerifyDetachedLabel(List<int> pixels, Rect area, int w, int h,
        Rect expected, TextLine line, int x0, int y0, int x1, int y1, double score, bool jpeg)
    {
        if (pixels.Count == 0 || line.Confidence < .94 || line.Text.Length is < 2 or > 32 ||
            line.Text.Count(char.IsLetterOrDigit) < 2 || !double.IsFinite(score) || score > .11 ||
            expected.Height < 14 || x1 - x0 < expected.Width * .68 || y1 - y0 < expected.Height * .40 ||
            x0 <= 0 || x1 >= w || y0 <= 0 || y1 >= h)
            throw Boundary("无法确认图线旁的字形是否完整");

        // Keep a strip of paper between the fitted ink and all ambiguous
        // components. Retain their actual contours rather than their bounding
        // boxes, which can surround the label on two or even three sides.
        int gap = jpeg ? 3 : 2;
        var guards = new List<Rect>();
        pixels.Sort();
        var dx = area.Width / w;
        var dy = area.Height / h;
        for (int i = 0; i < pixels.Count;)
        {
            int y = pixels[i] / w, left = pixels[i++] % w;
            int right = left + 1;
            while (i < pixels.Count && pixels[i] / w == y && pixels[i] % w == right)
            {
                right++;
                i++;
            }
            if (y >= y0 - gap && y < y1 + gap && left < x1 + gap && right > x0 - gap)
                throw Boundary("文字与图线之间没有足够的空隙");
            if (guards.Count >= 2048) throw Boundary("文字周围的图线过于复杂");
            guards.Add(new Rect(area.X + (left - .5) * dx, area.Y + (y - .5) * dy,
                (right - left + 1) * dx, 2 * dy));
        }
        return guards;
    }

    // Detection sometimes includes the tip of a leader and a large strip
    // of paper beside a label. Prove the *entire* text on a smaller footprint.
    // The only pixels this test can affect are already proven glyph components.
    private static IReadOnlyList<Rect>? PaddedLabel(TextLine line, Rect area, Rect expected,
        int w, int h, int x0, int y0, int x1, int y1, byte[] mask, byte[] contrast, bool jpeg,
        CancellationToken token)
    {
        var text = line.Text;
        if (text.Length is < 1 or > 12 || line.Confidence < .94 ||
            !text.All(c => char.IsAsciiLetterOrDigit(c) || c == '.') ||
            !text.Any(c => char.IsAsciiLetterOrDigit(c) && c is not ('l' or 'I' or '1')) ||
            text.EndsWith('.') && text.Length > 3 || text.Count(c=>c=='.')>1) return null;
        int width = x1 - x0, height = y1 - y0;
        if (width < 10 || height < 14 || width < expected.Width * (text.Length==1 ? .3 : .41) ||
            height < expected.Height * .47 || height > expected.Height * 1.02 ||
            x0 < expected.Left - expected.Height * .12 || x1 > expected.Right + expected.Height * .12 ||
            Math.Abs((y1 + y0 - expected.Top - expected.Bottom) * .5) > expected.Height * .20 ||
            Math.Max(x0-expected.Left, expected.Right-x1) > expected.Height*1.32) return null;
        int gap = jpeg ? 3 : 2;
        if (x0 < gap || x1 + gap > w || y0 < gap || y1 + gap > h) return null;
        ScanFontMatch.Match(text, mask, contrast, w, x0, y0, width, height, token, out var score);
        // Narrow stems, border rules and low-confidence blobs are ambiguous.
        if (!double.IsFinite(score) || score > (text.Length == 1 ? .116 : .088)) return null;
        var dx = area.Width / w;
        var dy = area.Height / h;
        var guards = new List<Rect>();
        int ink = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w;)
        {
            var at = y*w+x;
            if (mask[at] == 2) { ink++; x++; continue; }
            if (contrast[at] < (jpeg ? 42 : 32) || (jpeg && mask[at] == 0 && contrast[at] < 63))
            {
                // Collect already checked one- or two-pixel JPEG speckles.
                // Actual lines, curves and neighbouring glyphs have mask 3/4.
                x++;
                continue;
            }
            int left=x++;
            while (x<w && mask[y*w+x]!=2 && contrast[y*w+x] >= (jpeg ? 42 : 32)) x++;
            if (y >= y0-gap && y < y1+gap && x > x0-gap && left < x1+gap) return null;
            if (guards.Count>=1024) return null;
            guards.Add(new(area.X+(left-.5)*dx,area.Y+(y-.5)*dy,(x-left+1)*dx,2*dy));
        }
        return ink >= width*height*.085 && ink <= width*height*.79 ? guards : null;
    }
}
