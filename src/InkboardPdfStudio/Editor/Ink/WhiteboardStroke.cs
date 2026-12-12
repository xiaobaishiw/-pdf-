using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// Whiteboards grow to the left and top by moving all the original stylus
/// points. Keep WPF's already-computed outline for that translation only.
/// Hit testing, editing, undo and ISF all see the updated native points.
/// </summary>
internal sealed class WhiteboardStroke : Stroke
{
    private Geometry? _outline;
    private Rect _bounds;
    private Vector _offset;
    private bool _translating;

    private WhiteboardStroke(Stroke source)
        : base(source.StylusPoints.Clone(), source.DrawingAttributes.Clone())
    {
        foreach (var id in source.GetPropertyDataIds())
        {
            AddPropertyData(id, source.GetPropertyData(id));
        }
    }

    public static Stroke Prepare(Stroke stroke) =>
        stroke.GetType() == typeof(Stroke) && !stroke.DrawingAttributes.IsHighlighter
            ? new WhiteboardStroke(stroke)
            : stroke;

    public override void Transform(Matrix transform, bool applyToStylusTip)
    {
        if (applyToStylusTip || transform.M11 != 1 || transform.M22 != 1 ||
            transform.M12 != 0 || transform.M21 != 0 || DrawingAttributes.IsHighlighter)
        {
            ClearOutline();
            base.Transform(transform, applyToStylusTip);
            return;
        }

        if (_outline is null)
        {
            _bounds = base.GetBounds();
            _outline = GetGeometry();
        }
        _offset += new Vector(transform.OffsetX, transform.OffsetY);
        _translating = true;
        try
        {
            base.Transform(transform, false);
        }
        catch
        {
            ClearOutline();
            throw;
        }
        finally
        {
            _translating = false;
        }
    }

    protected override void OnInvalidated(EventArgs e)
    {
        if (!_translating) ClearOutline();
        base.OnInvalidated(e);
    }

    private void ClearOutline()
    {
        _outline = null;
        _offset = default;
    }

    public override Rect GetBounds()
    {
        if (_outline is null) return base.GetBounds();
        var result = _bounds;
        result.Offset(_offset);
        return result;
    }

    protected override void DrawCore(DrawingContext drawingContext, DrawingAttributes drawingAttributes)
    {
        // WPF supplies alternate attributes for selection, high contrast and
        // highlighters. Preserve native rendering for those paths.
        if (_outline is null || drawingAttributes != DrawingAttributes || drawingAttributes.IsHighlighter)
        {
            base.DrawCore(drawingContext, drawingAttributes);
            return;
        }

        var brush = new SolidColorBrush(drawingAttributes.Color);
        brush.Freeze();
        drawingContext.PushTransform(new TranslateTransform(_offset.X, _offset.Y));
        drawingContext.DrawGeometry(brush, null, _outline);
        drawingContext.Pop();
    }
}
