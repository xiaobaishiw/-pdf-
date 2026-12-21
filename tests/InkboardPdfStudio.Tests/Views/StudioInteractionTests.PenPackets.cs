using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;
using System.Windows.Media;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Deliberately opt-in, pinned to the .NET 10 WPF test runtime. There is no
    // public RawStylusInput constructor. Use real instances only within this
    // process, without creating a system device or sending desktop events.
    private static async Task ExercisePenPackets(PenInkCanvas canvas)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var source = PresentationSource.FromVisual(canvas)!;
        var plugins = typeof(UIElement).GetProperty("StylusPlugIns", flags)!.GetValue(canvas)!;
        var renderer = (DynamicRenderer)typeof(InkCanvas).GetProperty("DynamicRenderer", flags)!.GetValue(canvas)!;
        TestAssert.True(renderer.Enabled && renderer.IsActiveForInput);
        TestAssert.Equal(RemotePenMode.Enabled ? "RemoteRenderer" : "DynamicRenderer", renderer.GetType().Name);
        var constructor = typeof(RawStylusInput).GetConstructors(flags).Single();
        var reportType = constructor.GetParameters()[0].ParameterType;
        var makeReport = reportType.GetConstructors(flags).Single(ctor =>
            ctor.GetParameters().Any(p => p.ParameterType == typeof(Func<StylusPointDescription>)));
        var parameters = makeReport.GetParameters();
        var mode = Enum.GetValues(parameters[0].ParameterType).GetValue(0)!;
        var description = new StylusPointDescription();
        var currentPlugin = typeof(RawStylusInput).GetProperty("CurrentNotifyPlugIn", flags)!;
        var dataList = typeof(RawStylusInput).GetProperty("CustomDataList", flags)!;
        const int stylus = 37, tablet = 17;
        int tick = Environment.TickCount;
        RawStylusInput Packet(string action, int[] data)
        {
            tick = unchecked(tick+4);
            var report = makeReport.Invoke([mode,tick,source,Enum.Parse(parameters[3].ParameterType,action),
                new Func<StylusPointDescription>(() => description),tablet,stylus,data]);
            var raw = (RawStylusInput)constructor.Invoke([report,Transform.Identity,plugins]);
            currentPlugin.SetValue(raw,renderer);
            return raw;
        }
        void Confirm(string action, RawStylusInput raw)
        {
            foreach (var item in (IEnumerable)dataList.GetValue(raw)!)
            {
                var data = item.GetType().GetProperty("Data",flags)!.GetValue(item);
                renderer.GetType().GetMethod("OnStylus"+action+"Processed",flags)!.Invoke(renderer,[data,true]);
            }
        }

        var down = Packet("Down",[50,75,180]);
        renderer.GetType().GetMethod("OnStylusDown",flags)!.Invoke(renderer,[down]);
        Confirm("Down",down);
        canvas.BeginPen(stylus,tablet,down.GetStylusPoints()[0].PressureFactor);
        var move = renderer.GetType().GetMethod("OnStylusMove",flags)!
            .CreateDelegate<Action<RawStylusInput>>(renderer);
        var records = new List<RawStylusInput>();
        var timings = new List<double>();
        for (int i=0; i<96; i++)
        {
            int x = 52+i*2;
            var raw = Packet("Move",[x,75+i%30,(i < 48 ? 180 : 780) + (i%2)*28]);
            records.Add(raw);
        }
        int uiThread = Environment.CurrentManagedThreadId;
        void Render()
        {
            foreach (var raw in records)
            {
                var before = raw.GetStylusPoints();
                var start = Stopwatch.GetTimestamp();
                move(raw);
                timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                TestAssert.True(before.SequenceEqual(raw.GetStylusPoints()),"Live rendering changed the native packet.");
            }
        }
        if (RemotePenMode.PointerTrial) Render();
        else await Task.Run(() =>
        {
            TestAssert.True(Environment.CurrentManagedThreadId != uiThread);
            Render();
        });
        foreach (var raw in records) Confirm("Move",raw);
        await Settle();
        var report = PenSessionTrace.Current!.Report();
        Console.WriteLine("In-process synthetic WPF renderer, 96 moves in a burst, no external input.");
        Console.WriteLine($"Move callback including raw copy, filtering and dynamic renderer: {PenSessionTrace.Stats(timings)}");
        foreach (var line in report.Split('\n').Where(s => s.StartsWith("动态预览") || s.StartsWith("笔预览") || s.StartsWith("笔线程移动")))
            Console.WriteLine(line);
        if (RemotePenMode.Enabled)
        {
            TestAssert.True(report.Contains("动态预览回调耗时  96 次"));
            TestAssert.True(report.Contains("笔预览绘制指令  96 次"), "Missing OnDraw commands.");
            if (!RemotePenMode.PointerTrial)
                TestAssert.True(report.Contains("笔线程移动 96 组 / 96 点，目标已确认 96"));
        }
        var up = Packet("Up",[245,80,0]);
        renderer.GetType().GetMethod("OnStylusUp",flags)!.Invoke(renderer,[up]);
        Confirm("Up",up);
        canvas.EndPen();
        await Settle();
        TestAssert.Equal(0,canvas.Strokes.Count);
        Console.WriteLine("PASS DynamicRenderer, unmodified raw packets, no permanent preview stroke.");
    }
}
