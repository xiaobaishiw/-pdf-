using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Deliver keyboard messages only to our test window's dispatcher. Never change the
    // desktop input stream or the user's shortcuts, documents or tool preferences.
    private static async Task ExercisePenBurst(MainWindow host, EditorLayout layout, EditorViewModel vm)
    {
        TestAssert.True(RemotePenMode.VoidLinkKeys);
        vm.PenSettings.ResetToDefaults();
        vm.CloseSettings();
        vm.SelectTool(EditorToolKind.Highlighter);
        var bar = layout.WorkspaceToolbar;
        var popup = (Popup)bar.FindName("SettingsPopup");
        var root = new WindowInteropHelper(host).Handle;
        var windowFilter = Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_WINDOW") == "1";
        if (windowFilter && !host.IsActive) host.Activate();
        await Settle();
        if (windowFilter) TestAssert.True(host.IsActive, "Offscreen window was not foreground.");
        Console.WriteLine(windowFilter ? "Entry: active MainWindow thread filter" : "Entry: editor function key handler");
        var sidebar = vm.IsThumbnailSidebarVisible;
        layout.RememberPenPosition(new Point(280,170));
        using var trace = PenSessionTrace.Start();
        bool Dispatch(int vk, int message, long flags)
        {
            if (!windowFilter)
                return layout.ProcessPenFunctionKey(message, vk, flags, ModifierKeys.None, Environment.TickCount);
            nint dest = root;
            if (popup.IsOpen && PresentationSource.FromVisual(popup.Child) is HwndSource source)
                dest = source.Handle;
            var msg = new MSG
            {
                hwnd = dest, message = message, wParam = vk, lParam = (nint)flags,
                time = Environment.TickCount
            };
            return ComponentDispatcher.RaiseThreadMessage(ref msg);
        }
        List<double> tap = [], squeeze = [];
        int accepted = 0, shown = 0;
        void Press(int vk)
        {
            if (windowFilter) TestAssert.True(host.IsActive, $"Window lost focus before key #{accepted + 1}.");
            bool sys = vk == 0x79;
            long start = Stopwatch.GetTimestamp();
            var handled = Dispatch(vk,sys ? 0x104 : 0x100,1);
            (sys ? squeeze : tap).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if (handled) accepted++;
            // A repeated keydown from the same physical hold must never flip the tool twice.
            Dispatch(vk,sys ? 0x104 : 0x100, (1L << 30) | 1);
            bool upHandled = Dispatch(vk,sys ? 0x105 : 0x101, (3L << 30) | 1);
            if (windowFilter) TestAssert.Equal(handled,upHandled,
                $"Only a matching release is owned. vk={vk:X2}, accepted={accepted}, focused={host.IsActive}.");
        }
        Press(0x79);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        TestAssert.True(vm.IsTipToolSettings && popup.IsOpen);
        var content = Find<ToolSettingsPopover>(popup.Child!).Single();
        var all = (Border)content.FindName("AllSettingsPanel");
        var quick = (Border)content.FindName("TipPanel");
        var close = Find<Button>(quick).Single(b => b.Command == vm.CloseSettingsCommand);
        int flashes = 0;
        all.IsVisibleChanged += (_,_) => { if (all.IsVisible && !vm.IsSettingsOpen) flashes++; };
        close.Command.Execute(null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Console.WriteLine($"close animation={popup.PopupAnimation}, flashes={flashes}, visibleAfterClose={all.IsVisible}");
        int toolChanges = 0;
        for (int i = 0; i < 12; i++)
        {
            Press(0x78);
            if (vm.SelectedTool == (i % 2 == 0 ? EditorToolKind.Eraser : EditorToolKind.Highlighter))
                toolChanges++;
            await Task.Delay(25);
        }
        for (int i = 0; i < 12; i++)
        {
            Press(0x79);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            bool expectOpen = (i % 2 == 0);
            if (vm.IsSettingsOpen == expectOpen && popup.IsOpen == expectOpen && quick.IsVisible == expectOpen)
                shown++;
            await Task.Delay(25);
        }
        Console.WriteLine($"handled={accepted}/25 F9 transitions={toolChanges}/12 F10 transitions={shown}/12 flashes={flashes}");
        Console.WriteLine($"F9 handler {PenSessionTrace.Stats(tap)}; F10 handler {PenSessionTrace.Stats(squeeze)}");
        vm.CloseSettings();
        await Settle();
        Console.WriteLine(string.Join(Environment.NewLine,trace.Report().Split(Environment.NewLine).Take(6)));
        TestAssert.Equal(sidebar,vm.IsThumbnailSidebarVisible);
        TestAssert.Equal(25,accepted);
        TestAssert.Equal(12,toolChanges);
        TestAssert.Equal(12,shown);
        TestAssert.Equal(0,flashes);
        TestAssert.Equal(PopupAnimation.None,popup.PopupAnimation);
        TestAssert.True(trace.Report().Contains("双击动作 12 次 · 轻捏动作 13 次"));
        TestAssert.True(!Dispatch(0x79,0x105,3L << 30),"Unpaired F10 up must stay with the host.");
        for (int i = 0; i < 5; i++)
        {
            Press(0x79);
            TestAssert.True(vm.IsSettingsOpen && vm.IsTipToolSettings);
            Press(0x78);
            TestAssert.True(!vm.IsSettingsOpen && vm.SelectedTool == EditorToolKind.Eraser);
            Press(0x79);
            TestAssert.True(vm.IsSettingsOpen && vm.IsTipToolSettings);
            Press(0x78);
            TestAssert.True(!vm.IsSettingsOpen && vm.SelectedTool == EditorToolKind.Highlighter);
        }
        TestAssert.Equal(45,accepted);
        TestAssert.Equal(0,flashes);
        TestAssert.True(trace.Report().Contains("双击动作 22 次 · 轻捏动作 23 次"));
        Console.WriteLine("PASS 20 alternating F10/F9 edges without sleeps, no extra actions or full popup.");
        Console.WriteLine("PASS F9/F10 burst with auto-repeat, tool state, compact settings transitions and close.");
        try { await ExerciseSelectedEraser(layout, vm, Press); }
        finally
        {
            // PenTrial.Open created a private scratch PDF. Do not prompt on exit.
            if (vm.HasUnsavedChanges) await vm.SaveDocumentAsync();
        }
        var stored = new ToolSettingsStore().Load();
        TestAssert.Equal(vm.SelectedTool.ToString(), stored!.SelectedTool);
        Console.WriteLine("PASS final saved tool after rapid changes.");
    }

    private static async Task ExerciseSelectedEraser(EditorLayout layout, EditorViewModel vm, Action<int> press)
    {
        var layer = Find<HandwritingLayer>(layout).First(l => l.IsVisible);
        var ink = (PenInkCanvas)layer.FindName("InkSurface");
        var original = layer.DisplayScale;
        using var trace = PenSessionTrace.Start();
        Stroke Line(double x, double y) => new(new StylusPointCollection
        {
            new StylusPoint(x,y-8), new StylusPoint(x,y+8)
        }, new DrawingAttributes { Width=1, Height=1 });
        int contacts = 0, legacyMisses = 0;
        foreach (bool keyboard in new[] { true, false })
        {
            vm.SelectTool(EditorToolKind.Highlighter);
            if (keyboard) press(0x78);
            else vm.SelectTool(EditorToolKind.Eraser);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.Equal(EditorToolKind.Eraser, layer.SelectedTool);
            foreach (var zoom in new[] { .65, 1.0, 2.5 })
            {
                layer.SetCurrentValue(HandwritingLayer.DisplayScaleProperty,zoom);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var page = ink.Strokes;
                page.Clear();
                page.Add(Line(150,40));
                page.Add(Line(150,80));
                page.Add(Line(150,120));
                page.Add(Line(150,160));
                page.Add(Line(150,200));
                page.Add(Line(210,200));
                page.Add(Line(180,200)); // keep this line between separate contacts
                page.Add(Line(150,240));
                void Begin(double x, double y)
                {
                    // Same unscaled coordinates that GetPosition(InkSurface) produces.
                    var local = layer.TranslatePoint(new Point(x*zoom, y*zoom), ink);
                    TestAssert.True((local-new Point(x,y)).Length < .01, $"bad transform at {zoom}: {local}");
                    TestAssert.True(layer.BeginTipErase(local, null), $"stuck on contact {contacts + 1}");
                    contacts++;
                }
                void End()
                {
                    layer.EndTipErase();
                    TestAssert.True(!layer.IsAnyEraserGestureActive);
                    TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
                }
                // The former path divided this already-local point by zoom a second time.
                var old = layer.TranslatePoint(new Point(150*zoom,40*zoom),ink);
                if (page.HitTest(new Point(old.X/zoom,old.Y/zoom),layer.EraserHitDiameter).Count == 0)
                    legacyMisses++;
                Begin(150,40); End();
                TestAssert.Equal(7,page.Count);
                Begin(150,80); End();
                TestAssert.Equal(6,page.Count);
                layer.Undo(); TestAssert.Equal(7,page.Count);
                layer.Redo(); TestAssert.Equal(6,page.Count);
                Begin(92,120);
                layer.ContinueTipErase(new StylusPointCollection { new StylusPoint(217,120) });
                End();
                TestAssert.Equal(5,page.Count);
                Begin(95,160);
                layer.ContinueTipErase(new StylusPointCollection
                {
                    new StylusPoint(210,160), new StylusPoint(95,160)
                });
                End();
                TestAssert.Equal(4,page.Count);
                Begin(150,200); // deliberately omit up
                Begin(210,200); End();
                TestAssert.Equal(2,page.Count);
                TestAssert.Equal(1,page.HitTest(new Point(180,200),2).Count);
                Begin(150,240);
                layer.EndTipErase("失去捕获");
                TestAssert.True(!layer.IsAnyEraserGestureActive);
                TestAssert.Equal(1,page.Count);
                // The right-button workspace still supplies display coordinates.
                layer.BeginEraserGesture();
                TestAssert.True(layer.EraseStrokesAtPoint(new Point(180*zoom,200*zoom)));
                layer.EndEraserGesture();
                TestAssert.True(!layer.IsAnyEraserGestureActive);
                TestAssert.Equal(0,page.Count);
            }
            if (keyboard) press(0x78);
            else vm.SelectTool(EditorToolKind.Highlighter);
            TestAssert.Equal(EditorToolKind.Highlighter,vm.SelectedTool);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.Equal(InkCanvasEditingMode.Ink,ink.EditingMode);
        }
        layer.SetCurrentValue(HandwritingLayer.DisplayScaleProperty,original);
        TestAssert.Equal(42,contacts);
        var line = trace.Report().Split(Environment.NewLine).Single(s => s.StartsWith("笔尖橡皮"));
        Console.WriteLine(line);
        TestAssert.True(line.Contains("落笔 42，结束 42，命中 42 笔，移除 42 条"));
        Console.WriteLine($"PASS {contacts} contacts at 65/100/250%, direct and F9, missing-up recovery, coalesced sweeps, undo/redo, right erase. Previous double scaling misses {legacyMisses}/6.");
        vm.SelectTool(EditorToolKind.Eraser);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        ExerciseRoutedPenRelease(layer,ink);
        vm.SelectTool(EditorToolKind.Pen);
    }

    private static void ExerciseRoutedPenRelease(HandwritingLayer layer, PenInkCanvas ink)
    {
        // Some CI machines have no pen device. Only construct routed WPF events
        // with an idle device; no desktop input or capture is requested here.
        var device = Tablet.TabletDevices.Cast<TabletDevice>()
            .Where(t => t.Type == TabletDeviceType.Stylus)
            .SelectMany(t => t.StylusDevices.Cast<StylusDevice>())
            .FirstOrDefault(p => !p.InRange && p.Captured is null);
        if (device is null)
        {
            Console.WriteLine("SKIP routed stylus release: no idle tablet device in this WPF stack.");
            return;
        }
        foreach (var route in new[] { Stylus.PreviewStylusUpEvent, Stylus.LostStylusCaptureEvent,
                     Stylus.StylusOutOfRangeEvent, Stylus.PreviewStylusUpEvent })
        {
            TestAssert.True(layer.BeginTipErase(new Point(95,95),device));
            ink.RaiseEvent(new StylusEventArgs(device,Environment.TickCount) { RoutedEvent=route, Handled=true });
            TestAssert.True(!layer.IsAnyEraserGestureActive, $"Handled {route.Name} left the pen locked.");
        }
        Console.WriteLine("PASS routed WPF handled up, lost capture, out-of-range and next up using idle stylus.");
    }
}
