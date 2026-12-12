using System.IO;
using System.Windows.Input;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Input;

/// <summary>
/// “数位笔按键设置”回归：同一物理按键在不同输入通道下原始键不同
/// （stylus:GUID / stylus-name:名 / wintab:名 / pen:right-click），
/// 绑定身份必须统一到物理槽位，否则设置面板存的键与派发查的键不是同一个，
/// 用户配置的快捷键会静默失效、落回默认动作。
/// </summary>
public static class PenButtonBindingIdentityTests
{
    public static void Run()
    {
        CanonicalId_ShouldUnifyAllChannelKeysForTheSameButton();
        SettingsPanel_ShouldCollapseDuplicateChannelRows();
        CrossChannelResolve_ShouldHitTheSameBinding();
        PromotedMouseChannel_ShouldHitThePhysicalSlotBindingFirst();
        PromotedMouseReport_ShouldHighlightThePhysicalRow();
        Defaults_ShouldStayConsistentWithoutRawName();
        LegacyGuidBinding_ShouldStillResolveThroughTheRawKey();
        VirtualKeyRows_ShouldKeepWorkingOnTheirOwnKey();
        IndexedTipStyleNames_MustStayDistinctSideButtons();
        TipEdges_MustNeverPoisonTheDedupPool();
        WinTabSidecar_MustStayOptInDueToInputFreeze();
        WinTabSidecarWatchdog_MustNotKillSideButtonEmission();
        RawHidChannel_MustMapButtonUsagesAndDefaultToEnabled();
    }

    /// <summary>
    /// 真实回归：本机 Wacom 驱动下 WinTab 上下文会冻结系统笔输入，
    /// 且独立侧车进程同样触发（已复现）。因此 WinTab 通道必须显式开启。
    /// </summary>
    private static void WinTabSidecar_MustStayOptInDueToInputFreeze()
    {
        TestAssert.True(!WinTabButtonMonitor.IsEnabledFromJson(null), "缺失配置必须保持关闭（输入冻结风险）。");
        TestAssert.True(!WinTabButtonMonitor.IsEnabledFromJson(""), "空白配置必须保持关闭。");
        TestAssert.True(!WinTabButtonMonitor.IsEnabledFromJson("{"), "损坏配置必须保持关闭。");
        TestAssert.True(!WinTabButtonMonitor.IsEnabledFromJson("{}"), "未写 Enabled 按关闭。");
        TestAssert.True(!WinTabButtonMonitor.IsEnabledFromJson("{\"Enabled\": false}"));
        TestAssert.True(
            WinTabButtonMonitor.IsEnabledFromJson("{\"Enabled\": true}"),
            "只有显式 true 才启用（自担风险的逃生口）。");
    }

    /// <summary>
    /// Raw HID 是侧键的被动通道：按键用法号必须正确映射（1=笔尖跳过），
    /// 且默认开启、显式 RawInputEnabled:false 才停用。
    /// </summary>
    private static void RawHidChannel_MustMapButtonUsagesAndDefaultToEnabled()
    {
        TestAssert.Equal("barrel", RawPenButtonMonitor.GetButtonName(2)!);
        TestAssert.Equal("barrel 2", RawPenButtonMonitor.GetButtonName(3)!);
        TestAssert.Equal("barrel 3", RawPenButtonMonitor.GetButtonName(4)!);
        TestAssert.True(RawPenButtonMonitor.GetButtonName(1) is null, "笔尖位绝不上报。");
        TestAssert.True(RawPenButtonMonitor.GetButtonName(99) is null, "未知用法号不上报。");

        TestAssert.True(RawPenButtonMonitor.IsEnabledFromJson(null));
        TestAssert.True(RawPenButtonMonitor.IsEnabledFromJson("{\"RawInputEnabled\": true}"));
        TestAssert.True(
            !RawPenButtonMonitor.IsEnabledFromJson("{\"RawInputEnabled\": false}"),
            "显式 false 是排查输入冲突的逃生口。");

        // Raw 通道的边沿必须参与跨源去重，避免同一物理按键执行两次。
        var gate = new PenButtonEventGate();
        var timestamp = DateTimeOffset.UtcNow;
        gate.ObserveSourceEdge(PenButtonEventGate.SourceRaw, PenButtonPhase.Down, timestamp);
        TestAssert.True(gate.IsRecentExternalSourceEdge(PenButtonPhase.Down, timestamp.AddMilliseconds(10)));
        TestAssert.True(!gate.IsRecentExternalSourceEdge(PenButtonPhase.Down, timestamp.AddMilliseconds(100)));
    }

    /// <summary>
    /// 真实回归：Eraser 光标按钮位图越界触发的看门狗曾是【全局】开关——
    /// 用几次笔尾橡皮擦后整个侧车停止上报侧键。看门狗必须逐光标隔离，
    /// 且 Puck/Eraser 光标（从不上报）必须在看门狗之前放行。
    /// </summary>
    private static void WinTabSidecarWatchdog_MustNotKillSideButtonEmission()
    {
        var sidecar = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "tools", "WinTabSidecar", "Program.cs")));

        var puckSkip = sidecar.IndexOf("只处理笔类光标", StringComparison.Ordinal);
        var watchdog = sidecar.IndexOf("看门狗（仅限本光标）", StringComparison.Ordinal);
        TestAssert.True(
            puckSkip >= 0 && watchdog > puckSkip,
            "Puck/Eraser 光标必须在看门狗之前放行，否则笔尾橡皮擦会把侧键发射整体误杀。");
        TestAssert.True(
            sidecar.Contains("info.EmissionDisabled", StringComparison.Ordinal) &&
            !sidecar.Contains("_emissionDisabled", StringComparison.Ordinal),
            "看门狗必须逐光标隔离，不得再有全局发射开关。");
    }

    /// <summary>
    /// 真实回归：驱动把侧键上报成 Tip Button 2 / Tip Switch 2 这类“带序号”的名字。
    /// 旧分类把一切含 Tip 的名字都并进笔尖槽位——设置面板永远只识别到笔尖、
    /// 没有独立行可绑，派发时还会被当笔尖跳过。带序号名必须是独立侧键。
    /// </summary>
    private static void IndexedTipStyleNames_MustStayDistinctSideButtons()
    {
        TestAssert.True(
            PenButtonMapping.IsDefiniteTipButton("Tip Switch") &&
            PenButtonMapping.IsDefiniteTipButton("tip") &&
            !PenButtonMapping.IsDefiniteTipButton("Tip Switch 2") &&
            !PenButtonMapping.IsDefiniteTipButton("Tip Button 2"),
            "只有纯笔尖开关名才允许归入笔尖。");

        TestAssert.Equal(
            PenButtonMapping.CanonicalSide2Id,
            PenButtonMapping.GetCanonicalButtonId("stylus-name:tipswitch2", "Tip Switch 2"));
        TestAssert.Equal(
            PenButtonMapping.CanonicalSide2Id,
            PenButtonMapping.GetCanonicalButtonId("stylus-name:tipbutton2", "Tip Button 2"));

        // 第三及以后的按键没有槽位语义：保留独立身份，绝不与其它按键合并。
        var thirdKey = PenButtonMapping.GetCanonicalButtonId("stylus-name:tipbutton3", "Tip Button 3");
        TestAssert.True(
            thirdKey != PenButtonMapping.CanonicalTipId &&
            thirdKey != PenButtonMapping.CanonicalSide1Id &&
            thirdKey != PenButtonMapping.CanonicalSide2Id,
            "第三按键必须保留独立身份。");

        // 显示名也要跟上：带序号名不能显示成“笔尖”。
        TestAssert.Equal("笔侧键 2（上）", PenButtonMapping.GetFriendlyName("stylus-name:tipswitch2", "Tip Switch 2"));
        TestAssert.Equal("笔尖", PenButtonMapping.GetFriendlyName("stylus-name:tipswitch", "Tip Switch"));

        // 每个按键在设置面板都有自己的行。
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Observe("stylus-name:tipswitch", "Tip Switch");
        settings.Observe("stylus-name:tipswitch2", "Tip Switch 2");
        settings.Observe("stylus-name:tipbutton3", "Tip Button 3");
        TestAssert.Equal(3, settings.Buttons.Count, "笔尖与每个侧键必须各自成行。");

        // 笔尖行保持“无默认动作”，侧键行按侧键默认。
        TestAssert.Equal(
            PenButtonAction.None,
            settings.Resolve("stylus-name:tipswitch", "Tip Switch"));
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            settings.Resolve("stylus-name:tipswitch2", "Tip Switch 2"));
    }

    private static void TipEdges_MustNeverPoisonTheDedupPool()
    {
        var gate = new PenButtonEventGate();
        var timestamp = DateTimeOffset.UtcNow;

        // 笔尖开关每次落笔都上报；它不得进入判重池。
        gate.ObserveStylus(new PenButtonInputEvent(
            "tablet:1",
            "stylus-name:tipswitch",
            PenButtonPhase.Down,
            timestamp,
            ModifierKeys.None,
            "Tip Switch"));

        // 紧接着的侧键提升事件必须照常通过——否则侧键识别/执行被笔尖事件吞掉。
        TestAssert.True(!gate.IsPromotedDuplicate(new PenButtonInputEvent(
            "tablet:1",
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(10),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)),
            "笔尖边缘绝不能把侧键事件当成重复吞掉。");

        // 真侧键仍参与判重。
        gate.ObserveStylus(new PenButtonInputEvent(
            "tablet:1",
            "stylus-name:barrelbutton1",
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(20),
            ModifierKeys.None,
            "Barrel Button 1"));
        TestAssert.True(gate.IsPromotedDuplicate(new PenButtonInputEvent(
            "tablet:1",
            PenButtonMapping.RightClickKey,
            PenButtonPhase.Down,
            timestamp.AddMilliseconds(30),
            ModifierKeys.None,
            IsPromotedMouseEvent: true)));
    }

    private static void CanonicalId_ShouldUnifyAllChannelKeysForTheSameButton()
    {
        var guid = Guid.NewGuid();
        var stylusGuidKey = PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button");
        var stylusNameKey = PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button");
        var wintabKey = PenButtonMapping.BuildWinTabButtonKey("barrel");

        TestAssert.Equal(
            PenButtonMapping.CanonicalSide1Id,
            PenButtonMapping.GetCanonicalButtonId(stylusGuidKey, "Barrel Button"));
        TestAssert.Equal(
            PenButtonMapping.CanonicalSide1Id,
            PenButtonMapping.GetCanonicalButtonId(stylusNameKey, "Barrel Button"));
        TestAssert.Equal(
            PenButtonMapping.CanonicalSide1Id,
            PenButtonMapping.GetCanonicalButtonId(wintabKey, "barrel"));
        TestAssert.Equal(
            PenButtonMapping.CanonicalSide2Id,
            PenButtonMapping.GetCanonicalButtonId(PenButtonMapping.BuildWinTabButtonKey("barrel 2"), "barrel 2"));
        TestAssert.Equal(
            PenButtonMapping.CanonicalEraserId,
            PenButtonMapping.GetCanonicalButtonId(stylusGuidKey, "Eraser Tip"));

        // 无物理名的提升键保持自己的身份；带物理名时回到物理槽位。
        TestAssert.Equal(
            PenButtonMapping.RightClickKey,
            PenButtonMapping.GetCanonicalButtonId(PenButtonMapping.RightClickKey, null));
        TestAssert.Equal(
            PenButtonMapping.CanonicalSide2Id,
            PenButtonMapping.GetCanonicalButtonId(PenButtonMapping.MiddleClickKey, "Barrel Button 2"));

        // 无法分类的键（GUID、未知名）原样保留。
        TestAssert.Equal(stylusGuidKey, PenButtonMapping.GetCanonicalButtonId(stylusGuidKey, null));
    }

    private static void SettingsPanel_ShouldCollapseDuplicateChannelRows()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var guid = Guid.NewGuid();
        settings.Observe(PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button"), "Barrel Button");
        settings.Observe(PenButtonMapping.BuildWinTabButtonKey("barrel"), "barrel");
        settings.Observe(PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button"), "Barrel Button");

        TestAssert.Equal(
            1,
            settings.Buttons.Count,
            "同一个物理按键无论从哪条通道上报，设置面板都只能出现一行，不再有“重复快捷键”。");
        TestAssert.Equal(PenButtonMapping.CanonicalSide1Id, settings.Buttons[0].Key);
    }

    private static void CrossChannelResolve_ShouldHitTheSameBinding()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var guid = Guid.NewGuid();
        var stylusGuidKey = PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button");

        settings.Observe(stylusGuidKey, "Barrel Button");
        settings.Buttons.Single().Action = PenButtonAction.Undo;

        // 从任意其它通道的键查询，都必须命中同一个绑定。
        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(stylusGuidKey, "Barrel Button"));
        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(PenButtonMapping.BuildWinTabButtonKey("barrel"), "barrel"));
        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button"), "Barrel Button"));
        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve("wintab:barrel", "barrel"));
    }

    private static void PromotedMouseChannel_ShouldHitThePhysicalSlotBindingFirst()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Observe(PenButtonMapping.BuildWinTabButtonKey("barrel 2"), "barrel 2");
        settings.Buttons.Single().Action = PenButtonAction.Redo;

        // 驱动把侧键提升成鼠标中键：事件带物理名时优先命中侧键绑定。
        TestAssert.Equal(
            PenButtonAction.Redo,
            settings.Resolve(PenButtonMapping.MiddleClickKey, "Barrel Button 2"));

        // 没有物理名时回落到提升键自己的绑定/默认动作。
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            settings.Resolve(PenButtonMapping.MiddleClickKey, null));
    }

    private static void PromotedMouseReport_ShouldHighlightThePhysicalRow()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Observe(new PenButtonInputEvent(
            "tablet:1:demo",
            PenButtonMapping.MiddleClickKey,
            PenButtonPhase.Down,
            DateTimeOffset.UtcNow,
            ModifierKeys.None,
            RawName: "Barrel Button 2",
            IsPromotedMouseEvent: true));

        TestAssert.Equal(1, settings.Buttons.Count, "提升通道的上报必须落到物理按键那一行。");
        TestAssert.Equal(PenButtonMapping.CanonicalSide2Id, settings.Buttons[0].Key);
        TestAssert.Equal(settings.Buttons[0], settings.LastPressed);
    }

    private static void Defaults_ShouldStayConsistentWithoutRawName()
    {
        // 键值本身可分类时，缺失 rawName 也要得到同样的默认动作，
        // 保证 IsCustomized / IsExplicitlyDisabled 的判定口径一致。
        TestAssert.Equal(
            PenButtonAction.Eraser,
            PenButtonMapping.ResolveDefaultAction("wintab:barrel", null));
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction("wintab:barrel 2", null));
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonMapping.ResolveDefaultAction("stylus:unknown", null));

        var settings = new PenInputSettingsViewModel(() => { });
        TestAssert.True(
            !settings.IsCustomized("wintab:barrel", null, null, null),
            "未自定义的按键绝不能被误报成自定义。");

        settings.Observe("wintab:barrel", "barrel");
        settings.Buttons.Single().Action = PenButtonAction.Eraser;
        TestAssert.True(
            !settings.IsCustomized("wintab:barrel", null, null, "barrel"),
            "设成默认动作后不应再算自定义。");
    }

    private static void LegacyGuidBinding_ShouldStillResolveThroughTheRawKey()
    {
        var guid = Guid.NewGuid();
        var key = PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button");
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Import(new[]
        {
            new PenButtonBindingEntry
            {
                Key = key,
                Name = null,
                Action = "Undo",
            },
        });

        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(key, null),
            "旧版按 GUID 存的绑定必须继续生效。");
    }

    private static void VirtualKeyRows_ShouldKeepWorkingOnTheirOwnKey()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Observe(PenButtonMapping.RightClickKey, null);
        settings.Buttons.Single().Action = PenButtonAction.Undo;

        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(PenButtonMapping.RightClickKey, null));
        TestAssert.Equal(1, settings.Buttons.Count);
    }
}
