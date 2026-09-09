namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingPoint(double X, double Y, double Pressure, double TimestampMs = 0);
