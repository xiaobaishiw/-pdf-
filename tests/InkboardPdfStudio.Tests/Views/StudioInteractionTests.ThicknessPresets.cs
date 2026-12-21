using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private static async Task ExerciseThicknessPresets(EditorLayout layout, EditorViewModel vm, string root)
    {
        var bar = layout.WorkspaceToolbar;
        var popup = (Popup)bar.FindName("SettingsPopup");
        layout.RememberPenPosition(new Point(300,180));
        var pen = vm.ActiveToolSettings!;
        TestAssert.Equal(3.5, pen.Thickness);
        TestAssert.True(pen.Red != 192 && vm.PenSettings.DoubleTapShortcutText != "F6");
        var secondTab = new EditorViewModel();
        async Task<ToolSettingsPopover> Show()
        {
            TestAssert.True(layout.ProcessPenFunctionKey(0x104,0x79,0,ModifierKeys.None));
            layout.ProcessPenFunctionKey(0x105,0x79,1L << 30,ModifierKeys.None);
            await Settle();
            TestAssert.True(popup.IsOpen && vm.IsTipToolSettings && popup.Child!.IsVisible);
            var panel = Find<ToolSettingsPopover>(popup.Child!).Single();
            TestAssert.True(panel.ActualHeight < 240 && panel.ActualWidth < 305);
            return panel;
        }
        static async Task Invoke(Button b)
        {
            TestAssert.True(b.IsEnabled && b.IsVisible);
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Settle();
        }
        static Button[] Slots(ToolSettingsPopover panel) =>
            Find<Button>((ItemsControl)panel.FindName("ThicknessPresets")).Where(b => b.IsVisible).ToArray();
        static Button Switch(ToolSettingsPopover panel) => Find<Button>(panel)
            .Single(b => b.IsVisible && Equals(b.Content, ((EditorToolSettingsViewModel)panel.DataContext).QuickEraserLabel));
        static Slider SliderFor(ToolSettingsPopover panel) => Find<Slider>(panel).Single(slider => slider.IsVisible &&
            slider.GetBindingExpression(RangeBase.ValueProperty)?.ParentBinding.Path.Path == "Thickness");
        static void SetWidth(Slider slider, double value)
        {
            slider.SetCurrentValue(RangeBase.ValueProperty, value);
            slider.GetBindingExpression(RangeBase.ValueProperty)!.UpdateSource();
        }

        var contents = await Show();
        var slots = Slots(contents);
        TestAssert.Equal(4, slots.Length);
        TestAssert.True(slots.All(b => b.ActualWidth >= 52 && b.ActualHeight >= 36));
        var slider = SliderFor(contents);
        await Invoke(slots[0]);
        TestAssert.Equal(0.9, slider.Value);
        for (int i = 0; i < 50; i++) SetWidth(slider, 1 + i / 10d);
        SetWidth(slider, 1.2);
        await Invoke(slots[3]);
        TestAssert.Equal(6.5, slider.Value);
        SetWidth(slider, 8.5);
        await Invoke(slots[0]);
        TestAssert.Equal(1.2, slider.Value);
        TestAssert.True(pen.ThicknessPresets.Select(p => p.Value).SequenceEqual([1.2, 1.8, 3.5, 8.5]));
        TestAssert.Equal(1.2, vm.CurrentDrawingAttributes.Width);
        TestAssert.True(pen.ThicknessPresets.Single(p => p.IsSelected) == pen.ThicknessPresets[0]);
        Capture(contents, "preset-pen");
        await Invoke(Switch(contents));
        TestAssert.True(!popup.IsOpen && !vm.IsSettingsOpen && vm.SelectedTool == EditorToolKind.Eraser);
        contents = await Show();
        await Invoke(Slots(contents)[1]);
        SetWidth(SliderFor(contents), 9.5);
        await Settle();
        TestAssert.Equal(9.5, vm.EraserHitDiameter);
        Capture(contents, "preset-eraser");
        await Invoke(Switch(contents));
        TestAssert.True(!popup.IsOpen && vm.SelectedTool == EditorToolKind.Pen);
        TestAssert.Equal(1.2, SliderFor(await Show()).Value);
        vm.CloseSettings();
        vm.SelectTool(EditorToolKind.Highlighter);
        contents = await Show();
        await Invoke(Slots(contents)[3]);
        SetWidth(SliderFor(contents), 19.5);
        await Settle();
        Capture(contents, "preset-highlighter");
        await Invoke(Switch(contents));
        TestAssert.Equal(9.5, vm.EraserHitDiameter);
        TestAssert.True(layout.ProcessPenFunctionKey(0x100,0x78,0,ModifierKeys.None));
        layout.ProcessPenFunctionKey(0x101,0x78,1L << 30,ModifierKeys.None);
        TestAssert.Equal(EditorToolKind.Highlighter,vm.SelectedTool);
        TestAssert.Equal(19.5,vm.ActiveToolSettings!.Thickness);

        vm.ShareThicknessPresets([vm, secondTab]);
        secondTab.SelectTool(EditorToolKind.Pen);
        TestAssert.Equal(1.2, secondTab.ActiveToolSettings!.Thickness);
        secondTab.SelectTool(EditorToolKind.Select);
        var refreshed = new EditorViewModel();
        refreshed.SelectTool(EditorToolKind.Pen);
        TestAssert.Equal(0, refreshed.ActiveToolSettings!.ActiveThicknessPreset);
        TestAssert.True(refreshed.ActiveToolSettings.ThicknessPresets.Select(p => p.Value)
            .SequenceEqual([1.2, 1.8, 3.5, 8.5]));
        refreshed.SelectTool(EditorToolKind.Eraser);
        TestAssert.Equal(9.5, refreshed.EraserHitDiameter);
        refreshed.SelectTool(EditorToolKind.Highlighter);
        TestAssert.Equal(19.5, refreshed.ActiveToolSettings!.Thickness);
        refreshed.SelectTool(EditorToolKind.Select);
        ToolSettingsStore.FlushPenWrites();
        var prior = PenTrial.PreviousTrialWidths(Path.Combine(root, "PenTrial", "20300101-120000-99"));
        TestAssert.Equal(1.2, prior!["Pen"].Thickness);
        TestAssert.Equal(9.5, prior["Eraser"].Thickness);
        TestAssert.Equal(19.5, prior["Highlighter"].Thickness);
        TestAssert.True(prior["Select"].ThicknessPresets is null);
        Console.WriteLine("PASS 4 adjustable presets, real buttons/slider, active ink and eraser size, close/reopen, mixed toggle return, tab switch, saved reload and isolated trial.");
    }
}
