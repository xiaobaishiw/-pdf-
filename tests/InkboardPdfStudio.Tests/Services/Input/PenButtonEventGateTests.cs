using System.Windows.Input;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonEventGateTests
{
    public static void Run()
    {
        PromotedEdges_ShouldBeSuppressedOnlyForTheSameDeviceAndPhaseWindow();
        NonPromotedEvents_ShouldNotBeSuppressed();
        PromotedAnyDeviceEdges_ShouldFallBackToPhaseWindow();
        CrossSourceEdges_ShouldDeduplicateWithinTheWindow();
    }

    private static void CrossSourceEdges_ShouldDeduplicateWithinTheWindow()
    {
        var gate = new PenButtonEventGate();
        var timestamp = DateTimeOffset.UtcNow;
        gate.ObserveSourceEdge(PenButtonEventGate.SourceStylus, PenButtonPhase.Down, timestamp);

        // WinTab 通道查询 stylus 源：同一物理按下在窗口内必须视为重复。
        TestAssert.True(gate.IsRecentSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10)));
        // 超窗后不再抑制（并顺带清理过期沿）。
        TestAssert.True(!gate.IsRecentSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(100)));
        // 抬起沿与按下沿互不影响。
        TestAssert.True(!gate.IsRecentSourceEdge(
            PenButtonEventGate.SourceStylus,
            PenButtonPhase.Up,
            timestamp.AddMilliseconds(10)));
        // 从未观察过的源查询结果恒为 false。
        TestAssert.True(!gate.IsRecentSourceEdge(
            PenButtonEventGate.SourceWinTab,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10)));
    }

    private static void PromotedEdges_ShouldBeSuppressedOnlyForTheSameDeviceAndPhaseWindow()
    {
        var gate = new PenButtonEventGate();
        var timestamp = DateTimeOffset.UtcNow;
        gate.ObserveStylus(new PenButtonInputEvent(
            "tablet:1",
            "stylus-name:barrelbutton1",
            PenButtonPhase.Down,
            timestamp,
            ModifierKeys.None,
            "Barrel Button 1"));

        TestAssert.True(gate.IsPromotedDuplicate(new PenButtonInputEvent(
            "tablet:1",
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
        TestAssert.True(!gate.IsPromotedDuplicate(new PenButtonInputEvent(
            "tablet:2",
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
        TestAssert.True(!gate.IsPromotedDuplicate(new PenButtonInputEvent(
            "tablet:1",
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(100),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
    }

    private static void NonPromotedEvents_ShouldNotBeSuppressed()
    {
        var gate = new PenButtonEventGate();
        var input = new PenButtonInputEvent(
            "tablet:1",
            "stylus-name:barrelbutton1",
            PenButtonPhase.Down,
            DateTimeOffset.UtcNow,
            ModifierKeys.None,
            "Barrel Button 1");

        TestAssert.True(!gate.IsPromotedDuplicate(input));
    }

    private static void PromotedAnyDeviceEdges_ShouldFallBackToPhaseWindow()
    {
        var gate = new PenButtonEventGate();
        var timestamp = DateTimeOffset.UtcNow;
        gate.ObserveStylus(new PenButtonInputEvent(
            "tablet:1",
            "stylus-name:barrelbutton1",
            PenButtonPhase.Down,
            timestamp,
            ModifierKeys.None,
            "Barrel Button 1"));

        // 驱动提升事件 deviceId 缺失会归一化为 "*"，精确键必然未命中，
        // 需要按同阶段笔侧沿 + 时间窗回退判定为重复事件。
        TestAssert.True(gate.IsPromotedDuplicate(new PenButtonInputEvent(
            PenButtonBindingIdentity.AnyDevice,
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
        TestAssert.True(!gate.IsPromotedDuplicate(new PenButtonInputEvent(
            PenButtonBindingIdentity.AnyDevice,
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(100),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
    }
}
