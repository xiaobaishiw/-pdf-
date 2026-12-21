using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private sealed record ReviewStroke(Point Start, Color Accent, HighlighterPath? Trace);
    private sealed record PageHighlighters(ReviewItem Summary, ReviewStroke[] Strokes)
    {
        // Bound the extra dispatcher work and memory. A dense drawing still has
        // a page entry with the correct stroke count even when there is no text.
        internal static PageHighlighters? Capture(ReviewItem summary, IEnumerable<Stroke> group, PageCoordinates space,
            Size view, ref int pointsLeft, CancellationToken token)
        {
            if (pointsLeft <= 0 || summary.Strokes > 4096) return null;
            var strokes = new List<ReviewStroke>(summary.Strokes);
            var useful = false;
            foreach (var stroke in group)
            {
                token.ThrowIfCancellationRequested();
                var points = stroke.StylusPoints;
                var tip = stroke.DrawingAttributes;
                var first = new Point(points[0].X, points[0].Y);
                HighlighterPath? trace = null;
                if (points.Count is >= 2 and <= 4096 && points.Count <= pointsLeft && tip.StylusTipTransform.IsIdentity)
                {
                    pointsLeft -= points.Count;
                    var path = new Point[points.Count];
                    for (int i = 0; i < points.Count; i++)
                        path[i] = space.FromView(new Point(points[i].X, points[i].Y), view);
                    trace = new(path, tip.Width * space.Size.Width / view.Width, tip.Height * space.Size.Height / view.Height);
                    useful = true;
                }
                strokes.Add(new(ReviewItem.Relative(first, view), tip.Color, trace));
            }
            return useful ? new(summary, strokes.ToArray()) : null;
        }

        internal ReviewItem[] Resolve(PageTextIndex index, CancellationToken token)
        {
            if (index.Lines.Count == 0) return [Summary];
            var locations = new Dictionary<(TextQuad First, TextQuad Last, string Text), int>();
            var results = new List<ReviewItem>();
            ReviewStroke? first = null;
            var unresolved = 0;
            foreach (var stroke in Strokes)
            {
                token.ThrowIfCancellationRequested();
                if (stroke.Trace == null ||
                    index.HighlightedText(Summary.PageNumber, stroke.Trace, token) is not { Quads.Count: > 0 } range)
                {
                    if (first == null || first.Start.Y > stroke.Start.Y) first = stroke;
                    unresolved++;
                    continue;
                }

                // Re-tracing exactly the same range counts as more ink, not as
                // another question. The same words elsewhere have different quads.
                var key = (range.Quads[0], range.Quads[^1], range.Text);
                if (locations.TryGetValue(key, out var prior))
                {
                    results[prior] = results[prior] with { Strokes = results[prior].Strokes + 1 };
                    continue;
                }
                locations[key] = results.Count;
                results.Add(Summary with
                {
                    Accent = stroke.Accent, Strokes = 1, Quote = range.Text, Quads = range.Quads.ToArray(),
                    Mask = RecallMask.From(range, index.Space.Size),
                    Fraction = ReviewItem.Relative(range.Quads[0].Center, index.Space.Size)
                });
            }
            if (first != null)
                results.Add(Summary with { Fraction = first.Start, Accent = first.Accent, Strokes = unresolved });
            return results.ToArray();
        }
    }
}
