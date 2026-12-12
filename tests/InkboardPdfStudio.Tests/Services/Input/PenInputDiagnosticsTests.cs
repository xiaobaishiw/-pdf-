using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenInputDiagnosticsTests
{
    public static void Run()
    {
        PressureRange_ShouldIgnoreNonFiniteValuesAndClampBounds();
        PressureRange_ShouldReturnEmptyRangeForNoFiniteValues();
        StylusSnapshot_ShouldReportPressureVariation();
        PointerSnapshot_ShouldReportNoPressureSamples();
        CollectedStroke_ShouldUpdateOnlyStylusSnapshot();
    }

    private static void PressureRange_ShouldIgnoreNonFiniteValuesAndClampBounds()
    {
        var result = PenInputDiagnostics.GetPressureRange(
            new[] { float.NaN, float.PositiveInfinity, -0.5f, 0.2f, 1.5f });

        TestAssert.Equal(3, result.Count);
        TestAssert.True(Math.Abs(result.Minimum - 0) < 0.0001);
        TestAssert.True(Math.Abs(result.Maximum - 1) < 0.0001);
    }

    private static void PressureRange_ShouldReturnEmptyRangeForNoFiniteValues()
    {
        var result = PenInputDiagnostics.GetPressureRange(new[] { float.NaN, float.NegativeInfinity });

        TestAssert.Equal(0, result.Count);
        TestAssert.Equal(0d, result.Minimum);
        TestAssert.Equal(0d, result.Maximum);
    }

    private static void StylusSnapshot_ShouldReportPressureVariation()
    {
        var diagnostics = new PenInputDiagnostics();
        diagnostics.RecordStylus("Voidlink; 类型=Stylus; ID=7", new[] { 0.1f, 0.8f });

        var snapshot = diagnostics.Latest;
        TestAssert.True(snapshot is not null);
        TestAssert.Equal("Windows Stylus / Ink", snapshot!.InputSource);
        TestAssert.Equal(2, snapshot.SampleCount);
        TestAssert.True(snapshot.HasPressureVariation);
        TestAssert.True(snapshot.DisplayText.Contains("检测到压感变化", StringComparison.Ordinal));
    }

    private static void PointerSnapshot_ShouldReportNoPressureSamples()
    {
        var diagnostics = new PenInputDiagnostics();
        diagnostics.RecordPointer("Mouse", "鼠标指针");

        var snapshot = diagnostics.Latest;
        TestAssert.True(snapshot is not null);
        TestAssert.Equal(0, snapshot!.SampleCount);
        TestAssert.True(!snapshot.HasPressureVariation);
        TestAssert.True(snapshot.DisplayText.Contains("没有笔压采样", StringComparison.Ordinal));
    }

    private static void CollectedStroke_ShouldUpdateOnlyStylusSnapshot()
    {
        var diagnostics = new PenInputDiagnostics();
        diagnostics.RecordPointer("Mouse", "鼠标指针");
        diagnostics.RecordCollectedStroke(new[] { 0.2f, 0.9f });
        TestAssert.Equal(0, diagnostics.Latest!.SampleCount);

        diagnostics.RecordStylus("Voidlink", new[] { 0.5f });
        diagnostics.RecordCollectedStroke(new[] { 0.25f, 0.75f });
        TestAssert.Equal(2, diagnostics.Latest!.SampleCount);
        TestAssert.True(diagnostics.Latest.HasPressureVariation);
    }
}
