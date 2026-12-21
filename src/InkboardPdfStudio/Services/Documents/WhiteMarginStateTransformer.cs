using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Documents;

public static class WhiteMarginStateTransformer
{
    public static HandwritingDocumentState Transform(
        HandwritingDocumentState state,
        IEnumerable<int> affectedPages,
        double marginSize,
        string direction)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(affectedPages);

        if (!double.IsFinite(marginSize) || marginSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(marginSize));
        }

        var normalizedDirection = direction?.Trim().ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            "top" => "top",
            "bottom" => "bottom",
            _ => throw new ArgumentException("Margin direction must be left, right, top, or bottom.", nameof(direction)),
        };
        var pages = affectedPages.Where(page => page > 0).ToHashSet();
        var deltaX = normalizedDirection == "left" ? marginSize : 0;
        var deltaY = normalizedDirection == "top" ? marginSize : 0;
        var widthDelta = normalizedDirection is "left" or "right" ? marginSize : 0;
        var heightDelta = normalizedDirection is "top" or "bottom" ? marginSize : 0;

        string? TranslateSerializedInk(HandwritingPageState page)
        {
            if (string.IsNullOrEmpty(page.SerializedInk) || deltaX==0 && deltaY==0) return page.SerializedInk;
            if (!HandwritingInkCodec.TryDecode(page.SerializedInk, out var strokes))
                throw new System.IO.InvalidDataException("笔迹内容不完整，无法安全加白边。");
            var matrix = System.Windows.Media.Matrix.Identity;
            matrix.Translate(deltaX,deltaY);
            strokes.Transform(matrix, applyToStylusTip:false);
            return HandwritingInkCodec.Encode(strokes);
        }

        return state with
        {
            // Text boxes are measured from the top left of the visible page.
            // Markup QuadPoints are already in the underlying PDF coordinate space.
            TextStudio = state.TextStudio is { } studio ? studio with
            {
                Boxes = studio.Boxes.Select(box => pages.Contains(box.PageNumber)
                    ? box with { X=box.X+deltaX, Y=box.Y+deltaY } : box).ToArray()
            } : null,
            Pages = state.Pages.Select(page => pages.Contains(page.PageNumber)
                ? page with
                {
                    SerializedInk = TranslateSerializedInk(page),
                    LayoutWidth = page.LayoutWidth > 0 ? page.LayoutWidth + widthDelta : page.LayoutWidth,
                    LayoutHeight = page.LayoutHeight > 0 ? page.LayoutHeight + heightDelta : page.LayoutHeight,
                    Strokes = page.Strokes.Select(stroke => stroke with
                    {
                        Points = stroke.Points.Select(point => point with
                        {
                            X = point.X + deltaX,
                            Y = point.Y + deltaY,
                        }).ToArray(),
                    }).ToArray(),
                }
                : page).ToArray(),
            Comments = state.Comments?.Select(comment => pages.Contains(comment.PageNumber)
                ? comment with { X = comment.X + deltaX, Y = comment.Y + deltaY }
                : comment).ToArray(),
            Shapes = state.Shapes?.Select(shape => pages.Contains(shape.PageNumber)
                ? shape with { X = shape.X + deltaX, Y = shape.Y + deltaY }
                : shape).ToArray(),
            Images = state.Images?.Select(image => pages.Contains(image.PageNumber)
                ? image with { X = image.X + deltaX, Y = image.Y + deltaY }
                : image).ToArray(),
        };
    }
}
