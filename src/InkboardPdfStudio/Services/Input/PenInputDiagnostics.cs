using System.Windows.Input;

namespace InkboardPdfStudio.Services.Input;

public sealed record PenInputDiagnosticSnapshot(
    string InputSource,
    string DeviceDescription,
    int SampleCount,
    double MinimumPressure,
    double MaximumPressure,
    bool HasPressureVariation)
{
    public string DisplayText => SampleCount == 0
        ? $"最近输入：{InputSource}（{DeviceDescription}）；该输入没有笔压采样。"
        : $"最近输入：{InputSource}（{DeviceDescription}）；采样 {SampleCount} 点，压力 {MinimumPressure:F3}–{MaximumPressure:F3}，{(HasPressureVariation ? "检测到压感变化" : "压力恒定或采样不足")}。";
}

public sealed class PenInputDiagnostics
{
    private readonly object _gate = new();
    private PenInputDiagnosticSnapshot? _latest;

    public static PenInputDiagnostics Shared { get; } = new();

    public event EventHandler<EventArgs>? Changed;

    public PenInputDiagnosticSnapshot? Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public void RecordPointer(string inputSource, string deviceDescription)
        => SetSnapshot(new PenInputDiagnosticSnapshot(inputSource, deviceDescription, 0, 0, 0, false));

    public void RecordStylus(string deviceDescription, IReadOnlyList<float> pressures)
        => RecordStylus(deviceDescription, GetPressureRange(pressures));

    internal void RecordStylus(string deviceDescription, StylusPointCollection points)
        => RecordStylus(deviceDescription, GetPressureRange(points, static point => point.PressureFactor));

    private void RecordStylus(string deviceDescription, (int, double, double) range)
    {
        var (count, minimum, maximum) = range;
        SetSnapshot(new PenInputDiagnosticSnapshot(
            "Windows Stylus / Ink",
            deviceDescription,
            count,
            minimum,
            maximum,
            count > 1 && maximum - minimum > 0.001));
    }

    public void RecordCollectedStroke(IReadOnlyList<float> pressures)
        => RecordCollectedStroke(pressures, static pressure => pressure);

    internal void RecordCollectedStroke(StylusPointCollection points)
        => RecordCollectedStroke(points, static point => point.PressureFactor);

    private void RecordCollectedStroke<T>(IReadOnlyList<T> pressures, Func<T, float> readPressure)
    {
        var current = Latest;
        if (current is null || !string.Equals(current.InputSource, "Windows Stylus / Ink", StringComparison.Ordinal))
        {
            return;
        }

        var (count, minimum, maximum) = GetPressureRange(pressures, readPressure);
        SetSnapshot(current with
        {
            SampleCount = count,
            MinimumPressure = minimum,
            MaximumPressure = maximum,
            HasPressureVariation = count > 1 && maximum - minimum > 0.001,
        });
    }

    public void Reset()
    {
        lock (_gate)
        {
            _latest = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static (int Count, double Minimum, double Maximum) GetPressureRange(IReadOnlyList<float> pressures)
        => GetPressureRange(pressures, static pressure => pressure);

    private static (int Count, double Minimum, double Maximum) GetPressureRange<T>(
        IReadOnlyList<T> pressures, Func<T, float> readPressure)
    {
        var count = 0;
        var minimum = double.PositiveInfinity;
        var maximum = double.NegativeInfinity;

        for (var index = 0; index < pressures.Count; index++)
        {
            var rawPressure = readPressure(pressures[index]);
            if (!float.IsFinite(rawPressure))
            {
                continue;
            }

            var pressure = Math.Clamp(rawPressure, 0f, 1f);
            count++;
            minimum = Math.Min(minimum, pressure);
            maximum = Math.Max(maximum, pressure);
        }

        return count == 0 ? (0, 0, 0) : (count, minimum, maximum);
    }

    private void SetSnapshot(PenInputDiagnosticSnapshot snapshot)
    {
        lock (_gate)
        {
            _latest = snapshot;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
