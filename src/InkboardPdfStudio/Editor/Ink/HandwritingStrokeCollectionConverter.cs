using System.Windows.Ink;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingStrokeCollectionConverter
{
    public static IReadOnlyList<HandwritingStroke> Convert(StrokeCollection strokes, int pageNumber)
    {
        var convertedStrokes = new List<HandwritingStroke>(strokes.Count);

        foreach (var stroke in strokes)
        {
            var attributes = stroke.DrawingAttributes;
            // 持久化必须写“作者色”（存储色），绝不能写显示色：暗色模式下白板深色
            // 表面的黑色字迹显示为白色，若把显示色存档，字迹会被永久烤成白色，
            // 到白纸 PDF 上就“消失”了。无作者色登记（外部载入）时以当前色为准。
            var color = HandwritingLayer.TryGetStrokeAuthoredColor(stroke, out var authored)
                ? authored
                : attributes.Color;
            var points = new List<HandwritingPoint>(stroke.StylusPoints.Count);

            foreach (var point in stroke.StylusPoints)
            {
                points.Add(new HandwritingPoint(point.X, point.Y, point.PressureFactor));
            }

            convertedStrokes.Add(new HandwritingStroke(
                pageNumber,
                attributes.IsHighlighter ? EditorToolKind.Highlighter : EditorToolKind.Pen,
                Color.FromArgb(255, color.R, color.G, color.B),
                GetPersistedStrokeThickness(attributes),
                color.A / 255.0,
                attributes.FitToCurve,
                points.AsReadOnly()));
        }

        return convertedStrokes.AsReadOnly();
    }

    private static double GetPersistedStrokeThickness(DrawingAttributes attributes)
    {
        if (!attributes.IsHighlighter)
        {
            return Math.Max(0.5, Math.Max(attributes.Width, attributes.Height));
        }

        var width = Math.Max(0.5, attributes.Width);
        var height = Math.Max(0.5, attributes.Height);
        if (Math.Abs(width - height) < 0.01)
        {
            return width;
        }

        return Math.Max(0.5, Math.Min(width / 0.42, height / 1.95));
    }
}
