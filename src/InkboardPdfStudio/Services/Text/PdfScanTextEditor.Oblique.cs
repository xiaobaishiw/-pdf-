using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class PdfScanTextEditor
{
    // Sample an oriented strip only for analysis. Nearest-neighbour samples on
    // a grid denser than sqrt(2) per original pixel preserve the actual colours,
    // even at 45 degrees. Write back at original centres, never rotate the PDF
    // image or clear the empty triangles of the axis-aligned bounding rectangle.
    private static ScanInkSeparation.Result Straighten(Color[] source, int width, int height,
        Rect grid, TextLine row, bool jpeg, CancellationToken token, double angle, Rect window, ref ScanTextFragment? fragment)
    {
        var axes = new TextAxes(angle);
        var dx = grid.Width / width;
        var dy = grid.Height / height;
        var density = 1.6 / Math.Min(dx, dy);
        var aligned = row.Map(axes.Align);
        var em = aligned.Bounds.Height;
        if (em / Math.Max(dx, dy) < 13 || window.IsEmpty || !window.Contains(aligned.Bounds) ||
            Math.Max(dx,dy) > 1.35 * Math.Min(dx,dy))
            throw Restricted("斜排字形太小或相邻图文太近");
        var w = checked((int)Math.Ceiling(window.Width * density));
        var h = checked((int)Math.Ceiling(window.Height * density));
        if (w < 16 || h < 12 || (long)w * h > 2_500_000)
            throw Restricted("斜排区域过大或太窄，请单独选择一行");
        var sx = window.Width / w;
        var sy = window.Height / h;
        var pixels = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
            var v = window.Y + (y + .5) * sy;
            for (int x = 0; x < w; x++)
            {
                var page = axes.Project(new Point(window.X + (x + .5) * sx, v));
                var ix = (int)Math.Floor((page.X - grid.X) / dx);
                var iy = (int)Math.Floor((page.Y - grid.Y) / dy);
                if ((uint)ix >= width || (uint)iy >= height)
                    throw Restricted("斜排区域超出原图");
                pixels[y * w + x] = source[iy * width + ix];
            }
        }
        var result = ScanInkSeparation.Analyze(pixels, w, h, window, aligned, jpeg, token);
        var paper = result.Map;
        if (!(result.UprightScore <= .115) || result.Underline || paper.HasShadow ||
            paper.RuleColors != null || result.GuardedInk.Count > 0)
            throw Restricted("无法核对斜排字形，或有图线和阴影与文字相接");
        var wholeRow = paper.Mask;
        if (fragment != null)
        {
            (result, fragment) = fragment.IsolateRotated(result, axes, pixels, jpeg, token);
            paper = result.Map;
        }
        var mask = new byte[source.Length];
        var rgb = paper.IsSolid ? null : new byte[source.Length * 3];
        var guards = new List<Rect>();
        var check = result.Ink;
        check.Inflate(em * .025, em * .025);
        var font = result.Foreground;
        for (int y = 0; y < height; y++)
        {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
            var py = grid.Y + (y + .5) * dy;
            int start = -1;
            for (int x = 0; x < width; x++)
            {
                var point = axes.Align(new Point(grid.X + (x + .5) * dx, py));
                var u = (int)Math.Floor((point.X - window.X) / sx);
                var v = (int)Math.Floor((point.Y - window.Y) / sy);
                var inside = (uint)u < w && (uint)v < h;
                int j = y * width + x;
                bool protect = false;
                if (inside)
                {
                    int sample = v * w + u;
                    var c = source[j];
                    var bg = paper.At(u, v);
                    var kind = paper.Mask[sample];
                    if (kind != 0 && pixels[sample] != c)
                        throw Restricted("笔画处于斜排采样边界");
                    static int Gap(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R),
                        Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                    // Neighbouring letters were confirmed in the full row. Leave
                    // them untouched and editable, not permanent diagram guards.
                    var neighbour = kind == 0 && wholeRow[sample] != 0;
                    if (!neighbour && kind != 1 && Gap(c, bg) > Math.Max(jpeg ? 44 : 23, Gap(font, bg) * .24))
                    {
                        if (check.Contains(point))
                            throw Restricted("斜排字形中有未确认的线条");
                        protect = true;
                        kind = 0;
                    }
                    // A faint antialiased pixel may fall between samples on
                    // the outer edge of a diagonal. Require the ink colour
                    // and a touching confirmed stroke in original coordinates.
                    if (!neighbour && !protect && kind == 0 && check.Contains(point) && FaintEdge(c, bg, font)) kind = 3;
                    mask[j] = kind;
                    if (rgb != null)
                    {
                        rgb[3*j] = bg.R;
                        rgb[3*j+1] = bg.G;
                        rgb[3*j+2] = bg.B;
                    }
                }
                if (protect && start < 0) start = x;
                if (start < 0 || protect && x < width - 1) continue;
                if (guards.Count >= 2048) throw Restricted("斜排文字周围的图形过于复杂");
                guards.Add(new Rect(grid.X + start * dx, grid.Y + y * dy, (x - start + (protect ? 1 : 0)) * dx, dy));
                start = -1;
            }
        }
        for (int k = 0; k < mask.Length; k++)
        {
            if (mask[k] != 3) continue;
            int x = k % width, y = k / width;
            mask[k] = 0;
            for (int v = Math.Max(0, y-1); v <= Math.Min(height-1, y+1); v++)
            for (int u = Math.Max(0, x-1); u <= Math.Min(width-1, x+1); u++)
                if (mask[v*width+u] == 1) mask[k] = 2;
        }
        var solid = paper.TL;
        var restored = new ScanRestoration(grid, width, height, mask, solid, solid, solid, solid) { RestoredRgb = rgb };
        return result with
        {
            Map = restored, AlignedInk = result.Ink, Ink = axes.Project(result.Ink), GuardedInk = guards
        };
    }

    private static bool FaintEdge(Color pixel, Color background, Color ink)
    {
        var r = ink.R - background.R;
        var g = ink.G - background.G;
        var b = ink.B - background.B;
        var length = r*r + g*g + b*b;
        if (length < 2500) return false;
        var x = pixel.R - background.R;
        var y = pixel.G - background.G;
        var z = pixel.B - background.B;
        var opacity = (x*r + y*g + z*b) / (double)length;
        return opacity is > 0 and < .19 && Math.Abs(x-opacity*r) <= 5 &&
            Math.Abs(y-opacity*g) <= 5 && Math.Abs(z-opacity*b) <= 5;
    }
}
