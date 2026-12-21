using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class ScanInkSeparation
{
    // Irregular lighting on paper has curvature along both axes. A profile
    // drawn between two margins can fit those margins yet miss the centre.
    // Only spend time fitting a surface when the old model has real residuals.
    private static bool Uneven(ScanRestoration map, Color[] data)
    {
        int w = map.Width, h = map.Height;
        if (w < 48 || h < 20) return false;
        int mismatch = 0, samples = 0;
        for (int y = 2; y < h; y += 1 + h / 13)
        for (int x = 1; x < w; x += 1 + w / 32)
        {
            int d = Difference(map.At(x, y), data[y * w + x]);
            if (d is >= 5 and < 57) mismatch++;
            samples++;
        }
        return mismatch > samples * .105;
    }

    private readonly record struct Sample(int X, int Y, Color Color, bool Margin, bool Check);

    private static ScanRestoration? ShadedPaper(Color[] data, int w, int h, Rect area,
        bool jpeg, CancellationToken token, ScanRestoration? previous = null)
    {
        if (w < 48 || h < 20 || w > 16384 || h > 4096) return null;
        // The training and validation pixels are disjoint. Stratify in two
        // dimensions, avoiding regular strides that alias printed screens.
        var samples = new List<Sample>(18000);
        var stride = (int)Math.Ceiling(Math.Sqrt(data.Length / 18000d));
        for (int y0 = 0; y0 + stride <= h; y0 += stride)
        {
            token.ThrowIfCancellationRequested();
            for (int x0 = 0; x0 + stride <= w; x0 += stride)
            {
                var hash = unchecked((uint)x0 * 2654435761u + (uint)y0 * 2246822519u);
                var x = x0 + (int)((hash >> 8) % stride);
                var y = y0 + (int)((hash >> 17) % stride);
                bool margin = x < w * .06 || x > w * .94 || y < h * .12 || y > h * .88;
                samples.Add(new(x, y, data[y*w+x], margin, hash % 5 == 0));
            }
        }
        double U(int x) => x * 2d / (w - 1) - 1;
        double V(int y) => y * 2d / (h - 1) - 1;
        ScanRestoration.Light? fit = null;
        var errors = new int[256];
        Span<double> basis = stackalloc double[6];
        for (int pass = 0; pass < 5; pass++)
        {
            token.ThrowIfCancellationRequested();
            var equations = new double[6,9];
            int cutoff = 255;
            if (fit != null)
            {
                Array.Clear(errors);
                int count = 0;
                foreach (var s in samples)
                {
                    if (s.Check) continue;
                    errors[Difference(fit.At(U(s.X), V(s.Y)), s.Color)]++;
                    count++;
                }
                int target = (int)Math.Ceiling(count * .56);
                for (cutoff = 0; cutoff < 255 && (target -= errors[cutoff]) > 0; cutoff++) { }
                cutoff = Math.Clamp(cutoff * 2 + 2, jpeg ? 8 : 4, pass < 2 ? 110 : 33);
            }
            int used = 0;
            foreach (var s in samples)
            {
                if (s.Check) continue;
                double u = U(s.X), v = V(s.Y);
                if (fit != null && Difference(fit.At(u, v), s.Color) > cutoff) continue;
                int weight = pass <= 1 && s.Margin ? 4 : 1;
                basis[0] = 1; basis[1] = u; basis[2] = v;
                basis[3] = u*u; basis[4] = v*v; basis[5] = u*v;
                for (int i = 0; i < 6; i++)
                {
                    var t = weight * basis[i];
                    for (int j = 0; j < 6; j++) equations[i,j] += t * basis[j];
                    equations[i,6] += t * s.Color.R;
                    equations[i,7] += t * s.Color.G;
                    equations[i,8] += t * s.Color.B;
                }
                used++;
            }
            if (used < samples.Count * .36 || !SolveLight(equations)) return null;
            ScanRestoration.Channel Get(int j) => new(equations[0,j],equations[1,j],equations[2,j],
                equations[3,j],equations[4,j],equations[5,j]);
            fit = new(Get(6),Get(7),Get(8));
        }

        if (fit == null || !fit.Smooth) return null;
        var screen = jpeg ? null : Screen(data, w, h, samples, fit, token);
        var result = new ScanRestoration(area,w,h,new byte[data.Length],
            fit.At(-1,-1),fit.At(1,-1),fit.At(-1,1),fit.At(1,1)) { Lighting = fit, Grain = screen };

        // In each strip require independent support inside the line of text,
        // on both sides of its centre and at the outside margins. High local
        // variance, unknown photos and misleading borders cannot qualify.
        var cells = new (int Hits, int Total)[12];
        int hits = 0, all = 0, edges = 0, goodEdges = 0;
        int oldScore = 0, newScore = 0;
        foreach (var s in samples)
        {
            if (!s.Check) continue;
            int error = Difference(s.Color, result.At(s.X,s.Y));
            bool good = error <= (jpeg ? 7 : 3);
            if (s.Margin) { edges++; if (good) goodEdges++; }
            else
            {
                ref var cell = ref cells[(s.Y >= h/2 ? 6 : 0) + s.X*6/w];
                cell.Total++;
                if (good) cell.Hits++;
            }
            if (previous != null) oldScore += Math.Min(20, Difference(s.Color, previous.At(s.X,s.Y)));
            newScore += Math.Min(20, error);
            if (good) hits++;
            all++;
        }
        if (all < 150 || hits < all*.59 || goodEdges < edges*.7 ||
            cells.Any(c => c.Total < 3 || c.Hits < c.Total*.2) ||
            previous != null && oldScore <= newScore + all*.55) return null;
        return result;
    }

    // Six shared coefficients, three colour channels, partial pivoting.
    private static bool SolveLight(double[,] m)
    {
        for (int k = 0; k < 6; k++)
        {
            int best = k;
            for (int i = k+1; i < 6; i++)
                if (Math.Abs(m[i,k]) > Math.Abs(m[best,k])) best = i;
            if (Math.Abs(m[best,k]) < 1e-6) return false;
            if (best != k)
                for (int i=k; i<9; i++) (m[k,i],m[best,i]) = (m[best,i],m[k,i]);
            var divisor = m[k,k];
            for (int j=k; j<9; j++) m[k,j] /= divisor;
            for (int i=0; i<6; i++)
            {
                if (i == k) continue;
                var factor = m[i,k];
                for (int j=k; j<9; j++) m[i,j] -= factor*m[k,j];
            }
        }
        return true;
    }

    // Preserve faint repeated paper texture only with a measured period in
    // both directions. The phase is local to the original raster window.
    private static ScanRestoration.Screen? Screen(Color[] data, int w, int h,
        List<Sample> samples, ScanRestoration.Light fit, CancellationToken token)
    {
        int Residual(int x, int y)
        {
            var a = data[y*w+x];
            var b = fit.At(x * 2d / (w-1) - 1, y * 2d / (h-1) - 1);
            if (Difference(a,b)>18) return 100;
            return a.G - b.G;
        }
        var paper = samples.Where(s => !s.Check).Select(s => (s.X,s.Y,D:Residual(s.X,s.Y)))
            .Where(s => s.D!=100).ToArray();
        if (paper.Length < samples.Count*.41 || paper.Count(s => Math.Abs(s.D) >= 5) < paper.Length*.10) return null;
        int Period(bool horizontal)
        {
            for (int n=1; n<=Math.Min(12,(horizontal?w:h)/5); n++)
            {
                token.ThrowIfCancellationRequested();
                int valid = 0, exact = 0;
                foreach (var p in paper)
                {
                    var x = p.X + (horizontal ? n : 0);
                    var y = p.Y + (horizontal ? 0 : n);
                    if (x >= w || y >= h) continue;
                    var d = Residual(x,y);
                    if (d == 100) continue;
                    valid++;
                    if (Math.Abs(p.D-d)<=1) exact++;
                }
                if (valid >= paper.Length * .42 && exact >= valid * .965) return n;
            }
            return 0;
        }
        int px=Period(true), py=Period(false);
        if (px<=1 || py<=1) return null;
        var cells = Enumerable.Range(0,px*py).Select(_ => new List<int>()).ToArray();
        foreach (var p in paper) cells[(p.Y%py)*px + p.X%px].Add(p.D);
        var values = new sbyte[cells.Length];
        for (int i=0; i<cells.Length; i++)
        {
            if (cells[i].Count<9) return null;
            cells[i].Sort();
            int d=cells[i][cells[i].Count/2];
            if (Math.Abs(d)>15) return null;
            values[i]=(sbyte)d;
        }
        return new(px,py,values);
    }
}
