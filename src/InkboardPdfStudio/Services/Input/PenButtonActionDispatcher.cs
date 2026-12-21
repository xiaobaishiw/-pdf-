using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Services.Input;

public enum PenButtonDispatchStatus
{
    Executed,
    IgnoredUnbound,
    IgnoredDisabled,
    InvalidAction,
    BlockedSettingsOpen,
    BlockedNoDocument,
    BlockedOutsideEditor,
    BlockedOutsideCanvas,
    BlockedBusy,
    CallbackMissing,
    IgnoredRepeat,
    IgnoredRelease,
    IgnoredDuplicate,
}

public sealed record PenButtonActionRequest(
    string Key,
    string? RawName,
    PenButtonAction Action,
    bool IsEditorContext,
    bool HasDocument,
    bool IsCanvasSource,
    bool IsCommentSource,
    bool IsGestureIdle,
    bool IsTipDown,
    bool IsExplicitlyDisabled,
    bool IsSettingsOpen,
    bool IsPromotedMouseEvent,
    string? ActionId = null,
    string? DeviceId = null,
    PenButtonPhase Phase = PenButtonPhase.Down);

public sealed class PenButtonActionCallbacks
{
    public Func<bool>? Undo { get; init; }
    public Func<bool>? Redo { get; init; }
    public Func<bool>? OpenToolSettings { get; init; }
    public Func<bool>? ToggleEraser { get; init; }
    public Func<EditorToolKind, bool>? BeginTemporaryTool { get; init; }
    public Func<EditorToolKind, bool>? EndTemporaryTool { get; init; }
    public Func<bool, bool>? BeginSelectionGesture { get; init; }
    public Func<bool>? EndSelectionGesture { get; init; }
    public Func<bool, bool>? OpenRightClick { get; init; }
    public Action<Exception>? OnError { get; init; }
}

public sealed record PenButtonDispatchResult(
    PenButtonAction Action,
    PenButtonDispatchStatus Status,
    string Message)
{
    public string ActionId { get; init; } = PenButtonActionRegistry.GetActionId(Action);
    public bool IsExecuted => Status == PenButtonDispatchStatus.Executed;
    public bool ShouldHandleInput => IsExecuted;
}

/// <summary>
/// The only runtime action execution point for tablet buttons.
/// The request may carry a legacy enum for compatibility, but dispatch always resolves
/// and validates the stable actionId through PenButtonActionRegistry first.
/// </summary>
public static class PenButtonActionDispatcher
{
    public static PenButtonDispatchResult Dispatch(
        PenButtonActionRequest request,
        PenButtonActionCallbacks callbacks)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(callbacks);

        var actionId = request.ActionId;
        if (string.IsNullOrWhiteSpace(actionId))
        {
            if (!Enum.IsDefined(request.Action) ||
                PenButtonActionRegistry.Options.All(option => option.LegacyAction != request.Action))
            {
                return Result(request, string.Empty, PenButtonDispatchStatus.InvalidAction,
                    $"无效动作：{request.Action}");
            }

            actionId = PenButtonActionRegistry.GetActionId(request.Action);
        }

        if (!PenButtonActionRegistry.TryGet(actionId, out var definition) || !definition.IsImplemented)
        {
            return Result(request, actionId, PenButtonDispatchStatus.InvalidAction,
                $"无效动作：{actionId ?? "<null>"}");
        }

        // Registry lookup is case-insensitive, but runtime branches use the
        // canonical id so migrated files and direct callers share one path.
        actionId = definition.ActionId;

        if (request.IsSettingsOpen)
        {
            return Result(request, actionId, PenButtonDispatchStatus.BlockedSettingsOpen,
                "设置面板正在识别按键，暂不执行功能。");
        }

        if (request.Phase is PenButtonPhase.Repeat or PenButtonPhase.Long)
        {
            return Result(request, actionId, PenButtonDispatchStatus.IgnoredRepeat,
                $"动作“{definition.Label}”只在按下沿执行，已忽略重复/长按事件。");
        }

        if (definition.IsEdgeTriggered && request.Phase == PenButtonPhase.Up)
        {
            return Result(request, actionId, PenButtonDispatchStatus.IgnoredRelease,
                $"动作“{definition.Label}”不需要在释放阶段执行。");
        }

        if (string.Equals(actionId, PenButtonActionIds.None, StringComparison.OrdinalIgnoreCase))
        {
            return request.IsExplicitlyDisabled
                ? Result(request, actionId, PenButtonDispatchStatus.IgnoredDisabled,
                    "该按键已设为“无操作”，事件已安全吞掉。")
                : Result(request, actionId, PenButtonDispatchStatus.IgnoredUnbound,
                    "该按键没有可用动作，保留原始事件。");
        }

        if (!request.IsEditorContext)
        {
            return Result(request, actionId, PenButtonDispatchStatus.BlockedOutsideEditor,
                "当前不在编辑器上下文中，动作未执行。");
        }

        if (request.Phase != PenButtonPhase.Up && !request.HasDocument)
        {
            return Result(request, actionId, PenButtonDispatchStatus.BlockedNoDocument,
                "当前没有打开的文档，动作未执行。");
        }

        if (request.Phase != PenButtonPhase.Up && !request.IsGestureIdle)
        {
            return Result(request, actionId, PenButtonDispatchStatus.BlockedBusy,
                "已有画布手势进行中，为避免冲突本次按键不执行。");
        }

        switch (actionId)
        {
            case PenButtonActionIds.Undo:
                return Invoke(request, actionId, callbacks.Undo, "撤销", callbacks.OnError);

            case PenButtonActionIds.Redo:
                return Invoke(request, actionId, callbacks.Redo, "重做", callbacks.OnError);

            case PenButtonActionIds.OpenToolSettings:
                return Invoke(request, actionId, callbacks.OpenToolSettings, "打开当前工具设置", callbacks.OnError);

            case PenButtonActionIds.ToggleEraser:
                return Invoke(request, actionId, callbacks.ToggleEraser, "切换橡皮擦", callbacks.OnError);

            case PenButtonActionIds.RightClick:
                if (!request.IsCanvasSource && !request.IsCommentSource)
                {
                    return Result(request, actionId, PenButtonDispatchStatus.BlockedOutsideCanvas,
                        "鼠标右键只在画布或批注上执行。");
                }

                return Invoke(
                    request,
                    actionId,
                    () => callbacks.OpenRightClick?.Invoke(request.IsPromotedMouseEvent) == true,
                    "鼠标右键",
                    callbacks.OnError);

            case PenButtonActionIds.TemporaryEraser:
            case PenButtonActionIds.TemporarySelect:
            case PenButtonActionIds.TemporaryLasso:
                if (request.Phase != PenButtonPhase.Up &&
                    (!request.IsCanvasSource || request.IsCommentSource))
                {
                    return Result(request, actionId, PenButtonDispatchStatus.BlockedOutsideCanvas,
                        "临时工具只在画布上执行。");
                }

                var temporaryTool = PenButtonActionRegistry.GetTemporaryTool(actionId);
                return temporaryTool is null
                    ? Result(request, actionId, PenButtonDispatchStatus.InvalidAction,
                        $"未实现的动作分支：{actionId}")
                    : Invoke(
                        request,
                        actionId,
                         request.Phase == PenButtonPhase.Up
                             ? () => callbacks.EndTemporaryTool?.Invoke(temporaryTool.Value) == true
                             : () => callbacks.BeginTemporaryTool?.Invoke(temporaryTool.Value) == true,
                        definition.Label,
                        callbacks.OnError);

            case PenButtonActionIds.SelectionGesture:
                if (request.Phase != PenButtonPhase.Up &&
                    (!request.IsCanvasSource || request.IsCommentSource))
                {
                    return Result(request, actionId, PenButtonDispatchStatus.BlockedOutsideCanvas,
                        "选择/套索手势只在画布上执行。");
                }

                return request.Phase == PenButtonPhase.Up
                    ? Invoke(
                        request,
                        actionId,
                        () => callbacks.EndSelectionGesture?.Invoke() == true,
                        definition.Label,
                        callbacks.OnError)
                    : Invoke(
                        request,
                        actionId,
                        () => callbacks.BeginSelectionGesture?.Invoke(request.IsTipDown) == true,
                        definition.Label,
                        callbacks.OnError);

            default:
                return Result(request, actionId, PenButtonDispatchStatus.InvalidAction,
                    $"未实现的动作分支：{actionId}");
        }
    }

    private static PenButtonDispatchResult Invoke(
        PenButtonActionRequest request,
        string actionId,
        Func<bool>? callback,
        string label,
        Action<Exception>? onError)
    {
        if (callback is null)
        {
            return Result(request, actionId, PenButtonDispatchStatus.CallbackMissing,
                $"“{label}”没有可用执行回调。");
        }

        bool executed;
        try
        {
            executed = callback();
        }
        catch (Exception exception)
        {
            onError?.Invoke(exception);
            return Result(request, actionId, PenButtonDispatchStatus.CallbackMissing,
                $"“{label}”执行失败，原始按键状态已保留。");
        }

        return executed
            ? Result(request, actionId, PenButtonDispatchStatus.Executed, $"已执行：{label}")
            : Result(request, actionId, PenButtonDispatchStatus.CallbackMissing,
                $"“{label}”被目标拒绝执行。");
    }

    private static PenButtonDispatchResult Result(
        PenButtonActionRequest request,
        string actionId,
        PenButtonDispatchStatus status,
        string message)
        => new(PenButtonActionRegistry.GetLegacyAction(actionId), status, message)
        {
            ActionId = actionId,
        };
}
