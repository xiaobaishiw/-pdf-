using System.Windows;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// One latest sample per viewport, shared by the pages in a continuous document.
/// Coordinates are relative to the screen-space overlay. Only real input can refresh
/// the sample. A render pass must never turn a fallback mouse position into pen input.
/// </summary>
public sealed class PenTipTracker
{
    private const int HoverLifetimeMs = 80;
    private const int ContactLifetimeMs = 250;
    private long _lastPacket;
    private int? _pen;
    private Point _point;
    private bool _contact;

    public bool SuppressMouseFallback { get; private set; }

    public void RecordPen(int id, Point point, bool contact, long now)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
        {
            return;
        }

        _pen = id;
        _point = point;
        _contact = contact;
        _lastPacket = now;
        SuppressMouseFallback = false;
    }

    public bool TryGetPen(long now, out Point point, out bool contact)
    {
        point = _point;
        contact = _contact;
        return _pen.HasValue && now - _lastPacket <= (_contact ? ContactLifetimeMs : HoverLifetimeMs);
    }

    public void RecordMouse(bool promoted, long now)
    {
        if (promoted || (TryGetPen(now, out _, out var contact) && contact))
        {
            return;
        }

        _pen = null;
        SuppressMouseFallback = false;
    }

    public void Leave(int id)
    {
        if (_pen == id)
        {
            _pen = null;
            // The system cursor may remain at the last pen location after proximity loss.
            SuppressMouseFallback = true;
        }
    }
}
