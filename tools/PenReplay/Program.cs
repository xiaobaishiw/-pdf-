using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace PenReplay;

// This benchmark deliberately calls the production WPF handlers, including history and
// the actual InkCanvas. It does not inject desktop input or model the network / display.
internal static partial class Program
{
    private const int Rate = 240;
    private const int Warmup = 8;
    private static readonly bool QueueOnly = Environment.GetCommandLineArgs().Contains("--queue-only");
    private static readonly bool Inspect = Environment.GetCommandLineArgs().Contains("--inspect-queue");
    private static readonly List<(string Test, int Index, double Value)> Results = new();
    private static HandwritingLayer Layer = null!;
    private static InkCanvas Canvas = null!;
    private static Action Flush = null!;
    private static readonly DrawingAttributes Pen = new() { Width = 1, Height = 1, FitToCurve = false, IgnorePressure = false };

    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var temp = Directory.CreateTempSubdirectory("inkboard-pen-bench-").FullName;
        Environment.SetEnvironmentVariable("INKBOARD_TOOL_SETTINGS_PATH", Path.Combine(temp,"tools.json"));
        AppContext.SetData("Inkboard.ThemePreferencesPath", Path.Combine(temp,"theme.json"));
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var dictionary in new[] { "LightColorTokens", "ControlStyles", "EditorChrome" })
            application.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/InkboardPdfStudio;component/Themes/{dictionary}.xaml", UriKind.Relative)
            });
        application.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
        application.Resources["RibbonTabSelectionConverter"] = new InkboardPdfStudio.Converters.RibbonTabSelectionConverter();
        application.Resources["EditorToolIconConverter"] = new InkboardPdfStudio.Converters.EditorToolIconConverter();
        application.Resources["StringToVisibilityConverter"] = new InkboardPdfStudio.Converters.StringToVisibilityConverter();
        int result = 0;
        application.Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                var source = typeof(HandwritingLayer).Assembly;
                Console.WriteLine($"Inkboard={source.Location} runtime={Environment.Version} tickHz={Stopwatch.Frequency}");
                Layer = new HandwritingLayer
                {
                    Width = 940, Height = 680, SelectedTool = EditorToolKind.Pen,
                    Strokes = new StrokeCollection(), CurrentDrawingAttributes = Pen.Clone(),
                    IsPenTipHighlightEnabled = true,
                    TipHighlightMode = TipHighlightMode.Tip, TipHighlightMinimumSize = 10
                };
                Canvas = (InkCanvas)Layer.FindName("InkSurface");
                Flush = typeof(HandwritingLayer).GetMethod("FlushPendingHistorySnapshotCore",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(Layer);
                var window = new Window
                {
                    Width = 960, Height = 700, Left = -18000, Top = -18000,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Content = Layer
                };
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (!Layer.IsVisible || !ReferenceEquals(Canvas.Strokes, Layer.Strokes))
                    throw new InvalidOperationException("No live ink layer.");
                Console.WriteLine($"Mode={(args.Contains("--remote-pen") ? "remote" : "standard")} canvas={Canvas.GetType().Name} tip={Layer.TipHighlightMode}");
                int cadence = Array.IndexOf(args, "--cadence-ms");
                int samples = Array.IndexOf(args, "--ink-samples");
                if (samples >= 0) await ReplayRemoteSamples(args[samples + 1]);
                else if (cadence >= 0) await ReplayCadence(args[cadence + 1]);
                else await Bench();
                if (args.Length > 0)
                    File.WriteAllLines(args[0], new[]{"name,index,ms"}.Concat(Results.Select(v =>
                        FormattableString.Invariant($"{v.Test},{v.Index},{v.Value:F6}"))));
                window.Close();
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); result = 1; }
            finally { application.Shutdown(result); }
        }));
        application.Run();
        return result;
    }

    private static Stroke Line(int seed, int count)
    {
        var points = new StylusPointCollection(count);
        for (var i = 0; i < count; i++)
        {
            // Deterministic slow ramp, steps, corners and alternating single-sample noise.
            double phase = i / (double)(count - 1);
            float pressure = (float)(0.06 + Math.Round(13 * phase) / 16 + (i % 2 == 0 ? .012 : -.012));
            points.Add(new StylusPoint(10 + (seed % 12) * 70 + 59 * phase,
                18 + (seed % 53) * 12 + 4 * Math.Abs(2 * (i % 24) / 12.0 - 2), pressure));
        }
        return new Stroke(points, Pen.Clone());
    }

    private static void Collect(Stroke stroke)
    {
        var points = stroke.StylusPoints;
        var count = points.Count;
        var first = points[0];
        var last = points[^1];
        Canvas.Strokes.Add(stroke);
        Canvas.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(stroke));
        if (count != stroke.StylusPoints.Count || first != stroke.StylusPoints[0] ||
            last != stroke.StylusPoints[^1]) throw new InvalidDataException("Endpoints or samples changed");
    }

    private static double Elapsed(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    private static void Summarize(string test, IEnumerable<double> values)
    {
        var a = values.ToArray();
        if (a.Length == 0) { Console.WriteLine($"{test} n=0"); return; }
        for (int i=0; i<a.Length; i++) Results.Add((test, i, a[i]));
        Array.Sort(a);
        double P(double p) => a[(int)Math.Ceiling(p*a.Length)-1];
        Console.WriteLine($"{test,-32} n={a.Length,4} p50={P(.50),9:F4} p95={P(.95),9:F4} p99={P(.99),9:F4} max={a[^1],9:F4} ms");
    }

    private static void Measure(string name, int count, Action<int> work)
    {
        var timings = new double[count];
        for (var i = 0; i < count+Warmup; i++)
        {
            var start = Stopwatch.GetTimestamp();
            work(i);
            if (i >= Warmup) timings[i-Warmup] = Elapsed(start);
        }
        Summarize(name,timings);
    }

    private static async Task Bench()
    {
        // Replay the release that the old debug log identifies as Tip Switch / pen.none.
        var editor = new EditorLayout();
        var logRelease = typeof(EditorLayout).GetMethod("RecordPenButtonDispatch",
            BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<
                Func<string, string?, string?, PenButtonPhase, PenButtonDispatchResult, PenButtonDispatchResult>>(editor);
        var result = new PenButtonDispatchResult(PenButtonAction.None, PenButtonDispatchStatus.IgnoredRelease,
            "No release action") { ActionId = PenButtonActionIds.None };
        Measure("tip-release-record", 512, _ => logRelease("stylus:tip", "Tip Switch","replay",PenButtonPhase.Up, result));

        var lines = Enumerable.Range(0, 400+Warmup).Select(i => Line(i,96)).ToArray();
        Measure("add-and-collect-96",400, i => Collect(lines[i]));
        Flush();
        if (!Layer.CanUndo) throw new InvalidOperationException("History not attached");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        foreach (var size in new[]{100, 1500})
        {
            var page = new StrokeCollection(Enumerable.Range(0, size).Select(i => Line(i,96)));
            Layer.Strokes = page;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var elapsed = new List<double>();
            for (int i = 0; i < Warmup+40; i++)
            {
                Collect(Line(size+i,96));
                var start = Stopwatch.GetTimestamp();
                Flush();
                if (i >= Warmup) elapsed.Add(Elapsed(start));
            }
            Summarize($"idle-snapshot-{size}x96+1", elapsed);
            var last = page[^1].StylusPoints;
            Layer.Undo();
            if (page.Count != size+Warmup+39) throw new InvalidOperationException("Undo count");
            Layer.Redo();
            if (page.Count != size+Warmup+40 || page[^1].StylusPoints.Count != last.Count ||
                Math.Abs(page[^1].StylusPoints[^1].PressureFactor-last[^1].PressureFactor) > .002)
                throw new InvalidOperationException("Redo/pressure");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        await Task.Delay(500);
        await QueueProbe(false);
        await QueueProbe(true);
        // Control: same page with a moving pointer and no collection changes.
        await QueueProbe(true, "tracking-only");
        // Production timer: a 500 ms gap between stroke commits, with pointer
        // movement still arriving. No explicit Flush or capture in this case.
        await QueueProbe(true, "idle-timer");
        Layer.Strokes = new StrokeCollection(Enumerable.Range(0,12).Select(i => Line(i,96)));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await QueueProbe(true, "small-timer");

        // Erasing near the beginning shifts every following index. Just picking
        // up an eraser without hitting a stroke should not create an undo record.
        var large = new StrokeCollection(Enumerable.Range(0, 1500).Select(i => Line(i,96)));
        Layer.Strokes = large;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Measure("no-hit-batch-1500", 20, i =>
        {
            Layer.BeginEditGesture();
            Layer.EndEditGesture();
        });
        Measure("erase-early-1500", 20, i =>
        {
            Layer.BeginEditGesture();
            large.RemoveAt(10 + i);
            Layer.EndEditGesture();
        });
        Layer.Undo();
        if (large.Count != 1500-Warmup-19) throw new InvalidOperationException("Eraser undo count");
        Layer.Redo();
        if (large.Count != 1500-Warmup-20) throw new InvalidOperationException("Eraser redo count");
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    // Optional real release spacing only. This fixture contains no device or
    // document IDs, positions, pressure values, or wall-clock timestamps.
    private static async Task ReplayCadence(string path)
    {
        var ends = File.ReadLines(path).Take(513).Select(line => int.Parse(line, CultureInfo.InvariantCulture)).ToArray();
        if (ends.Length is < 2 or > 512 || ends[0] < 0 || ends[^1] > 120_000 ||
            !ends.SequenceEqual(ends.Order())) throw new InvalidDataException("Expected increasing relative milliseconds.");
        // Ignore time before/after the active passage. Put each release on the
        // first producer tick at or after it. Allow multiple releases on one tick.
        var slots = ends.Select(ms => (int)Math.Ceiling((ms - ends[0] + 250) * Rate / 1000d)).ToArray();
        Console.WriteLine($"Release spacing: {slots.Length} entries over {ends[^1] - ends[0]} ms, " +
            $"{ends.Zip(ends.Skip(1)).Count(pair => pair.Second - pair.First >= 400)} gaps >= 400 ms.");
        for (int i = 0; i < Warmup; i++) Collect(Line(i,96));
        Flush();
        var page = new StrokeCollection(Enumerable.Range(0,1500).Select(i => Line(i,96)));
        var bind = Stopwatch.GetTimestamp();
        Layer.Strokes = page;
        Summarize("cadence-bind-page", new[] { Elapsed(bind) });
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        // Sample this process's UI thread, excluding the paced producer thread.
        // OS thread CPU time is coarse. Do not treat it as a per-frame timer.
        using var process = Process.GetCurrentProcess();
        var id = GetCurrentThreadId();
        using var ui = process.Threads.Cast<ProcessThread>().Single(thread => thread.Id == id);
        var cpu = ui.TotalProcessorTime;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        await QueueProbe(true, "cadence", slots);
        if (GetCurrentThreadId() != id) throw new InvalidOperationException("Left the WPF dispatcher.");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Console.WriteLine($"UI resources: CPU {(ui.TotalProcessorTime - cpu).TotalMilliseconds:F2} ms, " +
            $"managed allocation {allocated/1048576d:F2} MiB.");
    }

    // Real WPF dispatcher and rendering callbacks, paced by a synthetic 240 Hz producer.
    // Inject a completed 96-point stroke and a pending-history flush every 400 ms to
    // stress the boundary where the next line starts as a previous idle snapshot fires.
    // Rendering is a scheduling marker, never a claim about presented pixels.
    private static async Task QueueProbe(bool trackTip, string? scenario = null, int[]? releases = null)
    {
        int count = releases is null ? Rate * 5 : releases[^1] + Rate * 3 / 4 + 1;
        int committed = 0;
        if (Inspect && Environment.GetCommandLineArgs().Contains("--separate"))
        {
            await Task.Delay(220);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        var mode = scenario ?? (trackTip ? "tip" : "no-tip");
        bool passive = Inspect && Environment.GetCommandLineArgs().Contains("--passive-tip");
        void PassiveFrame(object? sender, EventArgs args) { }
        if (passive && trackTip) CompositionTarget.Rendering += PassiveFrame;
        var timer = scenario is "idle-timer" or "small-timer";
        var initial = Canvas.Strokes.Count;
        int timerFired = 0;
        var pendingState = typeof(HandwritingLayer).GetField("_pendingHistorySnapshotState",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var tracker = (PenTipTracker)typeof(HandwritingLayer).GetField("_tipTracker", flags)!.GetValue(Layer)!;
        var requestFrame = typeof(HandwritingLayer).GetMethod("StartTipHighlightWatchdog", flags)!.CreateDelegate<Action>(Layer);
        var dispatcher = Dispatcher.CurrentDispatcher;
        // Optional attribution run only. Leave dispatcher hooks off in comparisons.
        var operations = new Dictionary<DispatcherOperation, (long Start, TimeSpan Pause)>();
        var notes = new List<string>();
        long origin = Stopwatch.GetTimestamp();
        var gcStart = GC.GetTotalPauseDuration();
        void Started(object? sender, DispatcherHookEventArgs e)
            => operations[e.Operation] = (Stopwatch.GetTimestamp(), GC.GetTotalPauseDuration());
        void Completed(object? sender, DispatcherHookEventArgs e)
        {
            if (!operations.Remove(e.Operation, out var op)) return;
            double elapsed = Elapsed(op.Start);
            if (elapsed < 5 && (Elapsed(origin) > 80 || notes.Count >= 24)) return;
            double pause = (GC.GetTotalPauseDuration()-op.Pause).TotalMilliseconds;
            notes.Add($"   at {Elapsed(origin):F1} ms {e.Operation.Priority} {elapsed:F2} ms, GC {pause:F2} ms");
        }
        if (Inspect)
        {
            dispatcher.Hooks.OperationStarted += Started;
            dispatcher.Hooks.OperationCompleted += Completed;
        }
        var queue = new List<double>();
        var render = new List<double>();
        var intervals = new List<double>();
        var arrivals = new List<double>();
        var frames = new List<double>();
        var pending = new List<long>();
        long lastInput = 0, lastFrame = 0, lastArrival = 0;
        TimeSpan? lastRenderingTime = null;
        bool subscribed = false;
        void Frame(object? sender, EventArgs args)
        {
            if (args is RenderingEventArgs rendering)
            {
                if (lastRenderingTime == rendering.RenderingTime) return;
                lastRenderingTime = rendering.RenderingTime;
            }
            CompositionTarget.Rendering -= Frame;
            subscribed = false;
            var now = Stopwatch.GetTimestamp();
            if (lastFrame > 0) frames.Add(Stopwatch.GetElapsedTime(lastFrame,now).TotalMilliseconds);
            lastFrame = now;
            foreach (var tick in pending) render.Add(Stopwatch.GetElapsedTime(tick,now).TotalMilliseconds);
            pending.Clear();
        }
        try
        {
            await Task.Factory.StartNew(() =>
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i<count; i++)
                {
                    var due = start + i * Stopwatch.Frequency / Rate;
                    while (Stopwatch.GetTimestamp() < due)
                    {
                        // Windows sleep granularity can exceed a 4.17 ms sample. Don't
                        // change the system timer period for this short synthetic run.
                        Thread.SpinWait(128);
                    }
                    var sent = Stopwatch.GetTimestamp();
                    int sample = i;
                    dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    {
                        var arrived = Stopwatch.GetTimestamp();
                        queue.Add(Stopwatch.GetElapsedTime(sent, arrived).TotalMilliseconds);
                        if (lastArrival > 0) arrivals.Add(Stopwatch.GetElapsedTime(lastArrival,arrived).TotalMilliseconds);
                        lastArrival = arrived;
                        if (Inspect && queue[^1] > 8.33 && (sample == 0 || queue[^2] <= 8.33))
                            notes.Add($"   at {Elapsed(origin):F1} ms input {sample}, queued {queue[^1]:F2} ms, cumulative GC {(GC.GetTotalPauseDuration()-gcStart).TotalMilliseconds:F2} ms");
                        if (lastInput > 0) intervals.Add(Stopwatch.GetElapsedTime(lastInput,sent).TotalMilliseconds);
                        lastInput = sent;
                        if (!QueueOnly) pending.Add(sent);
                        if (trackTip)
                        {
                            tracker.RecordPen(7, new Point(40 + sample%470, 120 + 10*Math.Sin(sample*0.05)),
                                !timer && releases is null, Environment.TickCount64);
                            if (!passive) requestFrame();
                        }
                        if (!QueueOnly && !subscribed)
                        {
                            subscribed = true;
                            CompositionTarget.Rendering += Frame;
                        }
                        if (scenario is null && sample%96 == 0) { Collect(Line(sample/96,96)); Flush(); }
                        while (releases is not null && committed < releases.Length && sample == releases[committed])
                        {
                            if (committed > 0 && pendingState.GetValue(Layer) is null) timerFired++;
                            Collect(Line(200 + committed++,96));
                        }
                        if (timer && sample%120 == 0)
                        {
                            if (sample > 0 && pendingState.GetValue(Layer) is null) timerFired++;
                            Collect(Line(200+sample/120,96));
                        }
                    }));
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
        }
        finally
        {
            CompositionTarget.Rendering -= Frame;
            tracker.Leave(7);
            if (passive && trackTip) CompositionTarget.Rendering -= PassiveFrame;
            if (Inspect)
            {
                dispatcher.Hooks.OperationStarted -= Started;
                dispatcher.Hooks.OperationCompleted -= Completed;
                Console.WriteLine($"Trace {mode}, total GC pause {(GC.GetTotalPauseDuration()-gcStart).TotalMilliseconds:F2} ms");
                foreach (var note in notes.Take(32)) Console.WriteLine(note);
            }
        }
        if (queue.Count != count) throw new InvalidOperationException($"Only {queue.Count}/{count} queued events");
        if (timer)
        {
            if (pendingState.GetValue(Layer) is null) timerFired++;
            Console.WriteLine($"Timer {mode}: fired in {timerFired} of 10 gaps; strokes {initial} -> {Canvas.Strokes.Count}");
            if (Canvas.Strokes.Count != initial+10) throw new InvalidOperationException("Missing timed stroke.");
        }
        if (releases is not null)
        {
            if (pendingState.GetValue(Layer) is null) timerFired++;
            Console.WriteLine($"Timer cadence: {timerFired} completed batches, {committed} commits, " +
                $"strokes {initial} -> {Canvas.Strokes.Count}");
            if (committed != releases.Length || Canvas.Strokes.Count != initial + releases.Length)
                throw new InvalidOperationException("Missing release.");
            Summarize("cadence-at-release-queue", releases.Select(slot => queue[slot]));
        }
        Summarize(mode+"-producer-interval",intervals);
        Summarize(mode+"-post-to-input-queue",queue);
        Summarize(mode+"-input-interval",arrivals);
        if (!QueueOnly)
        {
            Summarize(mode+"-render-callback-interval",frames);
            Summarize(mode+"-post-to-next-render-callback",render);
        }
        Console.WriteLine($"UI {mode} samples={queue.Count}/{count}, render marker pending={pending.Count}, >8.33ms queue={queue.Count(ms=>ms>1000d/120)}");
    }
}
