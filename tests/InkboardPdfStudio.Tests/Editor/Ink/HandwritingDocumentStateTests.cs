using System.Windows.Media;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class HandwritingDocumentStateTests
{
    public static void Run()
    {
        SerializeRoundTrip_ShouldPreserveAllStrokeData();
        SerializeRoundTrip_ShouldPreserveShapeAnnotations();
        SerializeRoundTrip_ShouldPreserveCommentAndLayerMetadata();
        SerializeRoundTrip_ShouldPreserveCommentBoundaryRadius();
        InkCodec_ShouldRoundTripPressureAndDrawingAttributes();
        StrokeCollectionConverter_ShouldPreserveEveryPointAndPressure();
        PageState_ShouldKeepSerializedInkCountsInSync();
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

    private static void SerializeRoundTrip_ShouldPreserveCommentAndLayerMetadata()
    {
        var layerContent = new HandwritingDocumentState(
            "C:\\docs\\sample.pdf#layer:layer-1",
            new[] { new HandwritingPageState(1, Array.Empty<HandwritingStroke>(), 680, 470) });
        var original = new HandwritingDocumentState(
            "C:\\docs\\sample.pdf",
            Array.Empty<HandwritingPageState>(),
            new[]
            {
                new HandwritingCommentState(
                    2,
                    42,
                    58,
                    "Layer note",
                    Colors.DarkBlue,
                    Colors.LightBlue,
                    2.5,
                    "comment-1",
                    CommentAnnotationKind.Layer,
                    "layer-1",
                    Colors.DarkGreen,
                    Colors.DarkOrange,
                    Colors.LightYellow,
                    Colors.DarkSlateGray,
                    480,
                    180,
                    18,
                    8,
                    16,
                    false,
                    44,
                    10,
                    5),
            },
            Layers: new[]
            {
                new HandwritingLayerState("layer-1", "Review layer", layerContent, 1.5, 18, 24, 2),
            });

        var restored = HandwritingDocumentStateSerializer.Deserialize(
            HandwritingDocumentStateSerializer.Serialize(original));

        TestAssert.Equal(1, restored.Comments?.Count ?? 0);
        TestAssert.Equal("comment-1", restored.Comments![0].Id);
        TestAssert.Equal(CommentAnnotationKind.Layer, restored.Comments[0].Kind);
        TestAssert.Equal("layer-1", restored.Comments[0].LayerId);
        TestAssert.Equal(Colors.DarkGreen, restored.Comments[0].MarkerColor);
        TestAssert.Equal(Colors.DarkOrange, restored.Comments[0].CardBorderColor);
        TestAssert.Equal(Colors.LightYellow, restored.Comments[0].CardFillColor);
        TestAssert.Equal(Colors.DarkSlateGray, restored.Comments[0].TextColor);
        TestAssert.Equal(480d, restored.Comments[0].CardWidth);
        TestAssert.Equal(180d, restored.Comments[0].CardMinHeight);
        TestAssert.Equal(18d, restored.Comments[0].CardPadding);
        TestAssert.Equal(8d, restored.Comments[0].CardCornerRadius);
        TestAssert.Equal(16d, restored.Comments[0].FontSize);
        TestAssert.True(restored.Comments[0].ShowHoverPreview == false);
        TestAssert.Equal(44d, restored.Comments[0].MarkerSize);
        TestAssert.Equal(10d, restored.Comments[0].MarkerCornerRadius);
        TestAssert.Equal(5d, restored.Comments[0].MarkerPadding);
        TestAssert.Equal(1, restored.Layers?.Count ?? 0);
        TestAssert.Equal("Review layer", restored.Layers![0].Name);
        TestAssert.Equal(1.5, restored.Layers[0].ViewportZoom);
        TestAssert.Equal(18d, restored.Layers[0].ViewportOffsetX);
        TestAssert.Equal(24d, restored.Layers[0].ViewportOffsetY);
        TestAssert.Equal(2, restored.Layers[0].CurrentPageNumber);
    }

    private static void SerializeRoundTrip_ShouldPreserveCommentBoundaryRadius()
    {
        var original = new HandwritingDocumentState(
            "C:\\docs\\sample.pdf",
            Array.Empty<HandwritingPageState>(),
            new[]
            {
                new HandwritingCommentState(1, 42, 58, "tight", BoundaryRadius: 130),
                new HandwritingCommentState(1, 420, 580, "legacy"),
            });

        var restored = HandwritingDocumentStateSerializer.Deserialize(
            HandwritingDocumentStateSerializer.Serialize(original));

        TestAssert.Equal(2, restored.Comments?.Count ?? 0);
        TestAssert.Equal(130d, restored.Comments![0].BoundaryRadius ?? -1);
        TestAssert.True(
            restored.Comments[1].BoundaryRadius is null,
            "旧数据缺省时必须保持 null（运行时回退默认 22）。");
    }

    private static void InkCodec_ShouldRoundTripPressureAndDrawingAttributes()
    {
        var attributes = new DrawingAttributes
        {
            Color = Color.FromArgb(120, 250, 204, 21),
            Width = 12,
            Height = 12,
            FitToCurve = true,
            IsHighlighter = true,
            StylusTip = StylusTip.Ellipse,
            IgnorePressure = false,
        };
        var source = new StrokeCollection
        {
            new Stroke(
                new StylusPointCollection
                {
                    new StylusPoint(10, 20, 0.12f),
                    new StylusPoint(18, 30, 0.62f),
                    new StylusPoint(40, 50, 0.94f),
                })
            {
                DrawingAttributes = attributes,
            },
        };

        var encoded = HandwritingInkCodec.Encode(source);
        TestAssert.True(encoded is not null && encoded.Length < 2000);
        TestAssert.True(HandwritingInkCodec.TryDecode(encoded, out var restored));
        TestAssert.Equal(1, restored.Count);
        TestAssert.Equal(3, restored[0].StylusPoints.Count);
        for (var index = 0; index < source[0].StylusPoints.Count; index++)
        {
            TestAssert.True(Math.Abs(source[0].StylusPoints[index].X - restored[0].StylusPoints[index].X) < 0.02);
            TestAssert.True(Math.Abs(source[0].StylusPoints[index].Y - restored[0].StylusPoints[index].Y) < 0.02);
            TestAssert.True(
                Math.Abs(source[0].StylusPoints[index].PressureFactor - restored[0].StylusPoints[index].PressureFactor) < 0.001);
        }
        TestAssert.Equal(12d, restored[0].DrawingAttributes.Width);
        TestAssert.Equal(12d, restored[0].DrawingAttributes.Height);
        TestAssert.Equal(StylusTip.Ellipse, restored[0].DrawingAttributes.StylusTip);
        TestAssert.True(restored[0].DrawingAttributes.IsHighlighter);
        TestAssert.True(!restored[0].DrawingAttributes.IgnorePressure);
    }

    private static void StrokeCollectionConverter_ShouldPreserveEveryPointAndPressure()
    {
        var sourcePoints = new StylusPointCollection
        {
            new StylusPoint(10, 20, 0.08f),
            new StylusPoint(10.9, 20.6, 0.22f),
            new StylusPoint(11.8, 21.1, 0.48f),
            new StylusPoint(12.5, 21.9, 0.91f),
            new StylusPoint(13.2, 23.1, 0.35f),
            new StylusPoint(14.6, 24.4, 0.77f),
        };
        var source = new Stroke(sourcePoints);

        var converted = HandwritingStrokeCollectionConverter.Convert(
            new StrokeCollection { source },
            pageNumber: 3);

        TestAssert.Equal(1, converted.Count);
        TestAssert.Equal(sourcePoints.Count, converted[0].Points.Count);
        for (var index = 0; index < sourcePoints.Count; index++)
        {
            TestAssert.True(Math.Abs(sourcePoints[index].X - converted[0].Points[index].X) < 0.001);
            TestAssert.True(Math.Abs(sourcePoints[index].Y - converted[0].Points[index].Y) < 0.001);
            TestAssert.True(Math.Abs(sourcePoints[index].PressureFactor - converted[0].Points[index].Pressure) < 0.001);
        }
    }

    private static void PageState_ShouldKeepSerializedInkCountsInSync()
    {
        var source = new StrokeCollection
        {
            new Stroke(new StylusPointCollection
            {
                new StylusPoint(20, 30, 0.15f),
                new StylusPoint(21, 31, 0.85f),
            }),
        };
        var points = HandwritingStrokeCollectionConverter.Convert(source, pageNumber: 1);
        var page = new HandwritingPageState(
            1,
            points,
            680,
            470,
            HandwritingInkCodec.Encode(source),
            source.Count,
            source.Sum(stroke => stroke.StylusPoints.Count));

        TestAssert.Equal(1, page.SerializedInkStrokeCount);
        TestAssert.Equal(2, page.SerializedInkPointCount);
        TestAssert.Equal(2, page.Strokes[0].Points.Count);
    }
}
