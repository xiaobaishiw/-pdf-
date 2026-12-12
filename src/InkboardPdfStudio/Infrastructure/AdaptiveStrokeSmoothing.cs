using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 笔迹平滑优化：自适应贝塞尔拟合，根据书写速度和曲率动态调整平滑强度。
/// 相比 WPF 内置的 FitToCurve，提供更精细的控制和更自然的手写质感。
/// </summary>
public static class AdaptiveStrokeSmoothing
{
    // 平滑强度分级
    private const double AggressiveSmoothingTolerance = 3.5;   // 慢速精描：强平滑，容差大
    private const double NormalSmoothingTolerance = 2.0;       // 正常书写：中等平滑
    private const double LightSmoothingTolerance = 1.2;        // 快速书写：轻平滑，保留笔势

    // 速度阈值（像素/秒）
    private const double SlowWritingSpeed = 150;
    private const double FastWritingSpeed = 600;

    /// <summary>
    /// 根据笔迹速度自适应平滑：慢速强平滑、快速轻平滑。
    /// </summary>
    public static StylusPointCollection SmoothStroke(StylusPointCollection points, double averageVelocity)
    {
        if (points.Count < 3)
        {
            return points;
        }

        var tolerance = CalculateTolerance(averageVelocity);
        return FitBezierCurve(points, tolerance);
    }

    /// <summary>
    /// 根据书写速度计算拟合容差：速度越慢，容差越大（平滑越强）。
    /// </summary>
    private static double CalculateTolerance(double velocity)
    {
        if (velocity < SlowWritingSpeed)
        {
            return AggressiveSmoothingTolerance;
        }

        if (velocity > FastWritingSpeed)
        {
            return LightSmoothingTolerance;
        }

        // 线性插值
        var ratio = (velocity - SlowWritingSpeed) / (FastWritingSpeed - SlowWritingSpeed);
        return AggressiveSmoothingTolerance - ratio * (AggressiveSmoothingTolerance - LightSmoothingTolerance);
    }

    /// <summary>
    /// Ramer-Douglas-Peucker 算法简化路径 + 三次贝塞尔拟合。
    /// 相比 WPF 的 FitToCurve（固定容差），这里根据局部曲率自适应调整。
    /// </summary>
    private static StylusPointCollection FitBezierCurve(StylusPointCollection points, double tolerance)
    {
        var simplified = SimplifyPath(points, tolerance);
        
        if (simplified.Count < 4)
        {
            return simplified;
        }

        // 对简化后的路径进行三次贝塞尔插值，生成更平滑的曲线
        var smoothed = new StylusPointCollection();
        smoothed.Add(simplified[0]);

        for (var i = 0; i < simplified.Count - 1; i++)
        {
            var p0 = simplified[i];
            var p1 = simplified[i + 1];

            // 使用前后点计算控制点（Catmull-Rom 样条）
            var prev = i > 0 ? simplified[i - 1] : p0;
            var next = i < simplified.Count - 2 ? simplified[i + 2] : p1;

            var control1 = new Point(
                p0.X + (p1.X - prev.X) / 6.0,
                p0.Y + (p1.Y - prev.Y) / 6.0);

            var control2 = new Point(
                p1.X - (next.X - p0.X) / 6.0,
                p1.Y - (next.Y - p0.Y) / 6.0);

            // 三次贝塞尔插值，生成8个中间点
            const int segments = 8;
            for (var t = 1; t <= segments; t++)
            {
                var ratio = t / (double)segments;
                var bezierPoint = EvaluateCubicBezier(
                    new Point(p0.X, p0.Y),
                    control1,
                    control2,
                    new Point(p1.X, p1.Y),
                    ratio);

                // 压感线性插值
                var pressure = p0.PressureFactor + (p1.PressureFactor - p0.PressureFactor) * ratio;
                smoothed.Add(new StylusPoint(bezierPoint.X, bezierPoint.Y, (float)pressure));
            }
        }

        return smoothed;
    }

    /// <summary>
    /// Ramer-Douglas-Peucker 路径简化算法。
    /// </summary>
    private static StylusPointCollection SimplifyPath(StylusPointCollection points, double tolerance)
    {
        if (points.Count < 3)
        {
            return points;
        }

        var simplified = new StylusPointCollection();
        SimplifyRecursive(points, 0, points.Count - 1, tolerance, simplified);
        return simplified;
    }

    private static void SimplifyRecursive(StylusPointCollection points, int start, int end, double tolerance, StylusPointCollection output)
    {
        if (end <= start + 1)
        {
            output.Add(points[start]);
            if (end > start)
            {
                output.Add(points[end]);
            }
            return;
        }

        var maxDistance = 0.0;
        var maxIndex = start;

        var lineStart = new Point(points[start].X, points[start].Y);
        var lineEnd = new Point(points[end].X, points[end].Y);

        for (var i = start + 1; i < end; i++)
        {
            var point = new Point(points[i].X, points[i].Y);
            var distance = PerpendicularDistance(point, lineStart, lineEnd);
            if (distance > maxDistance)
            {
                maxDistance = distance;
                maxIndex = i;
            }
        }

        if (maxDistance > tolerance)
        {
            var leftSegment = new StylusPointCollection();
            SimplifyRecursive(points, start, maxIndex, tolerance, leftSegment);
            
            var rightSegment = new StylusPointCollection();
            SimplifyRecursive(points, maxIndex, end, tolerance, rightSegment);
            
            // 合并左段（去掉重复的maxIndex点）和右段
            for (var i = 0; i < leftSegment.Count - 1; i++)
            {
                output.Add(leftSegment[i]);
            }
            for (var i = 0; i < rightSegment.Count; i++)
            {
                output.Add(rightSegment[i]);
            }
        }
        else
        {
            output.Add(points[start]);
            output.Add(points[end]);
        }
    }

    private static double PerpendicularDistance(Point point, Point lineStart, Point lineEnd)
    {
        var dx = lineEnd.X - lineStart.X;
        var dy = lineEnd.Y - lineStart.Y;
        var lengthSquared = dx * dx + dy * dy;

        if (lengthSquared < 1e-10)
        {
            return Math.Sqrt((point.X - lineStart.X) * (point.X - lineStart.X) +
                           (point.Y - lineStart.Y) * (point.Y - lineStart.Y));
        }

        var t = Math.Max(0, Math.Min(1, ((point.X - lineStart.X) * dx + (point.Y - lineStart.Y) * dy) / lengthSquared));
        var projX = lineStart.X + t * dx;
        var projY = lineStart.Y + t * dy;

        return Math.Sqrt((point.X - projX) * (point.X - projX) + (point.Y - projY) * (point.Y - projY));
    }

    /// <summary>
    /// 三次贝塞尔曲线插值。
    /// </summary>
    private static Point EvaluateCubicBezier(Point p0, Point p1, Point p2, Point p3, double t)
    {
        var u = 1 - t;
        var uu = u * u;
        var uuu = uu * u;
        var tt = t * t;
        var ttt = tt * t;

        var x = uuu * p0.X + 3 * uu * t * p1.X + 3 * u * tt * p2.X + ttt * p3.X;
        var y = uuu * p0.Y + 3 * uu * t * p1.Y + 3 * u * tt * p2.Y + ttt * p3.Y;

        return new Point(x, y);
    }

    /// <summary>
    /// 计算笔迹的平均书写速度（像素/秒），用于自适应平滑。
    /// </summary>
    public static double CalculateAverageVelocity(StylusPointCollection points, long startTicks, long endTicks)
    {
        if (points.Count < 2 || endTicks <= startTicks)
        {
            return 0;
        }

        var totalDistance = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            var dx = points[i].X - points[i - 1].X;
            var dy = points[i].Y - points[i - 1].Y;
            totalDistance += Math.Sqrt(dx * dx + dy * dy);
        }

        var elapsedSeconds = (endTicks - startTicks) / 10_000_000.0;  // 100ns ticks → seconds
        return totalDistance / elapsedSeconds;
    }
}
