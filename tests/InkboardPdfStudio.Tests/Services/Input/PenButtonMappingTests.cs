using System.IO;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonMappingTests
{
    public static void Run()
    {
        DefaultActions_ShouldMatchTheExistingPenBehaviour();
        VirtualMouseKeys_ShouldDefaultToTheSelectionGesture();
        StylusButtonKeys_ShouldPreferTheStableGuid();
        UserBinding_ShouldOverrideTheDefaultAction();
        Export_ShouldOnlyContainCustomBindings();
        ResetToDefaults_ShouldDropCustomBindings();
        StoredBindings_ShouldRoundTripThroughTheSettingsStore();
        NumericLegacyActionJson_ShouldMigrateBeforeRuntimeUse();
        Reconnect_ShouldKeepTheGuidBindingWhenTheDriverRenamesTheButton();
        FriendlyNames_ShouldDescribeThePhysicalButtons();
        WinTabButtons_ShouldUseDriverReportedNames();
    }

    private static void WinTabButtons_ShouldUseDriverReportedNames()
    {
        // Wacom 驱动实测在 WinTab 通道上报小写按钮名（tip/barrel/barrel 2）。
        TestAssert.Equal(
            PenButtonAction.Eraser,
            PenButtonMapping.ResolveDefaultAction(
                PenButtonMapping.BuildWinTabButtonKey("barrel"),
                "barrel"),
            "WinTab 侧键1（barrel）必须命中默认临时橡皮擦。");
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction(
                PenButtonMapping.BuildWinTabButtonKey("barrel 2"),
                "barrel 2"),
            "WinTab 侧键2（barrel 2）必须命中默认选择/套索手势。");
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonMapping.ResolveDefaultAction(
                PenButtonMapping.BuildWinTabButtonKey("tip"),
                "tip"),
            "WinTab 笔尖位绝不能映射动作。");
        TestAssert.Equal(
            "wintab:barrel",
            PenButtonMapping.BuildWinTabButtonKey("barrel"),
            "键值由归一化驱动名生成，跨会话稳定。");
    }

    private static void DefaultActions_ShouldMatchTheExistingPenBehaviour()
    {
        TestAssert.Equal(
            PenButtonAction.Eraser,
            PenButtonMapping.ResolveDefaultAction("stylus-name:barrelbutton1", "Barrel Button 1"),
            "The lower side button must keep the long-press temporary eraser behaviour.");
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction("stylus-name:barrelbutton2", "Barrel Button 2"),
            "The upper side button must keep the selection/lasso gesture behaviour.");
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction("stylus-name:right", "Right Button"));
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonMapping.ResolveDefaultAction("stylus-name:tip", "Tip"),
            "The pen tip packet must never be treated as a mappable side button.");
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonMapping.ResolveDefaultAction("stylus-name:erasertip", "Eraser Tip"));
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonMapping.ResolveDefaultAction("stylus:unknown", null));
    }

    private static void VirtualMouseKeys_ShouldDefaultToTheSelectionGesture()
    {
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction(PenButtonMapping.RightClickKey, null));
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonMapping.ResolveDefaultAction(PenButtonMapping.MiddleClickKey, null));
    }

    private static void StylusButtonKeys_ShouldPreferTheStableGuid()
    {
        var guid = Guid.NewGuid();
        var first = PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button 1");
        var second = PenButtonMapping.BuildStylusButtonKey(guid, "Some Other Name");
        TestAssert.Equal(first, second, "A driver GUID must identify the button even if the reported name changes.");
        TestAssert.Equal(
            first,
            PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button 2"),
            "The GUID based key identifies the physical button, independent of the reported name.");
        TestAssert.True(
            PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button 2").Contains("barrelbutton2", StringComparison.Ordinal),
            "Without a GUID the normalised button name is used as the key.");
        TestAssert.Equal("barrelbutton2", PenButtonMapping.NormalizeButtonName("Barrel Button 2"));
    }

    private static void UserBinding_ShouldOverrideTheDefaultAction()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var key = PenButtonMapping.BuildStylusButtonKey(Guid.NewGuid(), "Barrel Button 2");

        TestAssert.Equal(PenButtonAction.SelectionGesture, settings.Resolve(key, "Barrel Button 2"));

        settings.Observe(key, "Barrel Button 2");
        var button = settings.Buttons.Single();
        TestAssert.True(button.IsDetected, "Pressing a button must mark it as detected.");

        button.Action = PenButtonAction.Undo;
        TestAssert.Equal(PenButtonAction.Undo, settings.Resolve(key, "Barrel Button 2"));
        TestAssert.True(button.IsCustomized, "A binding that differs from the default must be reported as customised.");
        TestAssert.Equal(button, settings.LastPressed);
    }

    private static void Export_ShouldOnlyContainCustomBindings()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Observe(PenButtonMapping.RightClickKey, null);
        TestAssert.Equal(0, settings.Export().Count);

        settings.LastPressed!.Action = PenButtonAction.None;
        var exported = settings.Export();
        TestAssert.Equal(1, exported.Count);
        TestAssert.Equal(PenButtonMapping.RightClickKey, exported[0].Key);
        TestAssert.Equal("None", exported[0].Action);
    }

    private static void ResetToDefaults_ShouldDropCustomBindings()
    {
        var saved = 0;
        var settings = new PenInputSettingsViewModel(() => saved++);
        settings.Observe(PenButtonMapping.MiddleClickKey, null);
        settings.LastPressed!.Action = PenButtonAction.Eraser;
        TestAssert.Equal(PenButtonAction.Eraser, settings.Resolve(PenButtonMapping.MiddleClickKey, null));

        settings.ResetToDefaults();

        TestAssert.Equal(PenButtonAction.SelectionGesture, settings.Resolve(PenButtonMapping.MiddleClickKey, null));
        TestAssert.Equal(0, settings.Export().Count);
        TestAssert.True(saved >= 2, "Every binding change and the reset must persist the settings file.");
    }

    private static void StoredBindings_ShouldRoundTripThroughTheSettingsStore()
    {
        var directory = Path.Combine(Path.GetTempPath(), "inkboard-pen-bindings-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "tool-settings.json");

        try
        {
            var store = new ToolSettingsStore(file);
            var key = PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button 2");
            store.Save(new ToolSettingsSnapshot
            {
                PenButtonBindings = new List<PenButtonBindingEntry>
                {
                    new() { Key = key, Name = "Barrel Button 2", Action = "Undo" },
                },
            });

            var reloaded = store.Load();
            TestAssert.True(reloaded is not null, "A saved settings file must be readable again.");
            TestAssert.Equal(1, reloaded!.PenButtonBindings.Count);

            var settings = new PenInputSettingsViewModel(() => { });
            settings.Import(reloaded.PenButtonBindings);
            TestAssert.Equal(PenButtonAction.Undo, settings.Resolve(key, "Barrel Button 2"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Reconnect_ShouldKeepTheGuidBindingWhenTheDriverRenamesTheButton()
    {
        var guid = Guid.NewGuid();
        var originalKey = PenButtonMapping.BuildStylusButtonKey(guid, "Barrel Button 1");
        var settings = new PenInputSettingsViewModel(() => { });
        settings.Import(new[]
        {
            new PenButtonBindingEntry
            {
                Key = originalKey,
                Name = "Barrel Button 1",
                Action = "Redo",
            },
        });

        // 设备重连后驱动可能改变原始名称，但 GUID 键必须继续命中同一个用户绑定。
        var reconnectedKey = PenButtonMapping.BuildStylusButtonKey(guid, "Side Switch 1");
        settings.Observe(reconnectedKey, "Side Switch 1");

        TestAssert.Equal(originalKey, reconnectedKey);
        TestAssert.Equal(
            PenButtonAction.Redo,
            settings.Resolve(reconnectedKey, "Side Switch 1"),
            "重新连接后 GUID 绑定必须继续生效，不能退回默认动作。");
    }

    private static void NumericLegacyActionJson_ShouldMigrateBeforeRuntimeUse()
    {
        var directory = Path.Combine(Path.GetTempPath(), "inkboard-pen-bindings-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "tool-settings.json");
        var key = PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button 2");

        try
        {
            File.WriteAllText(
                file,
                $$"""
                {
                  "PenButtonBindings": [
                    { "Key": "{{key}}", "Name": "Barrel Button 2", "Action": 5 }
                  ]
                }
                """);

            var snapshot = new ToolSettingsStore(file).Load();

            TestAssert.True(snapshot is not null, "Numeric legacy action values must be readable for migration.");
            TestAssert.Equal(PenButtonActionIds.Undo, snapshot!.PenButtonBindings.Single().ActionId);
            TestAssert.Equal(PenButtonBindingMigration.CurrentVersion, snapshot.PenButtonBindingsVersion);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void FriendlyNames_ShouldDescribeThePhysicalButtons()
    {
        TestAssert.Equal(
            "笔侧键 1（下）",
            PenButtonMapping.GetFriendlyName("stylus-name:barrelbutton1", "Barrel Button 1"));
        TestAssert.Equal(
            "笔侧键 2（上）",
            PenButtonMapping.GetFriendlyName("stylus-name:barrelbutton2", "Barrel Button 2"));
        TestAssert.True(
            PenButtonMapping.GetFriendlyName(PenButtonMapping.RightClickKey, null).Contains("右键", StringComparison.Ordinal),
            "The virtual right-click key must explain that the driver sends a mouse right click.");
        TestAssert.True(
            PenButtonMapping.GetTechnicalName("stylus-name:barrelbutton2", "Barrel Button 2")
                .Contains("Barrel Button 2", StringComparison.Ordinal),
            "The raw driver name should stay visible so users can match it with the vendor driver UI.");
    }
}
