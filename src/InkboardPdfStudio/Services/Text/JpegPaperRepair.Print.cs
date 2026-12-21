namespace InkboardPdfStudio.Services.Text;

internal static partial class JpegPaperRepair
{
    // The letters of two rows may share the very same JPEG block. Rounding
    // all 64 coefficients independently can shift a neighbour's colour by a
    // few levels, even though not one of its pixels was selected. Prefer
    // nearby integer coefficients that keep its decoded samples in their
    // original rounding intervals. Validate the final JPEG as usual.
    private static void ProtectPrint(ReadOnlySpan<byte> mask, ReadOnlySpan<byte> rgb,
        int width, int height, int channels, int x, int y, int sx, int sy,
        ReadOnlySpan<int> original, Span<int> values)
    {
        Span<int> indices = stackalloc int[64];
        int count = 0;
        for (var j = 0; j < 8; j++)
        for (var i = 0; i < 8; i++)
        {
            var left = x + i*sx;
            var top = y + j*sy;
            // Include the chroma interpolation support of each printed pixel.
            bool keep = false;
            for (int row = Math.Max(0,top-sy+1); !keep && row < Math.Min(height,top+2*sy-1); row++)
            for (int col = Math.Max(0,left-sx+1); col < Math.Min(width,left+2*sx-1); col++)
            {
                int p = row*width+col;
                if (mask[p] != 0) continue;
                var sample = rgb.Slice(p*channels,channels);
                if (sample[0]<240 || sample[^1]<240 || channels==3 && sample[1]<240)
                { keep = true; break; }
            }
            if (keep) indices[count++] = j*8+i;
        }
        if (count == 0) return;

        // Estimate the common 8-bit decoder's two-pass rounding. Its
        // column transform is scaled by sqrt(8) with two fractional bits.
        var scale = 4 * Math.Sqrt(8);
        Span<double> offset = stackalloc double[64];
        Span<double> error = stackalloc double[64];
        for (int p = 0; p < count; p++)
        {
            int pos = indices[p];
            double was = 0, now = 0;
            for (int k = 0; k < 64; k++)
            {
                now += Weight(k,pos) * values[k];
            }
            for (int u = 0; u < 8; u++)
            {
                double column = 0;
                for (int v = 0; v < 8; v++)
                    column += Basis[v*8+(pos >> 3)] * original[v*8+u];
                was += Math.Floor(column * scale + .5) * Basis[u*8 + (pos & 7)];
            }
            var level = Math.Floor(was / scale + .5);
            error[p] = now - level;
            offset[p] = was / scale - level;
        }
        bool checkLevels = false;
        for (int pass = 0; pass < 10; pass++)
        {
            double best = .004;
            int change = 0, index = 0;
            for (int k = 0; k < 64; k++)
            {
                double plus = 0, minus = 0;
                for (int p = 0; p < count; p++)
                {
                    var w = Weight(k,indices[p]);
                    var e = error[p];
                    var cost = Cost(e,offset[p]);
                    plus += cost-Cost(e+w,offset[p]);
                    minus += cost-Cost(e-w,offset[p]);
                }
                if (plus > best) { best = plus; change = 1; index = k; }
                if (minus > best) { best = minus; change = -1; index = k; }
            }
            if (change == 0)
            {
                if (checkLevels || sx == 1 && sy == 1) return;
                // Settle continuous error before considering the discrete
                // colour levels. Otherwise early ties can magnify drift.
                checkLevels = true;
                continue;
            }
            values[index] += change;
            for (int p = 0; p < count; p++) error[p] += change*Weight(index,indices[p]);
        }

        static double Weight(int k, int p) => Basis[(k & 7)*8+(p & 7)] * Basis[(k & 56)+(p >> 3)];
        double Cost(double e, double center)
        {
            // Leave a tenth of a level for decoder rounding. Also
            // minimise continuous error for readers using a different IDCT.
            var excess = Math.Max(0, Math.Abs(e) - .4);
            // A subsampled channel affects several neighbouring pixels.
            // If it actually crosses the original rounding boundary, count
            // the cost of losing half a level in addition to the slope.
            var crossed = checkLevels && Math.Abs(e) >= .5 ? .25 : 0;
            return 25*excess*excess + (e-center)*(e-center) + crossed;
        }
    }
}
