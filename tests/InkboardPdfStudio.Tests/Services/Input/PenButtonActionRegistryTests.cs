using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonActionRegistryTests
{
    public static void Run()
    {
        RegistryOptions_ShouldExposeStableIdsAndImplementedHandlers();
        LegacyValues_ShouldMigrateToActionIds();
        BindingMigration_ShouldNormalizeScopeAndRejectConflicts();
        RuntimeEvent_ShouldResolveDeviceBindingBeforeGlobalBinding();
    }

    private static void RegistryOptions_ShouldExposeStableIdsAndImplementedHandlers()
    {
        var options = PenButtonActionRegistry.Options;
        TestAssert.Equal(options.Count, options.Select(option => option.ActionId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        TestAssert.True(options.All(option => option.IsImplemented), "Every visible option must have an implementation.");
        TestAssert.True(options.All(option => PenButtonActionRegistry.TryGet(option.ActionId, out _)));
    }

    private static void LegacyValues_ShouldMigrateToActionIds()
    {
        TestAssert.True(PenButtonActionRegistry.TryMigrateActionId("Undo", out var enumName));
        TestAssert.Equal(PenButtonActionIds.Undo, enumName);
        TestAssert.True(PenButtonActionRegistry.TryMigrateActionId("5", out var numericValue));
        TestAssert.Equal(PenButtonActionIds.Undo, numericValue);
        TestAssert.True(PenButtonActionRegistry.TryMigrateActionId("撤销", out var displayText));
        TestAssert.Equal(PenButtonActionIds.Undo, displayText);
    }

    private static void BindingMigration_ShouldNormalizeScopeAndRejectConflicts()
    {
        var messages = new List<string>();
        var normalized = PenButtonBindingMigration.NormalizeForRuntime(
            new[]
            {
                new PenButtonBindingEntry { Key = "stylus-name:barrelbutton1", Action = "Undo" },
                new PenButtonBindingEntry { Key = "stylus-name:barrelbutton1", ActionId = PenButtonActionIds.Redo },
                new PenButtonBindingEntry { Key = "stylus-name:barrelbutton2", Action = "not-real" },
            },
            messages.Add);

        TestAssert.Equal(1, normalized.Count);
        TestAssert.Equal(PenButtonActionIds.Undo, normalized[0].ActionId);
        TestAssert.Equal(PenButtonBindingIdentity.GlobalScope, normalized[0].Scope);
        TestAssert.Equal(PenButtonBindingIdentity.AnyDevice, normalized[0].DeviceId);
        TestAssert.True(messages.Count >= 2, "Invalid and duplicate bindings must be observable.");
    }

    private static void RuntimeEvent_ShouldResolveDeviceBindingBeforeGlobalBinding()
    {
        var settings = new InkboardPdfStudio.ViewModels.PenInputSettingsViewModel(() => { });
        var buttonId = "stylus-name:barrelbutton1";
        settings.Import(new[]
        {
            new PenButtonBindingEntry
            {
                Scope = "global",
                DeviceId = "*",
                ButtonId = buttonId,
                ActionId = PenButtonActionIds.Undo,
            },
            new PenButtonBindingEntry
            {
                Scope = "global",
                DeviceId = "tablet:7:demo",
                ButtonId = buttonId,
                ActionId = PenButtonActionIds.Redo,
            },
        });

        var input = PenButtonInputService.CreateStylusButtonEvent(
            buttonId,
            "Barrel Button 1",
            PenButtonPhase.Down,
            "tablet:7:demo");
        TestAssert.Equal(PenButtonActionIds.Redo, settings.ResolveActionId(input.ButtonId, input.RawName, input.DeviceId));
        TestAssert.Equal(PenButtonActionIds.Undo, settings.ResolveActionId(input.ButtonId, input.RawName, "tablet:8:other"));
    }
}