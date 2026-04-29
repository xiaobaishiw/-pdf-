using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class StrokeSamplerTests
{
    public static void Run()
    {
        BeginStroke_AddsTheFirstSampleImmediately();
        TryAddSample_IgnoresSmallJitterAroundLastPoint();
        EndStroke_PreservesTheFinalSampleEvenWhenMovementIsSmall();
    }

    private static void BeginStroke_AddsTheFirstSampleImmediately()
    {
        var sampler = new StrokeSampler(minimumDistance: 2.0);

        sampler.BeginStroke(new Point(100, 200), pressure: 0.42, timestamp: TimeSpan.FromMilliseconds(16));

        TestAssert.Collection(
            sampler.Samples,
            sample =>
            {
                TestAssert.Equal(new Point(100, 200), sample.Position);
                TestAssert.Equal(0.42, sample.Pressure);
                TestAssert.Equal(TimeSpan.FromMilliseconds(16), sample.Timestamp);
            });
    }

    private static void TryAddSample_IgnoresSmallJitterAroundLastPoint()
    {
        var sampler = new StrokeSampler(minimumDistance: 2.0);
        sampler.BeginStroke(new Point(100, 200), pressure: 0.42, timestamp: TimeSpan.Zero);

        var accepted = sampler.TryAddSample(new Point(100.8, 200.6), pressure: 0.44, timestamp: TimeSpan.FromMilliseconds(4));

        TestAssert.True(!accepted);
        TestAssert.Equal(1, sampler.Samples.Count);
    }

    private static void EndStroke_PreservesTheFinalSampleEvenWhenMovementIsSmall()
    {
        var sampler = new StrokeSampler(minimumDistance: 2.0);
        sampler.BeginStroke(new Point(100, 200), pressure: 0.42, timestamp: TimeSpan.Zero);

        sampler.EndStroke(new Point(101, 201), pressure: 0.5, timestamp: TimeSpan.FromMilliseconds(32));

        TestAssert.Collection(
            sampler.Samples,
            first =>
            {
                TestAssert.Equal(new Point(100, 200), first.Position);
                TestAssert.Equal(0.42, first.Pressure);
            },
            last =>
            {
                TestAssert.Equal(new Point(101, 201), last.Position);
                TestAssert.Equal(0.5, last.Pressure);
                TestAssert.Equal(TimeSpan.FromMilliseconds(32), last.Timestamp);
            });
    }
}
