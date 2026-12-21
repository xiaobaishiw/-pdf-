using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// Remove small stair steps from a streamed pen, in the canvas coordinate system.
/// A step is estimated per stroke: a host pixel covers different page distances
/// at different zoom levels. Never filter page data on load, save, paste or undo.
/// </summary>
internal static class RemoteInkPath
{
    // A live packet cannot wait for future points. Correct mostly across the path.
    // A small bounded longitudinal component prevents wobble on slow diagonals.
    internal sealed class Preview
    {
        private readonly Point[] _tail = new Point[3];
        private int _length;
        private Point _last, _drawn;
        private double _step;

        internal Point Push(Point raw)
        {
            if (_length != 0 && raw == _last) return _drawn;
            var result = raw;
            if (_length > 0)
            {
                var delta = raw - _last;
                var dx = Math.Abs(delta.X);
                var dy = Math.Abs(delta.Y);
                double unit = Math.Min(dx,dy);
                if (unit < .02) unit = Math.Max(dx,dy);
                unit = Math.Clamp(unit,.02,1.5);
                _step = _length == 1 ? unit : Math.Min(unit,_step * 1.04);
                var direction = _last - _tail[Math.Max(0,_length - _tail.Length) % _tail.Length];
                double norm = direction.LengthSquared;
                if (_length >= 2 && norm > _step * _step && delta.LengthSquared < 64 * _step * _step)
                {
                    var motion = raw - _drawn;
                    double distance = motion * direction / norm;
                    if (distance >= 0)
                    {
                        var side = motion - distance * direction;
                        double ratio = side.Length / (2.1 * _step);
                        double weight = .82 / (1 + ratio * ratio * ratio);
                        double length = Math.Sqrt(norm);
                        double along = .32 * Math.Min(distance, _step / length);
                        var offset = weight * side + along * direction;
                        double cap = .8 * _step;
                        if (offset.LengthSquared > cap * cap) offset *= cap / offset.Length;
                        result -= offset;
                    }
                }
            }
            _tail[_length++ % _tail.Length] = raw;
            _last = raw;
            return _drawn = result;
        }
    }

    // The study passes already filtered pressure. Real commits take untouched
    // pen packets and publish both corrections in ONE WPF collection change.
    internal static bool Apply(Stroke stroke, bool includePressure = false)
    {
        bool PressureOnly()
        {
            if (includePressure) InkPressureSmoothing.Apply(stroke, responsive:true);
            return false;
        }

        var source = stroke.StylusPoints;
        if (source.Count < 6 || stroke.DrawingAttributes.IsHighlighter) return PressureOnly();
        Span<Point> path = source.Count <= 256 ? stackalloc Point[source.Count] : new Point[source.Count];
        Span<double> distances = source.Count <= 256 ? stackalloc double[source.Count] : new double[source.Count];
        distances[0] = 0;
        // Consecutive stationary samples, including pressure changes, belong to one
        // location. Expand back into the same number of points after filtering.
        int count = 0;
        for (int i=0; i<source.Count; i++)
        {
            var point = new Point(source[i].X, source[i].Y);
            if (count != 0)
            {
                if (point == path[count-1]) continue;
                distances[count] = distances[count-1] + (point - path[count-1]).Length;
            }
            path[count++] = point;
        }
        if (count < 6) return PressureOnly();
        var step = EstimateStep(path[..count]);
        if (step == 0 || distances[count-1] < 6 * step) return PressureOnly();
        bool pressure = includePressure && InkPressureSmoothing.CanSmooth(stroke);
        var result = new StylusPointCollection(source.Description, source.Count);
        bool changed = false;
        int index = 0;
        Point adjusted = path[0];
        for (int i=0; i<source.Count; i++)
        {
            var point = source[i];
            if (point.X != path[index].X || point.Y != path[index].Y)
            {
                index++;
                adjusted = index == count-1 ? path[index] : Smooth(path,distances,count,index,step);
                changed |= adjusted != path[index];
            }
            point.X = adjusted.X;
            point.Y = adjusted.Y;
            if (pressure && i > 0 && i < source.Count-1)
                point.PressureFactor = InkPressureSmoothing.Respond(source[i-1].PressureFactor, point.PressureFactor);
            result.Add(point);
        }
        if (changed || pressure) stroke.StylusPoints = result;
        return changed;
    }

    private static double EstimateStep(ReadOnlySpan<Point> path)
    {
        // Lower quartile of nonzero component steps. Sample at most 128 segments,
        // so long strokes have a fixed cost for estimating the coordinate grid.
        Span<double> samples = stackalloc double[256];
        int n = 0, stride = (path.Length - 2) / 128 + 1;
        for (int i=1; i<path.Length; i+=stride)
        {
            var delta = path[i] - path[i-1];
            if (Math.Abs(delta.X) >= .02) samples[n++] = Math.Abs(delta.X);
            if (Math.Abs(delta.Y) >= .02) samples[n++] = Math.Abs(delta.Y);
        }
        if (n < 5) return 0;
        samples[..n].Sort();
        return Math.Min(1.5, samples[(n-1)/4]);
    }

    // This is the per-point inner loop. Optimize it on the first stroke too.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static Point Smooth(ReadOnlySpan<Point> points, ReadOnlySpan<double> arc, int count, int i, double step)
    {
        // Pair samples at equal path distances, not equal times. Uneven packet
        // density and pauses then cannot pull the curve towards a slow spot.
        ReadOnlySpan<double> weights = [.96, .85, .70, .53, .36, .23, .13, .075, .038, .018];
        int left = i, right = i;
        var center = points[i];
        double extent = Math.Min(arc[i],arc[count-1]-arc[i]);
        Vector offset = default, narrow = default;
        double total = 1, local = 1, amount = 1, preserve = 1;
        for (int k=0; k<weights.Length; k++)
        {
            double distance = (k+1) * step;
            if (distance > extent) break;
            double a=arc[i]-distance, b=arc[i]+distance;
            while (left > 0 && arc[left] > a && i-left < 24) left--;
            while (right < count-1 && arc[right] < b && right-i < 24) right++;
            if (arc[left] > a || arc[right] < b || left == i || right == i) break;
            var before = points[left] + (points[left+1]-points[left]) * ((a-arc[left])/(arc[left+1]-arc[left]));
            var after = points[right] + (points[right-1]-points[right]) * ((arc[right]-b)/(arc[right]-arc[right-1]));
            var incoming = center - before;
            var outgoing = after - center;
            if (k == 2 || k == 4)
            {
                double denominator = Math.Sqrt(incoming.LengthSquared * outgoing.LengthSquared);
                if (denominator < .01 * distance * distance) return center;
                double alignment = incoming * outgoing / denominator;
                if (k == 2) preserve = Math.Clamp(alignment / .52,0,1);
                amount = Math.Min(amount,Math.Clamp((alignment-.39)/.53,0,1));
            }
            // Narrow the window near a bend instead of switching abruptly to raw points.
            if (k <= 2)
            {
                double w = k == 0 ? .78 : k == 1 ? .32 : .08;
                narrow += w * (outgoing - incoming);
                local += 2 * w;
            }
            offset += weights[k] * (outgoing - incoming);
            total += 2 * weights[k];
        }
        offset = (amount / total) * offset + ((1 - amount) * preserve / local) * narrow;
        double cap = .82 * step;
        if (offset.LengthSquared > cap*cap) offset *= cap / offset.Length;
        return center + offset;
    }
}
