using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>Keep the single native InkCanvas and its native DynamicRenderer.
/// The opt-in renderer works on copies of the live pen packets.</summary>
public sealed class PenInkCanvas : InkCanvas
{
    private readonly RemoteRenderer? _remote;
    private bool _pendingPen;

    public PenInkCanvas()
    {
        if (RemotePenMode.Enabled)
            DynamicRenderer = _remote = new RemoteRenderer { Enabled = DynamicRenderer.Enabled };
    }

    internal void BeginPen(int stylusId, int tabletId, float pressure, Point? position = null)
    {
        if (_remote is null) return;
        var contact = new Contact(stylusId, tabletId, pressure);
        if (position is { } start)
        {
            contact.WorkerPath.Push(start);
            contact.UiPath.Push(start);
        }
        _pendingPen = true;
        _remote.Contact = contact;
    }

    // PreviewStylusUp ends rendering before the native collection callback.
    // Only the corresponding pen can opt in a new stroke. A mouse/touch starts clean.
    internal bool TakePenContact()
    {
        var result = _pendingPen;
        _pendingPen = false;
        return result;
    }

    // WPF can promote a pen-down to a mouse-down before the first render.
    // Do not depend on an optional tip highlight to tell if a pen is drawing.
    internal void BeginMouseInput()
    {
        if (_remote?.Contact is null) _pendingPen = false;
    }

    internal void EndPen()
    {
        if (_remote is not null) _remote.Contact = null;
    }

    internal static StylusPointCollection? PreparePreview(StylusPointCollection original, ref float previous,
        RemoteInkPath.Preview? path = null)
    {
        StylusPointCollection? preview = null;
        for (int i = 0; i < original.Count; i++)
        {
            var point = original[i];
            var raw = point.PressureFactor;
            var adjusted = InkPressureSmoothing.Respond(previous, raw);
            previous = raw;
            var location = new Point(point.X, point.Y);
            var shown = path?.Push(location) ?? location;
            if (adjusted == raw && location == shown) continue;
            preview ??= original.Clone();
            point.X = shown.X;
            point.Y = shown.Y;
            point.PressureFactor = adjusted;
            preview[i] = point;
        }
        return preview;
    }

    // The pen thread gets a new object per contact. It never queries WPF controls
    // or queues UI work. A late move cannot update the next stroke's pressure.
    private sealed class Contact(int stylus, int tablet, float pressure)
    {
        internal readonly int Stylus = stylus, Tablet = tablet;
        internal float WorkerPrevious = pressure, UiPrevious = pressure;
        internal readonly RemoteInkPath.Preview WorkerPath = new(), UiPath = new();
    }

    private sealed class RemoteRenderer : DynamicRenderer
    {
        internal volatile Contact? Contact;
        private readonly int _uiThread = Environment.CurrentManagedThreadId;
        private sealed record Probe(PenSessionTrace Trace, long Entered);

        protected override void OnStylusMoveProcessed(object callbackData, bool targetVerified)
        {
            if (callbackData is Probe probe)
                probe.Trace.Processed(probe.Entered, targetVerified);
            else
                base.OnStylusMoveProcessed(callbackData, targetVerified);
        }

        protected override void OnDraw(DrawingContext context, StylusPointCollection points,
            Geometry geometry, Brush fill)
        {
            var trace = Contact is not null ? PenSessionTrace.Current : null;
            var start = trace is null ? 0 : Stopwatch.GetTimestamp();
            base.OnDraw(context, points, geometry, fill);
            trace?.Draw(start);
        }

        protected override void OnStylusDown(RawStylusInput input)
        {
            Contact = null;
            base.OnStylusDown(input);
        }

        protected override void OnStylusMove(RawStylusInput input)
        {
            var current = Contact;
            if (input.StylusDeviceId == 0 || current is null || current.Stylus != input.StylusDeviceId ||
                current.Tablet != input.TabletDeviceId)
            {
                base.OnStylusMove(input);
                return;
            }

            var trace = PenSessionTrace.Current;
            var started = trace is null ? 0 : Stopwatch.GetTimestamp();
            var original = input.GetStylusPoints();
            var onUi = Environment.CurrentManagedThreadId == _uiThread;
            if (!onUi && trace is not null)
            {
                trace.WorkerPacket(original.Count);
                input.NotifyWhenProcessed(new Probe(trace, started));
            }
            // Coalesced packets can be presented to the same plug-in again on
            // the UI thread. Never feed these back into the pen thread's state.
            var preview = onUi
                ? PreparePreview(original, ref current.UiPrevious, current.UiPath)
                : PreparePreview(original, ref current.WorkerPrevious, current.WorkerPath);
            // DynamicRenderer consumes its own copy immediately. Restore the raw packet
            // for native collection, subsequent plug-ins, shape recognition and tracing.
            if (preview is not null) input.SetStylusPoints(preview);
            try { base.OnStylusMove(input); }
            finally
            {
                if (preview is not null) input.SetStylusPoints(original);
                trace?.Preview(started, onUi);
            }
        }
    }
}
