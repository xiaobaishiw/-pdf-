using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class HandwritingDocumentStateTests
{
    public static void Run()
    {
        SerializeRoundTrip_ShouldPreserveAllStrokeData();
        SerializeRoundTrip_ShouldPreserveShapeAnnotations();
    }

    private static void SerializeRoundTrip_ShouldPreserveAllStrokeData()
    {
        var original = new HandwritingDocumentState(
            "C:\\docs\\sample.pdf",
            new[]
            {
                new HandwritingPageState(
                    1,
                    new[]
                    {
                        new HandwritingStroke(
                            1,
                            EditorToolKind.Pen,
                            Colors.DarkRed,
                            2.5,
                            0.95,
                            true,
                            new[]
                            {
                                new HandwritingPoint(10, 20, 0.55, 0),
                                new HandwritingPoint(18, 30, 0.62, 16),
                            })
                    },
                    1000,
                    1500),
                new HandwritingPageState(
                    3,
                    Array.Empty<HandwritingStroke>(),
                    800,
                    1200),
            },
            new[]
            {
                new HandwritingCommentState(1, 42, 58, "Need a follow-up"),
            });

        var json = HandwritingDocumentStateSerializer.Serialize(original);
        var restored = HandwritingDocumentStateSerializer.Deserialize(json);

        TestAssert.Equal(original.SourcePath, restored.SourcePath);
        TestAssert.Equal(2, restored.Pages.Count);
        TestAssert.Equal(1, restored.Pages[0].PageNumber);
        TestAssert.Equal(1, restored.Pages[0].Strokes.Count);
        TestAssert.Equal(EditorToolKind.Pen, restored.Pages[0].Strokes[0].Tool);
        TestAssert.Equal(Colors.DarkRed, restored.Pages[0].Strokes[0].Color);
        TestAssert.Equal(2.5, restored.Pages[0].Strokes[0].Thickness);
        TestAssert.Equal(0.95, restored.Pages[0].Strokes[0].Opacity);
        TestAssert.True(restored.Pages[0].Strokes[0].SmoothLines);
        TestAssert.Equal(2, restored.Pages[0].Strokes[0].Points.Count);
        TestAssert.Equal(18d, restored.Pages[0].Strokes[0].Points[1].X);
        TestAssert.Equal(30d, restored.Pages[0].Strokes[0].Points[1].Y);
        TestAssert.Equal(0.62, restored.Pages[0].Strokes[0].Points[1].Pressure);
        TestAssert.Equal(TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(restored.Pages[0].Strokes[0].Points[1].TimestampMs));
        TestAssert.Equal(1000d, restored.Pages[0].LayoutWidth);
        TestAssert.Equal(1500d, restored.Pages[0].LayoutHeight);
        TestAssert.Equal(3, restored.Pages[1].PageNumber);
        TestAssert.Equal(0, restored.Pages[1].Strokes.Count);
        TestAssert.Equal(800d, restored.Pages[1].LayoutWidth);
        TestAssert.Equal(1200d, restored.Pages[1].LayoutHeight);
        TestAssert.Equal(1, restored.Comments?.Count ?? 0);
        TestAssert.Equal(1, restored.Comments![0].PageNumber);
        TestAssert.Equal(42d, restored.Comments[0].X);
        TestAssert.Equal(58d, restored.Comments[0].Y);
        TestAssert.Equal("Need a follow-up", restored.Comments[0].Text);
    }

    private static void SerializeRoundTrip_ShouldPreserveShapeAnnotations()
    {
        var original = new HandwritingDocumentState(
            "C:\\docs\\sample.pdf",
            Array.Empty<HandwritingPageState>(),
            Array.Empty<HandwritingCommentState>(),
            new[]
            {
                new HandwritingShapeState(2, 24, 36, 180, 96),
            });

        var json = HandwritingDocumentStateSerializer.Serialize(original);
        var restored = HandwritingDocumentStateSerializer.Deserialize(json);

        TestAssert.Equal(1, restored.Shapes?.Count ?? 0);
        TestAssert.Equal(2, restored.Shapes![0].PageNumber);
        TestAssert.Equal(24d, restored.Shapes[0].X);
        TestAssert.Equal(36d, restored.Shapes[0].Y);
        TestAssert.Equal(180d, restored.Shapes[0].Width);
        TestAssert.Equal(96d, restored.Shapes[0].Height);
    }
}
