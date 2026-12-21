using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // Work in the original pixel grid, after every rotation, glyph and gap
    // check. A colour estimated from distant corners can leave a faint shadow
    // when a gentle gradient levels off near the end of a line. Only refine
    // confirmed pixels and never change the mask used for editing decisions.
    internal static ScanRestoration RefineRotatedFill(ScanRestoration map, Color[] data, CancellationToken token)
    {
        if (map.RestoredRgb is not { } rgb || map.HasShadow || map.RuleColors != null ||
            map.Mask.AsSpan().Contains((byte)4) || data.Length > 1_500_000) return map;
        int w = map.Width, h = map.Height;

        // First predict unseen paper samples with a small artificial gap.
        // Keep the original estimate if interpolation cannot predict the
        // surrounding background reliably or if there is no real improvement.
        int count = 0, accurate = 0, oldError = 0, newError = 0;
        for (int y = 5; y < h-5; y += 1+h/44)
        for (int x = 5; x < w-5; x += 1+w/53)
        {
            int i = y*w+x;
            if (map.Mask[i] != 0) continue;
            int delta = Difference(data[i], map.At(x,y));
            if (delta > 3 || !Estimate(x,y,5,out var estimate)) continue;
            int gap = Difference(data[i],estimate);
            count++;
            if (gap <= 1) accurate++;
            oldError += delta;
            newError += gap;
        }
        if (count < 50 || accurate < count*.98 || newError > oldError-count*.12) return map;

        var result = (byte[])rgb.Clone();
        for (int i = 0; i < data.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (map.Mask[i] == 0) continue;
            int x = i%w, y = i/w;
            if (!Estimate(x,y,1,out var corrected) || Difference(map.At(x,y),corrected) > 3) continue;
            result[3*i] = corrected.R;
            result[3*i+1] = corrected.G;
            result[3*i+2] = corrected.B;
        }
        return map with { RestoredRgb = result };

        bool Estimate(int x, int y, int first, out Color estimate)
        {
            double r = 0, g = 0, b = 0, weight = 0;
            int pairs = 0;
            for (int axis = 0; axis < 4; axis++)
            {
                int dx = axis switch { 1 => 0, 3 => -1, _ => 1 };
                int dy = axis == 0 ? 0 : 1;
                int left = Border(x,y,-dx,-dy,first,out var a);
                if (left == 0) continue;
                int right = Border(x,y,dx,dy,first,out var c);
                if (right == 0) continue;
                double value = 1d / (left*right*(dx*dx+dy*dy));
                double scale = value/(left+right);
                r += scale * (right*a.R + left*c.R);
                g += scale * (right*a.G + left*c.G);
                b += scale * (right*a.B + left*c.B);
                weight += value;
                pairs++;
            }
            estimate = pairs < 2 ? default : Color.FromRgb(Clamp(r/weight),Clamp(g/weight),Clamp(b/weight));
            return pairs >= 2;
        }

        int Border(int x, int y, int dx, int dy, int first, out Color sample)
        {
            sample = default;
            for (int d = first; d <= 24; d++)
            {
                int u = x+d*dx, v = y+d*dy;
                if ((uint)u >= w || (uint)v >= h) break;
                int pos = v*w+u;
                if (map.Mask[pos] != 0) continue;
                sample = data[pos];
                return Difference(map.At(u,v),sample) <= 3 ? d : 0;
            }
            return 0;
        }
    }
}
