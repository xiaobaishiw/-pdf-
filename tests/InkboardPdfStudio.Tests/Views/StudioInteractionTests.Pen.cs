using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExercisePenEntry(Application app)
    {
        var temp = Directory.CreateTempSubdirectory("pen-entry-");
        var normalSettings = Path.Combine(temp.FullName, "tool-settings.json");
        var fixture = Environment.GetEnvironmentVariable("INKBOARD_TEST_TOOLS_FIXTURE");
        byte[]? initial = null;
        if (!string.IsNullOrWhiteSpace(fixture))
        {
            initial = File.ReadAllBytes(fixture);
            File.WriteAllBytes(normalSettings, initial);
        }
        var extended = Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_CAPTURE") == "1";
        bool presets = Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_PRESETS") == "1";
        if (presets)
        {
            var previous = Directory.CreateDirectory(Path.Combine(temp.FullName, "PenTrial", "20250101-120000-99"));
            new ToolSettingsStore(Path.Combine(previous.FullName, "tools.json")).Save(new ToolSettingsSnapshot
            {
                PenDoubleTapShortcut = "F6",
                ToolSettings =
                {
                    ["Pen"] = new ToolSettingsEntry
                    {
                        Red = 192, Thickness = 3.5, ThicknessPresets = [0.9, 1.8, 3.5, 6.5], ActiveThicknessPreset = 2
                    }
                }
            });
        }
        PenTrial.Configure(temp.FullName);
        ThemeManager.Shared.Initialize();
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        PenTrial.Open(app, window =>
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStyle = WindowStyle.None;
            window.Width = 1200;
            window.Height = 840;
            window.Left = window.Top = -18000;
        });
        var host = (MainWindow)app.MainWindow;
        try
        {
            var wait = Stopwatch.StartNew();
            while (!PenTrial.Recording && wait.Elapsed < TimeSpan.FromSeconds(25)) await Settle();
            TestAssert.True(PenTrial.Recording, "New blank document did not start tracing.");
            var shell = (MainWindowViewModel)host.DataContext;
            var vm = shell.ActiveTab!.Editor!;
            TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var layout = Find<EditorLayout>(host).Single(view => view.IsVisible);
            if (presets)
            {
                await ExerciseThicknessPresets(layout, vm, temp.FullName);
                TestAssert.True(initial is null ? !File.Exists(normalSettings)
                    : initial.SequenceEqual(File.ReadAllBytes(normalSettings)));
                return;
            }
            var stack = typeof(Stylus).Assembly.GetType("System.Windows.Input.StylusLogic")?
                .GetProperty("CurrentStylusLogic",System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.NonPublic)?.GetValue(null)?.GetType().Name;
            Console.WriteLine($"WPF stack={stack}, pointer trial={RemotePenMode.PointerTrial}");
            if (RemotePenMode.PointerTrial) TestAssert.Equal("PointerLogic",stack);
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "RemotePenPackets")
            {
                await ExercisePenPackets(Find<PenInkCanvas>(layout).First(view=>view.IsVisible));
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_BURST") == "1")
            {
                await ExercisePenBurst(host, layout, vm);
                return;
            }
            var banner = (Border)layout.FindName("PenTraceBanner");
            TestAssert.True(banner.IsVisible);
            Capture(layout, "pen-entry");
            var lamp = (System.Windows.Shapes.Ellipse)layout.FindName("PenContactLamp");
            var trace = PenSessionTrace.Current!;
            var packet = new StylusPointCollection {new StylusPoint(80,80,.3f)};
            trace.Wpf(Stopwatch.GetTimestamp(), Environment.TickCount,packet,true,false);
            TestAssert.Same(System.Windows.Media.Brushes.DodgerBlue,lamp.Fill);
            trace.Wpf(Stopwatch.GetTimestamp(), Environment.TickCount,packet,false,true);
            TestAssert.Same(System.Windows.Media.Brushes.SlateGray,lamp.Fill);
            var keySource = (UIElement)Find<PenInkCanvas>(layout).First(view => view.IsVisible);
            void Send(Key key, UIElement? target = null)
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host)!,
                    Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                (target ?? keySource).RaiseEvent(e);
                TestAssert.True(e.Handled, $"Key {key} did not reach the window.");
            }
            var textKey = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host)!,
                Environment.TickCount, Key.F13) { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = new TextBox() };
            TestAssert.True(!layout.TryHandlePenShortcutFromHost(textKey, fromWindow:true));
            TestAssert.Equal(EditorToolKind.Pen, vm.SelectedTool);
            Send(Key.F13);
            TestAssert.Equal(EditorToolKind.Eraser, vm.SelectedTool);
            Send(Key.F14);
            await Settle();
            TestAssert.True(vm.IsSettingsOpen);
            var bar = Find<FloatingToolbar>(layout).Single(t => t.IsVisible);
            var popup = (Popup)bar.FindName("SettingsPopup");
            TestAssert.True(popup.IsOpen && popup.Child?.IsVisible == true, "Eraser settings popup not visible.");
            var contents = Find<ToolSettingsPopover>(popup.Child!).Single();
            TestAssert.Same(vm.ActiveToolSettings!, contents.DataContext);
            TestAssert.True(contents.ActualWidth > 80 && contents.ActualHeight > 35, "Settings content is empty.");
            Capture(contents, "pen-settings-at-eraser");
            vm.CloseSettings();
            Send(Key.F13,host);
            TestAssert.Equal(EditorToolKind.Pen, vm.SelectedTool);
            Find<Button>(banner).Single(b=>Equals(b.Content,"按键映射")).Command.Execute(null);
            await Settle();
            var panel = Find<PenSettingsOverlay>(host).Single(view => view.IsVisible);
            Capture(layout, "pen-bindings");
            var capture = (Button)panel.FindName("PenSqueezeShortcutButton");
            if (extended)
            {
                // A missing event must not bind an arbitrary value. In this fixture
                // no desktop input is generated, only the app timer is running.
                capture.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var clock = Stopwatch.StartNew();
                while (vm.PenSettings.IsCapturingShortcut && clock.ElapsedMilliseconds < 12500)
                    await Task.Delay(50);
                TestAssert.True(!vm.PenSettings.IsCapturingShortcut && vm.PenSettings.LastRawInputDisplay.Contains("未收到快捷键"));
                TestAssert.Equal("F14",vm.PenSettings.SqueezeShortcutText);
                capture.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Send(Key.Escape,panel);
                TestAssert.True(!vm.PenSettings.IsCapturingShortcut && vm.IsPenSettingsOpen);
                TestAssert.Equal("F14",vm.PenSettings.SqueezeShortcutText);
            }
            capture.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Send(Key.V, panel);
            TestAssert.Equal("V",vm.PenSettings.SqueezeShortcutText);
            TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
            Send(Key.Escape,panel);
            await Settle();
            Send(Key.V);
            TestAssert.True(vm.IsSettingsOpen);
            vm.CloseSettings();
            if (extended)
            {
                await Task.Delay(110);
                var observe = typeof(EditorLayout).GetMethod("HandlePenGestureInput",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .CreateDelegate<Func<PenButtonInputEvent,bool>>(layout);
                void Named(string name)
                {
                    var input = PenButtonInputService.CreateStylusButtonEvent(
                        "stylus:" + name, name, PenButtonPhase.Down, "fixture");
                    TestAssert.True(observe(input));
                    TestAssert.True(observe(input)); // duplicate down is consumed
                    observe(input with { Phase = PenButtonPhase.Up });
                }
                Named("DoubleTap");
                TestAssert.Equal(EditorToolKind.Eraser, vm.SelectedTool);
                Named("Squeeze");
                TestAssert.True(vm.IsSettingsOpen);
                vm.CloseSettings();
                Console.WriteLine("PASS no-event timeout, Escape, distinct named buttons and repeated-down suppression.");
            }
            // Invoke the same command as the visible banner. Exercise the
            // owned, read-only WPF results window inside this test process.
            string? text = null;
            _ = host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(() =>
                {
                    var dialog = host.OwnedWindows.OfType<Window>().Single();
                    try
                    {
                        var output = (TextBox)dialog.Content;
                        if (output.IsReadOnly) text = output.Text;
                        Capture(output, "pen-report");
                    }
                    finally { dialog.Close(); }
                }));
            Find<Button>(banner).Single(b=>Equals(b.Content,"查看测量"))
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            TestAssert.True(text?.Contains("本机报告已保存到") == true);
            var report = File.ReadAllText(Directory.GetFiles(temp.FullName, "笔迹诊断-*.txt",
                SearchOption.AllDirectories).Single());
            TestAssert.True(report.Contains(RemotePenMode.Label));
            var expected = extended ? 3 : 2;
            TestAssert.True(report.Contains($"双击动作 {expected} 次") && report.Contains($"轻捏动作 {expected} 次"));
            if (extended) TestAssert.True(report.Contains("8 秒内未见快捷键或笔按钮"));
            TestAssert.True(report.Contains("捕获轻捏 · 收到快捷键 V"));
            TestAssert.True(initial is null ? !File.Exists(normalSettings)
                : initial.SequenceEqual(File.ReadAllBytes(normalSettings)));
            TestAssert.True(!PenTrial.Recording && PenTrial.HasResult);
            await ExerciseGestureControls(layout, vm, banner);
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_WINDOW") == "1")
                await ExerciseWindowKeyFilter(host,layout,vm);
            Console.WriteLine("PASS real MainWindow, test PDF, live pen banner, keyboard tunnel, remap, isolated report.");
        }
        finally
        {
            PenTrial.Reset();
            host.Close();
        }
    }

    // Opt-in verification of the real owning-window filter. RaiseThreadMessage
    // stays on this WPF test thread. No keyboard input is sent to the desktop.
    private static async Task ExerciseWindowKeyFilter(MainWindow host, EditorLayout layout, EditorViewModel vm)
    {
        TestAssert.True(RemotePenMode.VoidLinkKeys);
        using var trace = PenSessionTrace.Start();
        vm.PenSettings.ResetToDefaults();
        vm.CloseSettings();
        vm.SelectTool(EditorToolKind.Highlighter);
        layout.RememberPenPosition(new Point(200,160));
        await Settle();
        var root = new System.Windows.Interop.WindowInteropHelper(host).Handle;
        var popup = (Popup)layout.WorkspaceToolbar.FindName("SettingsPopup");
        bool Dispatch(nint hwnd, int message, int vk, long flags=0)
        {
            var msg = new System.Windows.Interop.MSG
            {
                hwnd=hwnd, message=message, wParam=vk, lParam=(nint)flags
            };
            return System.Windows.Interop.ComponentDispatcher.RaiseThreadMessage(ref msg);
        }
        var sidebar = vm.IsThumbnailSidebarVisible;
        if (!host.IsActive)
        {
            Dispatch(root,0x100,0x78);
            TestAssert.Equal(EditorToolKind.Highlighter,vm.SelectedTool);
            host.Activate();
        }
        await Settle();
        TestAssert.True(host.IsActive,"Test window did not activate. No system input was sent.");
        TestAssert.True(Dispatch(root,0x100,0x78));
        TestAssert.True(Dispatch(root,0x100,0x78,1L<<30));
        Dispatch(root,0x101,0x78,3L<<30);
        TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
        TestAssert.True(Dispatch(root,0x104,0x79));
        Dispatch(root,0x105,0x79,3L<<30);
        await Settle();
        TestAssert.True(popup.IsOpen && popup.Child!.IsVisible && vm.IsTipToolSettings);
        var owned = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(popup.Child!)!).Handle;
        TestAssert.True(owned != root && layout.WorkspaceToolbar.OwnsSettingsWindow(owned));
        TestAssert.True(Dispatch(owned,0x100,0x78));
        Dispatch(root,0x101,0x78,3L<<30);
        await Settle();
        TestAssert.Equal(EditorToolKind.Highlighter,vm.SelectedTool);
        TestAssert.Equal(sidebar,vm.IsThumbnailSidebarVisible);
        TestAssert.True(!popup.IsOpen);
        TestAssert.True(trace.Report().Contains("F9 2 / 2，F10 1 / 1") &&
                        trace.Report().Contains("双击动作 2 次 · 轻捏动作 1 次"));
        Console.WriteLine("PASS WPF thread filter, main HWND and popup HWND, F9 and F10 system messages, no repeat.");
    }

    private static async Task ExerciseGestureControls(EditorLayout layout, EditorViewModel vm, Border banner)
    {
        using var trace = PenSessionTrace.Start();
        vm.PenSettings.ResetToDefaults();
        vm.CloseSettings();
        vm.SelectTool(EditorToolKind.Pen);
        await Settle();
        var workspace = (FrameworkElement)layout.FindName("WorkspaceHost");
        var tip = new Point(270, 180);
        var screen = workspace.PointToScreen(tip);
        layout.RememberPenPosition(tip);
        layout.RememberPenPosition(new Point(-10, 0)); // outside the canvas
        var bar = Find<FloatingToolbar>(layout).Single(t => t.IsVisible);
        var popup = (Popup)bar.FindName("SettingsPopup");
        bool Down(int vk, long flags = 0) => layout.ProcessPenFunctionKey(0x100, vk, flags, ModifierKeys.None);
        void Up(int vk) => TestAssert.True(!layout.ProcessPenFunctionKey(0x101, vk, 1L << 30, ModifierKeys.None));
        TestAssert.True(!Down(0x41));
        TestAssert.True(Down(0x7d));
        Up(0x7d);
        await Settle();
        TestAssert.True(vm.IsSettingsOpen && popup.IsOpen && popup.Child!.IsVisible,
            $"Panel must open at the tip. VM={vm.IsSettingsOpen} quick={vm.IsTipToolSettings} popup={popup.IsOpen} visible={popup.Child?.IsVisible}. " +
            string.Join(" / ",trace.Report().Split(Environment.NewLine).TakeLast(6)));
        TestAssert.Equal(screen, vm.SettingsInputAnchorPoint!.Value);
        TestAssert.Equal(screen, bar.InputAnchorPoint!.Value);
        TestAssert.Equal(PlacementMode.Custom, popup.Placement);
        var target = (FrameworkElement)popup.PlacementTarget;
        var local = target.PointFromScreen(screen);
        var actual = popup.CustomPopupPlacementCallback(popup.Child!.RenderSize, target.RenderSize, default).Single().Point;
        TestAssert.True((actual - new Point(local.X + 12,local.Y + 12)).Length < .1,
            $"Tip placement expected {local} + 12, got {actual}, panel {popup.Child.RenderSize}, host {target.RenderSize}");
        TestAssert.Equal(new Point(688,418),
            FloatingToolbar.PlaceAtTip(new Point(980, 690),new Size(280,260),new Size(1000,700)));
        TestAssert.Equal(new Point(), FloatingToolbar.PlaceAtTip(new Point(30,10),new Size(280,260),new Size(100,100)));
        var contents = Find<ToolSettingsPopover>(popup.Child!).Single();
        TestAssert.Same(vm.ActiveToolSettings!, contents.DataContext);
        var thickness = Find<Slider>(contents).Single(slider => slider.IsVisible &&
            slider.GetBindingExpression(RangeBase.ValueProperty)?.ParentBinding.Path.Path == "Thickness");
        thickness.SetCurrentValue(RangeBase.ValueProperty,7.5);
        thickness.GetBindingExpression(RangeBase.ValueProperty)!.UpdateSource();
        await Settle();
        TestAssert.Equal(7.5,vm.ActiveToolSettings!.Thickness);
        Capture(contents, "pen-settings-at-tip");
        TestAssert.True(Down(0x7c));
        TestAssert.True(Down(0x7c,1L << 30));
        Up(0x7c);
        TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
        TestAssert.True(!vm.IsSettingsOpen);
        TestAssert.True(Down(0x7c));
        Up(0x7c);
        TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
        TestAssert.Equal(7.5,vm.ActiveToolSettings!.Thickness);
        string first = trace.Report();
        TestAssert.True(first.Contains("F13 2 / 2") && first.Contains("F14 1 / 1") &&
            first.Contains("自动重复 1 次") && first.Contains("双击动作 2 次") && first.Contains("轻捏动作 1 次"));
        vm.OpenTipToolSettings(screen);
        await Settle();
        TestAssert.True(vm.IsTipToolSettings && contents.ActualHeight < 240);
        var detailed = Find<Button>(contents).Single(b => b.IsVisible && Equals(b.Content,"更多"));
        detailed.Command.Execute(null);
        await Settle();
        TestAssert.True(vm.IsSettingsOpen && popup.IsOpen && !vm.IsTipToolSettings && contents.ActualHeight > 240);
        TestAssert.Equal(7.5, vm.ActiveToolSettings!.Thickness);
        vm.CloseSettings();

        TestAssert.Equal("F13", vm.PenSettings.DoubleTapShortcutText);
        TestAssert.Equal("F14", vm.PenSettings.SqueezeShortcutText);
        if (RemotePenMode.VoidLinkKeys)
        {
            TestAssert.True(vm.PenSettings.DoubleTapShortcutDisplay.StartsWith("F9"));
            TestAssert.True(vm.PenSettings.SqueezeShortcutDisplay.StartsWith("F10"));
            var sidebar = vm.IsThumbnailSidebarVisible;
            TestAssert.True(Down(0x78));
            TestAssert.True(Down(0x78,1L<<30));
            Up(0x78);
            TestAssert.Equal(EditorToolKind.Eraser, vm.SelectedTool);
            TestAssert.Equal(sidebar,vm.IsThumbnailSidebarVisible);
            TestAssert.True(layout.ProcessPenFunctionKey(0x104,0x79,0,ModifierKeys.None));
            TestAssert.True(!layout.ProcessPenFunctionKey(0x105,0x79,1L << 30,ModifierKeys.None));
            await Settle();
            TestAssert.True(vm.IsTipToolSettings && popup.IsOpen && popup.Child!.IsVisible);
            var diameter = Find<Slider>(popup.Child!).Single(slider => slider.IsVisible &&
                slider.GetBindingExpression(RangeBase.ValueProperty)?.ParentBinding.Path.Path == "Thickness");
            diameter.SetCurrentValue(RangeBase.ValueProperty,9.5);
            diameter.GetBindingExpression(RangeBase.ValueProperty)!.UpdateSource();
            await Settle();
            TestAssert.Equal(9.5,vm.ActiveToolSettings!.Thickness);
            if (RemotePenMode.Enabled)
            {
                TestAssert.Equal(9.5,vm.EraserHitDiameter);
                TestAssert.Equal(9.5,Find<PenInkCanvas>(layout).First(v => v.IsVisible).EraserShape.Width);
            }
            TestAssert.True(Down(0x78));
            Up(0x78);
            TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
            TestAssert.True(!vm.IsSettingsOpen);
            TestAssert.Equal(7.5,vm.ActiveToolSettings!.Thickness);
            TestAssert.Equal(sidebar,vm.IsThumbnailSidebarVisible);
            TestAssert.True(trace.Report().Contains("F9 2 / 2，F10 1 / 1"));
            TestAssert.True(trace.Report().Contains("双击动作 4 次 · 轻捏动作 2 次"));
            vm.PenSettings.SetSqueezeShortcut(Key.F9, ModifierKeys.None);
            TestAssert.Equal(PenGestureKind.Squeeze, vm.PenSettings.ResolveGesture(Key.F9, ModifierKeys.None));
            TestAssert.Equal(PenGestureKind.None, vm.PenSettings.ResolveGesture(Key.F10, ModifierKeys.None));
            TestAssert.Equal("F13", vm.PenSettings.DoubleTapShortcutDisplay);
            vm.PenSettings.ResetToDefaults();
            Console.WriteLine("PASS F9 twice without sidebar change, F10 via system key, compact eraser size, original pen width, custom priority.");
        }
        else
        {
            TestAssert.True(!Down(0x78) && !Down(0x79));
            TestAssert.Equal("F13",vm.PenSettings.DoubleTapShortcutDisplay);
            TestAssert.Equal("F14",vm.PenSettings.SqueezeShortcutDisplay);
        }
        foreach (var tool in Enum.GetValues<EditorToolKind>().Where(tool => tool != EditorToolKind.Eraser))
        {
            vm.SelectTool(tool);
            var prior = vm.ActiveToolSettings;
            TestAssert.True(Down(0x7c));
            Up(0x7c);
            TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
            TestAssert.True(Down(0x7c));
            Up(0x7c);
            TestAssert.Equal(tool,vm.SelectedTool);
            TestAssert.Same(prior!, vm.ActiveToolSettings!);
        }
        var before = trace.Report().Split('\n')[0];
        vm.SelectTool(EditorToolKind.Highlighter);
        void TryButton(string text) => Find<Button>(banner).Single(b => Equals(b.Content,text))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        TryButton("橡皮 / 返回");
        TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
        TryButton("橡皮 / 返回");
        TestAssert.Equal(EditorToolKind.Highlighter,vm.SelectedTool);
        TryButton("笔尖设置");
        await Settle();
        TestAssert.True(popup.IsOpen && popup.Child.IsVisible);
        TestAssert.Equal(screen, bar.InputAnchorPoint!.Value);
        TestAssert.Same(vm.ActiveToolSettings!, Find<ToolSettingsPopover>(popup.Child).Single().DataContext);
        TestAssert.Equal(before, trace.Report().Split('\n')[0]);
        vm.CloseSettings();
        TestAssert.True(!layout.ProcessPenFunctionKey(0x100,0x7c,0,ModifierKeys.Shift));
        vm.PenSettings.SetDoubleTapShortcut(Key.F8,ModifierKeys.None);
        TestAssert.True(!Down(0x7c));
        TestAssert.True(!Down(0x78));
        TestAssert.Equal(EditorToolKind.Highlighter, vm.SelectedTool);
        Console.WriteLine("PASS F13 toggles all six tools exactly once, F14 opens the current slider at tip, edge flip, manual controls, capture and modifiers.");
    }

    private static void ExerciseLoadedPageHistory(HandwritingLayer layer)
    {
        var original = System.Windows.Media.Colors.Black;
        var strokes = new StrokeCollection
        {
            new Stroke(new StylusPointCollection { new StylusPoint(20,30,.35f), new StylusPoint(40,60,.7f) },
                new DrawingAttributes { Color = original })
        };
        layer.IsInkColorInversionEnabled = false;
        layer.Strokes = strokes;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic;
        object?[] args = [null];
        TestAssert.True((bool)typeof(HandwritingLayer).GetMethod("TryGetCurrentHistoryState", flags)!
            .Invoke(layer, args)!);
        var state = args[0]!;
        var snapshot = (InkboardPdfStudio.Editor.Ink.InkHistorySnapshot)state.GetType()
            .GetProperty("LastSnapshot")!.GetValue(state)!;
        TestAssert.True(snapshot.Matches(strokes), "Page initialization invalidated its own first snapshot.");
        TestAssert.True(HandwritingLayer.TryGetStrokeAuthoredColor(snapshot.Decode()[0], out var authored));
        TestAssert.Equal(original, authored);
        strokes.Add(new Stroke(new StylusPointCollection { new StylusPoint(12,34,.5f) }));
        layer.IsInkColorInversionEnabled = true;
        layer.Undo();
        TestAssert.Equal(1, strokes.Count);
        TestAssert.True(HandwritingLayer.TryGetStrokeAuthoredColor(strokes[0], out authored));
        TestAssert.Equal(original, authored);
        TestAssert.Equal(ThemeDisplayColor.InvertedInkWhite, strokes[0].DrawingAttributes.Color);
        layer.IsInkColorInversionEnabled = false;
        layer.Redo();
        TestAssert.Equal(2, strokes.Count);
        TestAssert.Equal(original, strokes[0].DrawingAttributes.Color);
        Console.WriteLine("PASS first snapshot, authored ink and theme changes across undo/redo.");
    }

    // Exercise two pages sharing an overlay. Never move the system cursor.
    private static async Task ExerciseRemoteTip()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic;
        var overlay = new Canvas { IsHitTestVisible = false };
        var pages = new Grid();
        HandwritingLayer Page(double offset)
        {
            var layer = new HandwritingLayer
            {
                SelectedTool = EditorToolKind.Pen, Strokes = new StrokeCollection(),
                Width = 320, Height = 300, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(offset,0,0,0),
                TipHighlightHost = overlay, IsPenTipHighlightEnabled = true
            };
            pages.Children.Add(layer);
            return layer;
        }
        var left = Page(0);
        var right = Page(340);
        pages.Children.Add(overlay);
        var host = new Window
        {
            Content = pages, Width = 680, Height = 340, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, Left = -18000, Top = -18000
        };
        T Field<T>(HandwritingLayer layer, string name) =>
            (T)typeof(HandwritingLayer).GetField(name, flags)!.GetValue(layer)!;
        bool Visible(HandwritingLayer layer) => ((UIElement)layer.FindName("TipHighlightVisual")).IsVisible;
        void Request(HandwritingLayer layer) =>
            typeof(HandwritingLayer).GetMethod("StartTipHighlightWatchdog", flags)!.Invoke(layer, null);
        async Task Until(Func<bool> predicate, string reason)
        {
            var wait = Stopwatch.StartNew();
            while (!predicate() && wait.ElapsedMilliseconds < 1600) await Task.Delay(8);
            TestAssert.True(predicate(), reason);
        }
        try
        {
            host.Show();
            await Settle();
            var priorTheme = ThemeDisplayColor.IsDarkOverride;
            try
            {
                ThemeDisplayColor.IsDarkOverride = true;
                ExerciseLoadedPageHistory(left);
            }
            finally { ThemeDisplayColor.IsDarkOverride = priorTheme; }
            var tracker = Field<InkboardPdfStudio.Editor.Ink.PenTipTracker>(left, "_tipTracker");
            TestAssert.Same(tracker, Field<InkboardPdfStudio.Editor.Ink.PenTipTracker>(right, "_tipTracker"));
            tracker.RecordPen(1,new Point(55,68),true,Environment.TickCount64);
            Request(left);
            await Until(() => Visible(left) && !Field<bool>(left,"_tipHighlightFrameSubscribed"),
                "Tip must render and release its frame subscription.");
            tracker.RecordPen(1,new Point(385,68),true,Environment.TickCount64);
            Request(right);
            await Until(() => Visible(right) && !Visible(left), "Tip stayed on previous page.");
            right.Margin = new Thickness(460,0,0,0);
            await Until(() => !Visible(right), "Stationary tip ignored a viewport change.");
            tracker.RecordPen(1,new Point(65,80),true,Environment.TickCount64);
            Request(left);
            await Until(() => Visible(left), "Tip did not resume.");
            tracker.Leave(1);
            await Until(() => !Visible(left), "Tip survived proximity loss.");
            tracker.RecordPen(1,new Point(80,88),true,Environment.TickCount64);
            Request(left);
            await Until(() => Visible(left), "Tip missing on re-entry.");
            tracker.RecordPen(1,new Point(82,89),false,Environment.TickCount64);
            await Until(() => !Visible(left), "Idle hover did not expire.");
            TestAssert.True(!Field<System.Windows.Threading.DispatcherTimer>(left,"_remoteTipExpiry").IsEnabled);
            tracker.RecordPen(1,new Point(90,99),true,Environment.TickCount64);
            Request(left);
            await Until(() => Visible(left), "Tip missing before unload.");
            pages.Children.Remove(left);
            await Until(() => !left.IsLoaded && !Visible(left), "Tip survived page unload.");
            tracker.RecordPen(1,new Point(91,100),true,Environment.TickCount64);
            TestAssert.True(!Field<bool>(left,"_tipHighlightFrameSubscribed"));
            TestAssert.True(!Field<System.Windows.Threading.DispatcherTimer>(left,"_remoteTipExpiry").IsEnabled);
            Console.WriteLine("PASS tip refresh, cross-page movement, layout, leave, hover expiry and unload.");
        }
        finally { host.Close(); }
    }

    // Actual PDF view, ink collection, commands, history and persistence. No input is
    // sent to the desktop. A fixture starts where a WPF-delivered packet would enter.
    private static async Task ExerciseRemotePen(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        if (RemotePenMode.Enabled) await ExerciseRemoteTip();
        vm.SelectTool(EditorToolKind.Pen);
        vm.PenSettings.ResetToDefaults();
        await Settle();
        using var trace = PenSessionTrace.Start();
        void Shortcut(Key key)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!,
                Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            TestAssert.True(layout.TryHandlePenShortcutFromHost(e, fromWindow: true));
            TestAssert.True(e.Handled);
        }
        Shortcut(Key.F13);
        TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
        Shortcut(Key.F14);
        TestAssert.True(vm.IsSettingsOpen);
        vm.CloseSettings();
        Shortcut(Key.F13);
        TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
        vm.OpenPenSettings();
        await Settle();
        var overlay = Find<PenSettingsOverlay>(layout).First(panel => panel.IsVisible);
        var capture = (Button)overlay.FindName("PenDoubleTapShortcutButton");
        capture.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        TestAssert.True(vm.PenSettings.IsCapturingShortcut);
        Shortcut(Key.E);
        TestAssert.True(!vm.PenSettings.IsCapturingShortcut);
        TestAssert.Equal("E",vm.PenSettings.DoubleTapShortcutText);
        TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
        Shortcut(Key.Escape);
        TestAssert.True(!vm.IsPenSettingsOpen);
        Shortcut(Key.E);
        TestAssert.Equal(EditorToolKind.Eraser,vm.SelectedTool);
        Shortcut(Key.E);
        TestAssert.Equal(EditorToolKind.Pen,vm.SelectedTool);
        vm.PenSettings.ResetToDefaults();
        await Settle();

        var layer = Find<HandwritingLayer>(layout).First(l =>
            l.IsVisible && l.SelectedTool == EditorToolKind.Pen && l.Strokes is not null);
        var ink = (InkCanvas)layer.FindName("InkSurface");
        TestAssert.Equal(0,ink.Strokes.Count);
        var points = new StylusPointCollection();
        for (int i = 0; i < 96; i++)
            points.Add(new StylusPoint(50 + i*2, 45 + Math.Abs(i%32-16)*2,
                (i < 48 ? .14f : .83f) + (i%2)*.03f));
        var line = new Stroke(points.Clone(),new DrawingAttributes { Width = 4, Height = 4, IgnorePressure = false });
        trace.Wpf(Stopwatch.GetTimestamp(),Environment.TickCount,new() { points[0] },true,false);
        trace.Wpf(Stopwatch.GetTimestamp(),Environment.TickCount,new(points.Skip(1)),false,false);
        trace.Wpf(Stopwatch.GetTimestamp(),Environment.TickCount,new() { points[^1] },false,true);
        ink.Strokes.Add(line);
        ink.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(line));
        TestAssert.Equal(1,ink.Strokes.Count);
        TestAssert.Equal(96,line.StylusPoints.Count);
        TestAssert.Equal(points[0],line.StylusPoints[0]);
        TestAssert.Equal(points[^1],line.StylusPoints[^1]);
        if (RemotePenMode.Enabled) TestAssert.Equal(points[48].PressureFactor,line.StylusPoints[48].PressureFactor);
        await Settle();
        TestAssert.True(layer.CanUndo);
        layer.Undo();
        TestAssert.Equal(0,ink.Strokes.Count);
        TestAssert.True(layer.CanRedo);
        layer.Redo();
        TestAssert.Equal(1,ink.Strokes.Count);
        await Settle();
        Capture(layout,"pen");
        TestAssert.True(await vm.SaveDocumentAsync());
        var restored = new PdfHandwritingPersistenceService().LoadEditableState(path);
        var saved = restored!.Pages.SelectMany(page => page.Strokes).Single();
        TestAssert.Equal(EditorToolKind.Pen,saved.Tool);
        TestAssert.Equal(points.Count,saved.Points.Count);
        for (int i=0; i<points.Count; i++)
        {
            TestAssert.Equal((double)line.StylusPoints[i].PressureFactor, saved.Points[i].Pressure);
            TestAssert.Equal(line.StylusPoints[i].X, saved.Points[i].X);
            TestAssert.Equal(line.StylusPoints[i].Y, saved.Points[i].Y);
            TestAssert.True(Math.Abs(saved.Points[i].X - points[i].X) < .05);
            TestAssert.True(Math.Abs(saved.Points[i].Y - points[i].Y) < .05);
        }
        var report = trace.Report();
        Console.WriteLine(report);
        TestAssert.True(report.Contains("双击动作 4 次") && report.Contains("轻捏动作 1 次"));
        TestAssert.True(report.Contains("提交 1 笔") && report.Contains("0 / 0 笔"));
        Console.WriteLine($"PASS PDF ink, 96 pressure points, undo/redo, settings capture, shortcuts. Remote={RemotePenMode.Enabled}");
        // Only a recognized, opted-in pen may enter the path correction on commit.
        var canvas = (PenInkCanvas)ink;
        var steps = new StylusPointCollection();
        for (int i=0; i<72; i++)
            steps.Add(new StylusPoint(110 + i*.5,120 + (i/3)*.5,.5f));
        Stroke Collect(bool pen)
        {
            var stroke = new Stroke(steps.Clone());
            if (pen)
            {
                canvas.BeginPen(1,1,.5f,new Point(110,120));
                canvas.BeginMouseInput(); // a promoted mouse-down, before tip rendering
                canvas.EndPen();
            }
            canvas.Strokes.Add(stroke);
            canvas.RaiseEvent(new InkCanvasStrokeCollectedEventArgs(stroke));
            return stroke;
        }
        var corrected = Collect(true);
        var expectedPath = corrected.StylusPoints.Clone();
        // Strokes inside the existing 400 ms idle window share an undo group.
        // Separate the mouse input so both history entries are verified.
        await Task.Delay(550);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        canvas.BeginPen(2,1,.15f);
        canvas.EndPen(); // cancelled pen, no stroke callback
        canvas.BeginMouseInput();
        var mouse = Collect(false);
        TestAssert.Equal(RemotePenMode.Enabled, !steps.SequenceEqual(corrected.StylusPoints));
        TestAssert.True(steps.SequenceEqual(mouse.StylusPoints), "Mouse path changed.");
        TestAssert.Equal(steps[0],corrected.StylusPoints[0]);
        TestAssert.Equal(steps[^1],corrected.StylusPoints[^1]);
        if (RemotePenMode.Enabled) TestAssert.True(trace.Report().Contains("轨迹平滑 1 笔"));
        await Settle();
        TestAssert.True(await vm.SaveDocumentAsync());
        var roundTrip = new PdfHandwritingPersistenceService().LoadEditableState(path)!
            .Pages.SelectMany(page => page.Strokes).ToArray();
        TestAssert.Equal(3,roundTrip.Length);
        for (int i=0; i<steps.Count; i++)
        {
            TestAssert.True(Math.Abs(roundTrip[1].Points[i].Y - corrected.StylusPoints[i].Y) < .001);
            TestAssert.True(Math.Abs(roundTrip[2].Points[i].Y - steps[i].Y) < .001);
        }
        layer.Undo();
        TestAssert.Equal(2,canvas.Strokes.Count);
        layer.Undo();
        TestAssert.Equal(1,canvas.Strokes.Count);
        layer.Redo();
        TestAssert.Equal(2,canvas.Strokes.Count);
        layer.Redo();
        TestAssert.Equal(3,canvas.Strokes.Count);
        await Settle();
        for (int j=0; j<2; j++)
        {
            var expectedStroke = j == 0 ? expectedPath : steps;
            var actual = canvas.Strokes[j+1].StylusPoints;
            TestAssert.Equal(expectedStroke.Count,actual.Count);
            for (int i=0; i<actual.Count; i++)
            {
                TestAssert.Equal(expectedStroke[i].X, actual[i].X);
                TestAssert.Equal(expectedStroke[i].Y, actual[i].Y);
                TestAssert.Equal(expectedStroke[i].PressureFactor, actual[i].PressureFactor);
            }
        }
        if (RemotePenMode.Enabled) TestAssert.True(trace.Report().Contains("轨迹平滑 1 笔"));
        Console.WriteLine("PASS pen and mouse paths survive separate undo/redo, no second filter.");
        Console.WriteLine("PASS real stroke collection, mouse isolation, pressure, corrected PDF round trip.");
    }
}
