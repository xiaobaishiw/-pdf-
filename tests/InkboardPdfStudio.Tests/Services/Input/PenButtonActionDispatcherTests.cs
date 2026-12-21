using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonActionDispatcherTests
{
    public static void Run()
    {
        EverySelectableAction_ShouldReachAnExecutingCallback();
        InvalidUnboundAndDisabledActions_ShouldBeExplicit();
        ContextAndCallbackFailures_ShouldNotReportSuccess();
        CanonicalActionIds_ShouldDispatchAndEdgeActionsShouldIgnoreRepeats();
        HoldActions_ShouldIgnoreRepeatAndLongPhases();
        ConfiguredActionId_ShouldReachTheRealHandler();
        ReleasePhase_ShouldCallReleaseHandlersOnlyOnce();
        ConfigurationReload_ShouldClearRemovedAndInvalidBindings();
        ExecutionResult_ShouldUpdateTheSettingsFeedback();
    }

    private static void EverySelectableAction_ShouldReachAnExecutingCallback()
    {
        foreach (var option in PenButtonMapping.Options.Where(option => option.Action != PenButtonAction.None))
        {
            var temporaryTools = new List<EditorToolKind>();
            var selectionTips = new List<bool>();
            var rightClickModes = new List<bool>();
            var undoCount = 0;
            var redoCount = 0;
            var settingsOpened = 0;
            var toggles = 0;

            var callbacks = new PenButtonActionCallbacks
            {
                ToggleEraser = () => ++toggles == 1,
                OpenToolSettings = () =>
                {
                    settingsOpened++;
                    return true;
                },
                Undo = () =>
                {
                    undoCount++;
                    return true;
                },
                Redo = () =>
                {
                    redoCount++;
                    return true;
                },
                BeginTemporaryTool = tool =>
                {
                    temporaryTools.Add(tool);
                    return true;
                },
                BeginSelectionGesture = tip =>
                {
                    selectionTips.Add(tip);
                    return true;
                },
                OpenRightClick = native =>
                {
                    rightClickModes.Add(native);
                    return true;
                },
            };

            var result = PenButtonActionDispatcher.Dispatch(
                CreateRequest(option.Action),
                callbacks);

            TestAssert.True(
                result.IsExecuted,
                $"下拉框动作 {option.Label} 必须真正调用执行回调；实际状态={result.Status}，{result.Message}");
            TestAssert.Equal(PenButtonDispatchStatus.Executed, result.Status);

            switch (option.Action)
            {
                case PenButtonAction.Undo:
                    TestAssert.Equal(1, undoCount);
                    break;
                case PenButtonAction.Redo:
                    TestAssert.Equal(1, redoCount);
                    break;
                case PenButtonAction.ToggleEraser:
                    TestAssert.Equal(1, toggles);
                    var up = PenButtonActionDispatcher.Dispatch(
                        CreateRequest(option.Action) with { Phase = PenButtonPhase.Up }, callbacks);
                    TestAssert.Equal(PenButtonDispatchStatus.IgnoredRelease, up.Status);
                    TestAssert.Equal(1, toggles);
                    break;
                case PenButtonAction.OpenToolSettings:
                    TestAssert.Equal(1, settingsOpened);
                    break;
                case PenButtonAction.Eraser:
                    TestAssert.Equal(EditorToolKind.Eraser, temporaryTools.Single());
                    break;
                case PenButtonAction.Select:
                    TestAssert.Equal(EditorToolKind.Select, temporaryTools.Single());
                    break;
                case PenButtonAction.Lasso:
                    TestAssert.Equal(EditorToolKind.Lasso, temporaryTools.Single());
                    break;
                case PenButtonAction.SelectionGesture:
                    TestAssert.True(selectionTips.Single());
                    break;
                case PenButtonAction.RightClick:
                    TestAssert.True(rightClickModes.Single());
                    break;
            }
        }
    }

    private static void InvalidUnboundAndDisabledActions_ShouldBeExplicit()
    {
        var invalid = PenButtonActionDispatcher.Dispatch(
            CreateRequest((PenButtonAction)999),
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.InvalidAction, invalid.Status);

        var unbound = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.None) with { IsExplicitlyDisabled = false },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredUnbound, unbound.Status);

        var disabled = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.None) with { IsExplicitlyDisabled = true },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredDisabled, disabled.Status);
    }

    private static void ContextAndCallbackFailures_ShouldNotReportSuccess()
    {
        var settingsOpen = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { IsSettingsOpen = true },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.BlockedSettingsOpen, settingsOpen.Status);

        var noDocument = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { HasDocument = false },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.BlockedNoDocument, noDocument.Status);

        var outsideEditor = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { IsEditorContext = false },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.BlockedOutsideEditor, outsideEditor.Status);

        var outsideCanvas = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Eraser) with { IsCanvasSource = false },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.BlockedOutsideCanvas, outsideCanvas.Status);

        var busy = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Redo) with { IsGestureIdle = false },
            CompleteCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.BlockedBusy, busy.Status);

        var missing = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo),
            new PenButtonActionCallbacks());
        TestAssert.Equal(PenButtonDispatchStatus.CallbackMissing, missing.Status);

        var loggedExceptions = new List<Exception>();
        var failed = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.RightClick),
            new PenButtonActionCallbacks
            {
                OpenRightClick = _ => throw new InvalidOperationException("menu failure"),
                OnError = loggedExceptions.Add,
            });
        TestAssert.Equal(PenButtonDispatchStatus.CallbackMissing, failed.Status);
        TestAssert.Equal(1, loggedExceptions.Count);
        TestAssert.True(loggedExceptions[0] is InvalidOperationException);
    }

    private static void CanonicalActionIds_ShouldDispatchAndEdgeActionsShouldIgnoreRepeats()
    {
        var undoCount = 0;
        var callbacks = new PenButtonActionCallbacks
        {
            Undo = () =>
            {
                undoCount++;
                return true;
            },
        };

        var canonicalized = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { ActionId = "EDITOR.HISTORY.UNDO" },
            callbacks);
        TestAssert.Equal(PenButtonDispatchStatus.Executed, canonicalized.Status);
        TestAssert.Equal(PenButtonActionIds.Undo, canonicalized.ActionId);
        TestAssert.Equal(1, undoCount);

        var repeated = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { Phase = PenButtonPhase.Repeat },
            callbacks);
        var longPress = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { Phase = PenButtonPhase.Long },
            callbacks);
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredRepeat, repeated.Status);
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredRepeat, longPress.Status);
        TestAssert.Equal(1, undoCount);
    }

    private static void HoldActions_ShouldIgnoreRepeatAndLongPhases()
    {
        var beginCount = 0;
        var callbacks = new PenButtonActionCallbacks
        {
            Undo = () => true,
            Redo = () => true,
            BeginTemporaryTool = _ =>
            {
                beginCount++;
                return true;
            },
            BeginSelectionGesture = _ => true,
            OpenRightClick = _ => true,
        };

        var repeated = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Eraser) with { Phase = PenButtonPhase.Repeat },
            callbacks);
        var longPress = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Eraser) with { Phase = PenButtonPhase.Long },
            callbacks);

        TestAssert.Equal(PenButtonDispatchStatus.IgnoredRepeat, repeated.Status);
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredRepeat, longPress.Status);
        TestAssert.Equal(0, beginCount, "Hold actions must not re-enter their begin handler.");
    }

    private static void ConfiguredActionId_ShouldReachTheRealHandler()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var key = PenButtonMapping.BuildStylusButtonKey(null, "Barrel Button 1");
        settings.Observe(key, "Barrel Button 1");
        settings.Buttons.Single().ActionId = PenButtonActionIds.Undo;

        var invoked = 0;
        var result = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.None) with
            {
                ActionId = settings.ResolveActionId(key, "Barrel Button 1"),
            },
            new PenButtonActionCallbacks
            {
                Undo = () =>
                {
                    invoked++;
                    return true;
                },
            });

        TestAssert.Equal(PenButtonActionIds.Undo, settings.ResolveActionId(key, "Barrel Button 1"));
        TestAssert.Equal(PenButtonDispatchStatus.Executed, result.Status);
        TestAssert.Equal(1, invoked);
    }

    private static void ReleasePhase_ShouldCallReleaseHandlersOnlyOnce()
    {
        var endedTools = new List<EditorToolKind>();
        var endedGestures = 0;
        var callbacks = new PenButtonActionCallbacks
        {
            EndTemporaryTool = tool =>
            {
                endedTools.Add(tool);
                return true;
            },
            EndSelectionGesture = () =>
            {
                endedGestures++;
                return true;
            },
        };

        var lassoRelease = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Lasso) with { Phase = PenButtonPhase.Up },
            callbacks);
        var gestureRelease = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.SelectionGesture) with { Phase = PenButtonPhase.Up },
            callbacks);
        var undoRelease = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo) with { Phase = PenButtonPhase.Up },
            callbacks);

        TestAssert.Equal(PenButtonDispatchStatus.Executed, lassoRelease.Status);
        TestAssert.Equal(EditorToolKind.Lasso, endedTools.Single());
        TestAssert.Equal(PenButtonDispatchStatus.Executed, gestureRelease.Status);
        TestAssert.Equal(1, endedGestures);
        TestAssert.Equal(PenButtonDispatchStatus.IgnoredRelease, undoRelease.Status);
    }

    private static void ConfigurationReload_ShouldClearRemovedAndInvalidBindings()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var key = PenButtonMapping.BuildStylusButtonKey(Guid.NewGuid(), "Barrel Button 2");

        settings.Import(new[]
        {
            new PenButtonBindingEntry { Key = key, Name = "Barrel Button 2", Action = "Undo" },
        });
        TestAssert.Equal(PenButtonAction.Undo, settings.Resolve(key, "Barrel Button 2"));

        settings.Import(Array.Empty<PenButtonBindingEntry>());
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            settings.Resolve(key, "Barrel Button 2"),
            "配置重载时磁盘上已删除的绑定不能继续残留在内存中。");

        settings.Import(new[]
        {
            new PenButtonBindingEntry { Key = key, Name = "Barrel Button 2", Action = "Teleport" },
        });
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            settings.Resolve(key, "Barrel Button 2"),
            "无效 action 必须回退默认值并记录日志，不能静默变成用户选择的无操作。");

        settings.Import(new[]
        {
            new PenButtonBindingEntry { Key = key, Name = "Barrel Button 2", Action = "Undo" },
            new PenButtonBindingEntry { Key = key, Name = "Barrel Button 2", Action = "Redo" },
        });
        TestAssert.Equal(
            PenButtonAction.Undo,
            settings.Resolve(key, "Barrel Button 2"),
            "重复 key 的后续冲突项应被忽略并记录日志，第一个有效绑定保持生效。");
    }

    private static void ExecutionResult_ShouldUpdateTheSettingsFeedback()
    {
        var settings = new PenInputSettingsViewModel(() => { });
        var key = PenButtonMapping.RightClickKey;
        settings.Observe(key, null);

        var result = PenButtonActionDispatcher.Dispatch(
            CreateRequest(PenButtonAction.Undo),
            CompleteCallbacks());
        settings.RecordExecution(key, result);

        TestAssert.True(
            settings.LastExecutionDisplayText.Contains("已执行", StringComparison.Ordinal),
            "执行结果必须反馈到设置面板，不能只写入配置文本。");
        TestAssert.Equal(settings.Buttons.Single(), settings.LastPressed);
    }

    private static PenButtonActionRequest CreateRequest(PenButtonAction action)
        => new(
            "stylus:test",
            "Barrel Button 1",
            action,
            IsEditorContext: true,
            HasDocument: true,
            IsCanvasSource: action is PenButtonAction.RightClick
                or PenButtonAction.Eraser
                or PenButtonAction.Select
                or PenButtonAction.Lasso
                or PenButtonAction.SelectionGesture,
            IsCommentSource: false,
            IsGestureIdle: true,
            IsTipDown: action == PenButtonAction.SelectionGesture,
            IsExplicitlyDisabled: false,
            IsSettingsOpen: false,
            IsPromotedMouseEvent: action == PenButtonAction.RightClick);

    private static PenButtonActionCallbacks CompleteCallbacks()
        => new()
        {
            Undo = () => true,
            Redo = () => true,
            BeginTemporaryTool = _ => true,
            BeginSelectionGesture = _ => true,
            OpenRightClick = _ => true,
        };
}
