using System.Windows;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class PdfScanTextEditor
{
    // A rotated page and a rotated bitmap are two independent transforms.
    // Derive the final pixel order from the four actual placement corners
    // (including the PDF crop and /Rotate), without any bitmap resampling.
    private sealed record Tile(PageImageInfo Image, Raster Raster, Rect Area, int Turn)
    {
        internal int Width => Turn % 2 == 0 ? Raster.Width : Raster.Height;
        internal int Height => Turn % 2 == 0 ? Raster.Height : Raster.Width;

        internal static int QuarterTurns(TextQuad quad)
        {
            var bounds = quad.Bounds;
            var corners = new[] { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft };
            for (var i = 0; i < 4; i++)
            {
                if ((quad.TopLeft - corners[i]).Length <= .05 &&
                    (quad.TopRight - corners[(i+1)%4]).Length <= .05 &&
                    (quad.BottomRight - corners[(i+2)%4]).Length <= .05 &&
                    (quad.BottomLeft - corners[(i+3)%4]).Length <= .05) return i;
            }
            throw Restricted("底图有镜像、斜切或非直角变换");
        }

        private (int X, int Y) Source(int x, int y) => Turn switch
        {
            1 => (y, Raster.Height-1-x),
            2 => (Raster.Width-1-x, Raster.Height-1-y),
            3 => (Raster.Width-1-y,x),
            _ => (x,y)
        };

        internal (int R, int G, int B) Color(int x, int y)
        {
            var pt = Source(x, y);
            return Raster.Color(pt.X,pt.Y);
        }

        // Only the affected strip is transposed, so JPEG repair, conflict
        // checking and subsequent edits continue to use true stream offsets.
        internal ScanLineChange ToSource(ScanLineChange patch, CancellationToken token)
        {
            if (Turn == 0) return patch;
            var part = patch.Pixels;
            var input = patch.Restore!;
            var a = Source(part.X,part.Y);
            var b = Source(part.X+part.Width-1,part.Y+part.Height-1);
            var raw = new Int32Rect(Math.Min(a.X,b.X), Math.Min(a.Y,b.Y), Math.Abs(a.X-b.X)+1, Math.Abs(a.Y-b.Y)+1);
            var mask = new byte[raw.Width * raw.Height];
            var rgb = input.IsSolid && input.RuleColors == null ? null : new byte[3 * mask.Length];
            for (int j = 0; j < part.Height; j++)
            {
                if ((j & 31) == 0) token.ThrowIfCancellationRequested();
                for (int i = 0; i < part.Width; i++)
                {
                    var pt = Source(part.X+i,part.Y+j);
                    var to = (pt.Y-raw.Y)*raw.Width + pt.X-raw.X;
                    int x = patch.OffsetX+i, y = patch.OffsetY+j;
                    mask[to] = input.Mask[y*input.Width+x];
                    if (rgb == null) continue;
                    var ink = input.At(x,y);
                    rgb[3*to] = ink.R; rgb[3*to+1] = ink.G; rgb[3*to+2] = ink.B;
                }
            }
            var dx = input.Area.Width / input.Width;
            var dy = input.Area.Height / input.Height;
            var area = new Rect(input.Area.X+patch.OffsetX*dx,input.Area.Y+patch.OffsetY*dy,part.Width*dx,part.Height*dy);
            var c = input.TL;
            var output = new ScanRestoration(area,raw.Width,raw.Height,mask,c,c,c,c)
                { HasShadow = input.HasShadow, RestoredRgb = rgb };
            return patch with { Pixels = raw, OffsetX = 0, OffsetY = 0, Restore = output, ImageQuarterTurns = Turn };
        }
    }
}
