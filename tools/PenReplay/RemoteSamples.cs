using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;

namespace PenReplay;

internal static partial class Program
{
    // Feed the same editable points to both opt-in builds, including contact
    // recognition. Only time the real WPF add + collection path, not disk I/O,
    // PDF decoding, generation of input, display, or frame scheduling.
    private static async Task ReplayRemoteSamples(string file)
    {
        var state = new PdfHandwritingPersistenceService().LoadEditableState(file);
        var strokes = state.Pages.SelectMany(page => page.Strokes)
            .Where(line => line.Tool == EditorToolKind.Pen && line.Points.Count > 0)
            .Select(line => new Stroke(new StylusPointCollection(line.Points.Select(p =>
                new StylusPoint(p.X, p.Y, (float)p.Pressure))),
                new DrawingAttributes { Width = line.Thickness, Height = line.Thickness,
                    FitToCurve = line.SmoothLines, Color = line.Color })).ToArray();
        if (strokes.Length == 0) throw new ArgumentException("No editable pen strokes.");
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var method = Canvas.GetType().GetMethod("BeginPen",flags)
            ?? throw new InvalidOperationException("Both inputs must be remote-pen builds.");
        var end = Canvas.GetType().GetMethod("EndPen",flags)!.CreateDelegate<Action>(Canvas);
        Action<int,int,float,Point?> begin;
        if (method.GetParameters().Length == 3)
        {
            var original = method.CreateDelegate<Action<int,int,float>>(Canvas);
            begin = (stylus,tablet,pressure,_) => original(stylus,tablet,pressure);
        }
        else begin = method.CreateDelegate<Action<int,int,float,Point?>>(Canvas);

        var timings = new List<double>();
        int changed = 0;
        for (int round=0; round<12; round++)
        {
            Layer.Strokes = new StrokeCollection();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            foreach (var source in strokes)
            {
                var sample = source.Clone();
                var first = sample.StylusPoints[0];
                begin(37,17,first.PressureFactor,new Point(first.X,first.Y));
                end();
                long start = Stopwatch.GetTimestamp();
                Collect(sample);
                double elapsed = Elapsed(start);
                if (round >= 4) timings.Add(elapsed);
                if (round == 0 && source.StylusPoints.Where((p,i) =>
                    p.X != sample.StylusPoints[i].X || p.Y != sample.StylusPoints[i].Y).Any()) changed++;
            }
            if (Canvas.Strokes.Count != strokes.Length) throw new InvalidOperationException("Lost a stroke.");
            Flush();
        }
        Console.WriteLine($"Sample strokes={strokes.Length} points={strokes.Sum(s=>s.StylusPoints.Count)} geometryChanged={changed}");
        Summarize("sample-ink-commit", timings);
    }
}
