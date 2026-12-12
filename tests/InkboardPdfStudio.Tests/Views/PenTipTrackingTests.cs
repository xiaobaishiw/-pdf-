using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static class PenTipTrackingTests
{
    public static void Run()
    {
        LatestPenPacketWinsUntilRelease();
        ContactRemainsCenteredWhenTheViewportMoves();
    }

    private static void LatestPenPacketWinsUntilRelease()
    {
        var tracker = new PenTipTracker();
        tracker.RecordPen(3, new Point(20, 40), false, 0);
        for (var i = 1; i <= 500; i++)
        {
            var point = new Point(120 + Math.Sin(i) * 40, 90 + i * 0.05);
            tracker.RecordPen(3, point, true, i);
            tracker.RecordMouse(promoted: true, i);
            tracker.RecordMouse(promoted: false, i);
            tracker.Leave(7);
            TestAssert.True(tracker.TryGetPen(i, out var sample, out var contact) && contact);
            TestAssert.Equal(point, sample);
        }

        tracker.RecordPen(3, new Point(88, 104), false, 501);
        tracker.RecordMouse(promoted: true, 502);
        TestAssert.True(tracker.TryGetPen(502, out var end, out var writing) && !writing);
        TestAssert.Equal(new Point(88, 104), end);
        TestAssert.True(!tracker.TryGetPen(1000, out _, out _), "Rendering cannot refresh stale samples.");
        tracker.Leave(3);
        tracker.RecordMouse(promoted: true, 1001);
        TestAssert.True(tracker.SuppressMouseFallback);
        tracker.RecordMouse(promoted: false, 1002);
        TestAssert.True(!tracker.SuppressMouseFallback);
    }

    private static void ContactRemainsCenteredWhenTheViewportMoves()
    {
        var host = new Canvas { IsHitTestVisible = false };
        HandwritingLayer MakePage(double top) => new()
        {
            Width = 360, Height = 180, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, top, 0, 0),
            Strokes = new StrokeCollection(), SelectedTool = EditorToolKind.Pen,
            IsPenTipHighlightEnabled = true, TipHighlightHost = host,
        };
        var first = MakePage(0);
        var second = MakePage(200);
        var window = new Window
        {
            Content = new Grid { Children = { first, second, host } },
            Width = 440, Height = 460, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };

        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(HandwritingLayer);
            var tracker = (PenTipTracker)type.GetField("_tipTracker", flags)!.GetValue(first)!;
            var render = type.GetMethod("TipHighlightFrame_Rendering", flags)!;
            var cursor = (Grid)first.FindName("TipHighlightVisual");
            var next = (Grid)second.FindName("TipHighlightVisual");
            var canvas = (InkCanvas)first.FindName("InkSurface");
            void Frame()
            {
                // CompositionTarget.Rendering runs after WPF has arranged the new transform.
                window.UpdateLayout();
                render.Invoke(first, new object?[] { null, EventArgs.Empty });
                render.Invoke(second, new object?[] { null, EventArgs.Empty });
                window.UpdateLayout();
            }

            var location = new Point(170.25, 82.75);
            tracker.RecordPen(11, location, false, Environment.TickCount64);
            Frame();
            TestAssert.True(cursor.IsVisible && !next.IsVisible && canvas.UseCustomCursor);
            var hover = ((MatrixTransform)cursor.RenderTransform).Matrix.M11;
            tracker.RecordPen(11, location, true, Environment.TickCount64);
            Frame();
            TestAssert.True(((MatrixTransform)cursor.RenderTransform).Matrix.M11 < hover);

            first.RenderTransform = new MatrixTransform(1.5, 0, 0, 1.5, -50, -20);
            first.TipHighlightMode = TipHighlightMode.Tip;
            first.TipHighlightExternalScale = 8;
            Frame();
            var center = cursor.TranslatePoint(new Point(10, 10), host);
            TestAssert.True((center - location).Length < 0.01, "Pan and zoom must not move a stationary tip.");
            TestAssert.True(((MatrixTransform)cursor.RenderTransform).Matrix.M11 * 20 <= 12);
            first.RenderTransform = Transform.Identity;
            tracker.RecordPen(11, new Point(100, 190), true, Environment.TickCount64);
            Frame();
            TestAssert.True(!cursor.IsVisible && !next.IsVisible && !canvas.UseCustomCursor,
                $"Page gap: first={cursor.IsVisible}, next={next.IsVisible}, custom={canvas.UseCustomCursor}, " +
                $"height={canvas.ActualHeight}, local={host.TranslatePoint(new Point(100, 190), canvas)}.");
            tracker.RecordPen(11, new Point(100, 260), true, Environment.TickCount64);
            Frame();
            TestAssert.True(!cursor.IsVisible && next.IsVisible, "Only one page can own the tip.");
            tracker.Leave(11);
            Frame();
            TestAssert.True(!next.IsVisible && !cursor.IsVisible);
            TestAssert.Equal(0, first.Strokes!.Count);
            TestAssert.Equal(0, second.Strokes!.Count);
        }
        finally
        {
            window.Close();
        }
    }
}
