using System.Windows;
using InkboardPdfStudio.Services.Text;
using Microsoft.ML.OnnxRuntime;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class NeuralOcrEngine
{
    private IReadOnlyList<TextQuad> Detect(PixelSource image, Rect area, RunOptions run, CancellationToken token)
    {
        var longest = Math.Max(area.Width, area.Height);
        var factor = Math.Min(MaxDetSide / longest, Math.Clamp(800 / longest, 1, 2.5));
        static int ToStride(double length) => Math.Max(32, (int)Math.Round(length / 32) * 32);
        var w = ToStride(area.Width * factor);
        var h = ToStride(area.Height * factor);
        var pixels = w * h;
        var input = GC.AllocateUninitializedArray<float>(pixels * 3);
        for (var y = 0; y < h; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < w; x++)
            {
                image.Sample(area.Left + (x + .5) * area.Width / w, area.Top + (y + .5) * area.Height / h,
                    out var b, out var g, out var r);
                var i = y * w + x;
                input[i] = (b / 255 - .485f) / .229f;
                input[pixels + i] = (g / 255 - .456f) / .224f;
                input[2 * pixels + i] = (r / 255 - .406f) / .225f;
            }
        }

        using var result = Infer(_detection, run, input, h, w);
        var scores = result[0].GetTensorDataAsSpan<float>();
        var boxes = new List<TextQuad>();
        var seen = new bool[pixels];
        var queue = new int[pixels];
        var outline = new List<Point>();
        // Trace the DB probability mask directly. No extra imaging runtime is required.
        for (var i = 0; i < pixels; i++)
        {
            if ((i & 8191) == 0) token.ThrowIfCancellationRequested();
            if (seen[i] || scores[i] < .20f) continue;
            seen[i] = true;
            queue[0] = i;
            var end = 1;
            double sum = 0;
            outline.Clear();
            for (var start = 0; start < end; start++)
            {
                var p = queue[start];
                sum += scores[p];
                var x = p % w;
                var y = p / w;
                var edge = false;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var j = p + dy * w + dx;
                        if ((uint)(x + dx) >= w || (uint)(y + dy) >= h || scores[j] < .20f)
                        {
                            edge = true;
                            continue;
                        }
                        if (seen[j]) continue;
                        seen[j] = true;
                        queue[end++] = j;
                    }
                if (edge) outline.Add(new(x + .5, y + .5));
            }
            if (end < 12 || sum / end < .40 || outline.Count < 4 || outline.Count > 60_000) continue;
            var quad = FitTextBox(outline, end);
            if (quad.Height < 4 || quad.Width < 5) continue;
            boxes.Add(quad.Map(p => new Point(
                area.X + Math.Clamp(p.X / w, 0, 1) * area.Width,
                area.Y + Math.Clamp(p.Y / h, 0, 1) * area.Height)));
            if (boxes.Count >= 3000) break;
        }
        return boxes;
    }

    private static TextQuad FitTextBox(List<Point> points, int count)
    {
        // Monotone hull, followed by a minimum-area rotated rectangle. A point
        // cloud's principal axis alone is unstable on short CJK fragments.
        points.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        var hull = new List<Point>();
        void Append(Point point, int limit)
        {
            while (hull.Count > limit &&
                Vector.CrossProduct(hull[^1] - hull[^2], point - hull[^1]) <= 0)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(point);
        }
        foreach (var p in points) Append(p, 1);
        var cut = hull.Count;
        for (var j = points.Count - 2; j >= 0; j--) Append(points[j], cut);
        if (hull.Count < 4) return default;
        var best = double.MaxValue;
        var angle = 0d;
        for (var j = 1; j < hull.Count; j++)
        {
            var v = hull[j] - hull[j - 1];
            var theta = Math.Atan2(v.Y, v.X);
            var bounds = Project(hull, theta);
            var area = bounds.Width * bounds.Height;
            if (area >= best) continue;
            best = area;
            angle = theta;
        }

        if (best > count * 4.5) return default;
        var limits = Project(hull, angle);
        if (limits.Height > limits.Width * 1.32) angle += Math.PI / 2;
        angle = Math.IEEERemainder(angle, Math.PI);
        if (Math.Abs(angle + Math.PI / 2) < .001) angle = Math.PI / 2;
        if (Math.Abs(angle) < .012) angle = 0;
        limits = Project(hull, angle);
        if (limits.Height < 2 || limits.Width < 2) return default;
        var padding = 1.4 * limits.Width * limits.Height / (2 * (limits.Width + limits.Height));
        // Leave room for small punctuation outside the detector's shrunken text mask.
        limits.Inflate(padding + .5 + limits.Height * .24, padding + .5);
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        return TextQuad.FromRect(limits).Map(p => new Point(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos));
    }

    private static Rect Project(List<Point> points, double angle)
    {
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var bounds = Rect.Empty;
        foreach (var p in points) bounds.Union(new Point(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos));
        return bounds;
    }
}
