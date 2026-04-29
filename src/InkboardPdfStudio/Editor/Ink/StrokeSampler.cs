using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record StrokeSample(Point Position, double Pressure, TimeSpan Timestamp);

public sealed class StrokeSampler
{
    private readonly double _minimumDistance;
    private readonly List<StrokeSample> _samples = [];
    private bool _hasActiveStroke;

    public StrokeSampler(double minimumDistance = 1.0)
    {
        _minimumDistance = minimumDistance;
    }

    public IReadOnlyList<StrokeSample> Samples => _samples;

    public void BeginStroke(Point position, double pressure, TimeSpan timestamp)
    {
        _samples.Clear();
        _samples.Add(new StrokeSample(position, pressure, timestamp));
        _hasActiveStroke = true;
    }

    public bool TryAddSample(Point position, double pressure, TimeSpan timestamp)
    {
        EnsureStrokeStarted();

        var nextSample = new StrokeSample(position, pressure, timestamp);
        if (!ShouldKeepSample(nextSample, _samples[^1]))
        {
            return false;
        }

        _samples.Add(nextSample);
        return true;
    }

    public void EndStroke(Point position, double pressure, TimeSpan timestamp)
    {
        EnsureStrokeStarted();

        var finalSample = new StrokeSample(position, pressure, timestamp);
        if (!AreEquivalent(_samples[^1], finalSample))
        {
            _samples.Add(finalSample);
        }

        _hasActiveStroke = false;
    }

    private bool ShouldKeepSample(StrokeSample nextSample, StrokeSample lastSample)
    {
        if (AreEquivalent(lastSample, nextSample))
        {
            return false;
        }

        return Distance(lastSample.Position, nextSample.Position) >= _minimumDistance;
    }

    private static bool AreEquivalent(StrokeSample left, StrokeSample right)
    {
        return left.Position == right.Position
               && left.Pressure.Equals(right.Pressure)
               && left.Timestamp == right.Timestamp;
    }

    private static double Distance(Point left, Point right)
    {
        var deltaX = left.X - right.X;
        var deltaY = left.Y - right.Y;
        return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private void EnsureStrokeStarted()
    {
        if (!_hasActiveStroke || _samples.Count == 0)
        {
            throw new InvalidOperationException("BeginStroke must be called before sampling points.");
        }
    }
}
