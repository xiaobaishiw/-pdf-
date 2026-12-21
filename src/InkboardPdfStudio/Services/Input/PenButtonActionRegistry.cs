using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Services.Input;

/// <summary>
/// Stable identifiers used by the tablet-button binding file and the runtime dispatcher.
/// Display text and the legacy enum are deliberately not used as the runtime identity.
/// </summary>
public static class PenButtonActionIds
{
    public const string None = "pen.none";
    public const string TemporaryEraser = "pen.tool.eraser.temporary";
    public const string TemporarySelect = "pen.tool.select.temporary";
    public const string TemporaryLasso = "pen.tool.lasso.temporary";
    public const string SelectionGesture = "pen.selection.gesture";
    public const string Undo = "editor.history.undo";
    public const string Redo = "editor.history.redo";
    public const string RightClick = "editor.context.right-click";
    public const string OpenToolSettings = "pen.settings.open";
    public const string ToggleEraser = "pen.tool.eraser.toggle";
}

public sealed record PenButtonActionDefinition(
    string ActionId,
    string Label,
    string Hint,
    bool IsImplemented,
    bool IsEdgeTriggered,
    PenButtonAction LegacyAction);

/// <summary>
/// Single source of truth for selectable tablet-button actions.
/// Every item exposed to the settings UI has a stable actionId and a real dispatcher branch.
/// </summary>
public static class PenButtonActionRegistry
{
    private static readonly IReadOnlyList<PenButtonActionDefinition> Definitions = new[]
    {
        new PenButtonActionDefinition(PenButtonActionIds.None, "无操作", "按下该按键时不执行任何功能。", true, true, PenButtonAction.None),
        new PenButtonActionDefinition(PenButtonActionIds.TemporaryEraser, "临时橡皮擦", "按住该按键时切换为橡皮擦，落笔即擦除，放开恢复原工具。", true, false, PenButtonAction.Eraser),
        new PenButtonActionDefinition(PenButtonActionIds.TemporarySelect, "临时选择", "按住该按键时切换为选择工具，放开恢复原工具。", true, false, PenButtonAction.Select),
        new PenButtonActionDefinition(PenButtonActionIds.TemporaryLasso, "临时套索", "按住该按键时切换为套索工具，放开恢复原工具。", true, false, PenButtonAction.Lasso),
        new PenButtonActionDefinition(PenButtonActionIds.SelectionGesture, "选择/套索手势（默认）", "按住该按键并落笔时进入选择/套索手势。", true, false, PenButtonAction.SelectionGesture),
        new PenButtonActionDefinition(PenButtonActionIds.Undo, "撤销", "按下该按键时撤销一次。", true, true, PenButtonAction.Undo),
        new PenButtonActionDefinition(PenButtonActionIds.Redo, "重做", "按下该按键时重做一次。", true, true, PenButtonAction.Redo),
        new PenButtonActionDefinition(PenButtonActionIds.RightClick, "等同鼠标右键", "在画布上等同于按下鼠标右键；在批注气泡上打开右键菜单。", true, true, PenButtonAction.RightClick),
        new PenButtonActionDefinition(PenButtonActionIds.OpenToolSettings, "打开当前工具设置", "在笔的当前悬停位置打开当前工具设置；可绑定给 Voidlink 轻捏映射的笔按键。", true, true, PenButtonAction.OpenToolSettings),
        new PenButtonActionDefinition(PenButtonActionIds.ToggleEraser, "切换橡皮擦", "每次按下切换一次，松开后保留。可用于双击手势转发的独立笔按钮。", true, true, PenButtonAction.ToggleEraser),
    };

    private static readonly IReadOnlyDictionary<string, PenButtonActionDefinition> DefinitionsById =
        Definitions.ToDictionary(definition => definition.ActionId, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<PenButtonAction, string> LegacyIds =
        Definitions.ToDictionary(definition => definition.LegacyAction, definition => definition.ActionId);

    public static IReadOnlyList<PenButtonActionDefinition> Options => Definitions;

    public static bool TryGet(string? actionId, out PenButtonActionDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(actionId) && DefinitionsById.TryGetValue(actionId.Trim(), out definition!))
        {
            return true;
        }

        definition = null!;
        return false;
    }

    public static bool IsImplemented(string? actionId)
        => TryGet(actionId, out var definition) && definition.IsImplemented;

    public static string GetActionId(PenButtonAction action)
        => LegacyIds.TryGetValue(action, out var actionId) ? actionId : PenButtonActionIds.None;

    public static PenButtonAction GetLegacyAction(string? actionId)
        => TryGet(actionId, out var definition) ? definition.LegacyAction : PenButtonAction.None;

    /// <summary>
    /// Converts old enum names, old numeric enum values and old display text to a stable id.
    /// This method is for configuration migration only; runtime dispatch uses actionId.
    /// </summary>
    public static bool TryMigrateActionId(string? value, out string actionId)
    {
        if (TryGet(value, out var registeredDefinition))
        {
            actionId = registeredDefinition.ActionId;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(value) &&
            Enum.TryParse<PenButtonAction>(value.Trim(), ignoreCase: true, out var legacyAction) &&
            Enum.IsDefined(legacyAction) &&
            LegacyIds.TryGetValue(legacyAction, out actionId!))
        {
            return true;
        }

        if (int.TryParse(value, out var legacyValue) &&
            Enum.IsDefined(typeof(PenButtonAction), legacyValue) &&
            LegacyIds.TryGetValue((PenButtonAction)legacyValue, out actionId!))
        {
            return true;
        }

        var matchingLabel = Definitions.FirstOrDefault(definition =>
            string.Equals(definition.Label, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (matchingLabel is not null)
        {
            actionId = matchingLabel.ActionId;
            return true;
        }

        actionId = PenButtonActionIds.None;
        return false;
    }

    public static string GetLabel(string? actionId)
        => TryGet(actionId, out var definition) ? definition.Label : actionId ?? string.Empty;

    public static string GetHint(string? actionId)
        => TryGet(actionId, out var definition) ? definition.Hint : string.Empty;

    public static EditorToolKind? GetTemporaryTool(string? actionId)
        => actionId switch
        {
            PenButtonActionIds.TemporaryEraser => EditorToolKind.Eraser,
            PenButtonActionIds.TemporarySelect => EditorToolKind.Select,
            PenButtonActionIds.TemporaryLasso => EditorToolKind.Lasso,
            _ => null,
        };
}

