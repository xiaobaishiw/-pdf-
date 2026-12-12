using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HoldToShapeSample(
    Point Position,
    double Pressure = 0.5,
    TimeSpan Timestamp = default);
