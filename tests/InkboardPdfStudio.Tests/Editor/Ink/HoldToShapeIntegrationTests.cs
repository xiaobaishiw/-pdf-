using System.IO;
using System.Xml.Linq;

namespace InkboardPdfStudio.Tests.Editor.Ink;

/// <summary>
/// “停顿成形”的接入契约测试。纯几何与状态机由
/// HoldToShapeRecognizerTests / HoldToShapeGestureControllerTests 覆盖，
/// 这里只锁定跨模块的接线与安全边界，防止后续改动把功能悄悄打开或破坏隔离。
/// </summary>
public static class HoldToShapeIntegrationTests
{
    public static void Run()
    {
        Feature_ShouldDefaultOffAndClampTheDwellWindow();
        HandwritingLayer_ShouldExposeTheSessionApiAndANonHittablePreview();
        Workspaces_ShouldBindBothSettingsToTheHandwritingLayer();
        ToolSettingsPopover_ShouldExposeTheGlobalSwitchAndDwellSlider();
        EditorLayout_ShouldFinalizeTheSessionBeforeConflictingGestures();
        Persistence_ShouldFinalizeTheSessionBeforeSaveRecoveryAndClose();
        SessionOwnership_MustNotHideEventsFromEditorLayout();
        EraserActivation_MustFinalizeTheSession();
        StaleEraserGesture_MustBeClearedOnToolChange();
        GhostInk_MustBeStructurallyImpossible();
        PenTailEraser_MustNeverBeTreatedAsWriting();
        OldShapingImplementation_ShouldStayRemoved();
    }

    /// <summary>
    /// 真实回归：长按笔尾橡皮擦（倒置笔尖）时“擦除和书写同时激活”。
    /// 笔尾橡皮擦不走任何按钮/快捷键入口，WPF 由 InkCanvas.EditingModeInverted
    /// 原生擦除；会话必须识别 Inverted 输入并拒绝，中途倒笔要立刻丢弃会话。
    /// 另有不依赖驱动上报的兜底信号：会话期间集合被删笔 → 判定为擦除。
    /// </summary>
    private static void PenTailEraser_MustNeverBeTreatedAsWriting()
    {
        var layerSource = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        // 落笔即拒绝：倒置笔尖永远不开成形会话。
        TestAssert.True(
            ExtractMethod(layerSource, "private bool TryBeginHoldToShapeSession").Contains(
                "device.Inverted", StringComparison.Ordinal),
            "The session must refuse inverted (pen-tail eraser) input at tip-down.");

        // 书写中途倒笔：丢弃会话，原生擦除继续。
        var packet = ExtractMethod(layerSource, "private void ProcessHoldToShapePacket");
        TestAssert.True(
            packet.Contains("Inverted: true", StringComparison.Ordinal) &&
            packet.Contains("discardInFlightInk: true", StringComparison.Ordinal),
            "Flipping to the pen-tail eraser mid-stroke must discard the session immediately.");

        // 采样与抬笔提交同样不认倒置数据。
        TestAssert.True(
            ExtractMethod(layerSource, "private void AddHoldToShapeSamples").Contains(
                "Inverted: true", StringComparison.Ordinal),
            "Inverted packets must never enter the sample buffer.");
        TestAssert.True(
            ExtractMethod(layerSource, "private void HandwritingLayer_PreviewStylusUp").Contains(
                "discardInFlightInk: e.StylusDevice?.Inverted == true", StringComparison.Ordinal),
            "An inverted tip-up must never commit the erase path as a stroke.");

        // 兜底信号：会话期间集合删笔 = 原生橡皮在工作。
        var collectionChanged = ExtractMethod(layerSource, "private void Strokes_CollectionChanged");
        TestAssert.True(
            collectionChanged.Contains("NotifyCollectionChangedAction.Remove", StringComparison.Ordinal) &&
            collectionChanged.Contains("HasActiveHoldToShapeSession", StringComparison.Ordinal),
            "Stroke removals during a session must be treated as native erasing and kill the session.");
    }

    /// <summary>
    /// 真实回归：按住笔快捷键擦除时“边擦边写”，多余笔迹跟着擦除路径走。
    /// 四层防线必须同时存在：采样闸门、原生 StrokeCollected 防火墙、
    /// 擦除意图丢弃（不做安全提交）、抬笔前禁止 EditingMode 切回 Ink。
    /// </summary>
    private static void GhostInk_MustBeStructurallyImpossible()
    {
        var layerSource = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        // (1) 采样闸门：抑制/擦除窗口内既不收点也不重画预览。
        TestAssert.True(
            layerSource.Contains("private bool CanContinueHoldToShapeSampling()", StringComparison.Ordinal),
            "Sampling must be gated by an explicit predicate.");
        TestAssert.True(
            ExtractMethod(layerSource, "private void AddHoldToShapeSamples").Contains("CanContinueHoldToShapeSampling()", StringComparison.Ordinal) &&
            ExtractMethod(layerSource, "private void ProcessHoldToShapePacket").Contains("CanContinueHoldToShapeSampling()", StringComparison.Ordinal),
            "Both sampling entry points must refuse packets during eraser/suppressed windows.");
        var samplingGate = ExtractMethod(layerSource, "private bool CanContinueHoldToShapeSampling");
        TestAssert.True(
            samplingGate.Contains("IsAnyEraserGestureActive", StringComparison.Ordinal) &&
            samplingGate.Contains("HoldToShapeGestureState.CapturingRaw", StringComparison.Ordinal),
            "The sampling gate must reject every eraser gesture and every non-capturing state.");

        // (2) 原生防火墙：窗口内 InkCanvas 提交的任何 Stroke 都是幻影，必须撤掉且不进历史。
        var collected = ExtractMethod(layerSource, "private void InkSurface_StrokeCollected");
        TestAssert.True(
            collected.Contains("_suppressNativeStrokeCommit", StringComparison.Ordinal) &&
            collected.Contains("RemoveGhostNativeStroke", StringComparison.Ordinal),
            "StrokeCollected must remove any native stroke committed inside a session/eraser window.");
        TestAssert.True(
            ExtractMethod(layerSource, "private void RemoveGhostNativeStroke").Contains(
                "HandwritingStrokeHistorySuppression.Begin", StringComparison.Ordinal),
            "Removing a ghost stroke must not pollute undo history.");
        TestAssert.True(
            ExtractMethod(layerSource, "private bool TryBeginHoldToShapeSession").Contains(
                "SuppressNativeStrokeCommit()", StringComparison.Ordinal),
            "Session start must latch the native-stroke firewall.");

        // (3) 擦除意图丢弃：不许把半截笔迹“安全提交”出去。
        TestAssert.True(
            ExtractMethod(layerSource, "public bool FinalizeActiveHoldToShapeSession").Contains(
                "!discardInFlightInk", StringComparison.Ordinal),
            "The finalization entry must support discarding the in-flight stroke for eraser intents.");
        TestAssert.True(
            ExtractMethod(layerSource, "public void BeginEraserGesture").Contains("discardInFlightInk: true", StringComparison.Ordinal) &&
            ExtractMethod(layerSource, "public void BeginStylusEraserGesture").Contains("discardInFlightInk: true", StringComparison.Ordinal),
            "Every layer-level eraser entry must discard the in-flight stroke instead of committing it.");

        // (4) 抬笔前禁止切回 Ink：抑制窗口内模式恒为 None/Erase，杜绝实时幽灵笔迹。
        var inputState = ExtractMethod(layerSource, "private void ApplyInputState");
        TestAssert.True(
            inputState.Contains("if (_suppressNativeStrokeCommit)", StringComparison.Ordinal) &&
            inputState.IndexOf("if (_suppressNativeStrokeCommit)", StringComparison.Ordinal) <
            inputState.IndexOf("if (_isNativeStrokeActive)", StringComparison.Ordinal),
            "The suppression window must block native Ink mode before any deferral.");
        TestAssert.True(
            ExtractMethod(layerSource, "private void ReleaseNativeStrokeSuppression").Contains(
                "ApplyInputState()", StringComparison.Ordinal),
            "Releasing the firewall must restore the native mode, otherwise the pen would stop writing.");

        // EditorLayout：落笔中途的工具恢复必须推迟到抬笔。
        var editorSource = ReadSource("src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs");
        var move = ExtractMethod(editorSource, "private void WorkspaceHost_PreviewStylusMove");
        TestAssert.True(
            move.Contains("RestoreStylusButtonToolAfterTip()", StringComparison.Ordinal) &&
            !move.Contains("RestoreStylusButtonTool();", StringComparison.Ordinal),
            "Mid-drag tool restore must be deferred until tip-up; restoring to Ink while the tip is down lets InkCanvas ink along the eraser path.");
        TestAssert.True(
            ExtractMethod(editorSource, "private void RestoreStylusButtonToolAfterTip").Contains(
                "_restoreStylusToolAfterTipUp = true", StringComparison.Ordinal),
            "Deferred restore must latch until tip-up.");
    }

    /// <summary>
    /// 真实回归：切到橡皮擦时会话若不收尾，擦除轨迹会继续被采样，
    /// 松手被当成一笔写进文档——表现为“擦除的同时又写了一笔”。
    /// 激活橡皮擦有三条入口，外加 IsTemporaryEraserActive 不走 OnInputStateChanged，
    /// 因此必须逐个锁死。
    /// </summary>
    private static void EraserActivation_MustFinalizeTheSession()
    {
        var layerSource = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        // IsTemporaryEraserActive 历史走 OnTipHighlightPropertyChanged，不经过 OnInputStateChanged，
        // 所以会话收尾必须挂在它自己的回调上，否则任何绕过 EditorLayout 的激活路径都会漏网。
        TestAssert.True(
            layerSource.Contains("new PropertyMetadata(false, OnTemporaryEraserStateChanged)", StringComparison.Ordinal),
            "IsTemporaryEraserActive must own a callback that finalizes the session.");
        var callback = ExtractMethod(layerSource, "private static void OnTemporaryEraserStateChanged");
        TestAssert.True(
            callback.Contains("FinalizeActiveHoldToShapeSession", StringComparison.Ordinal),
            "The temporary-eraser callback must finalize an in-flight session.");
        TestAssert.True(
            callback.Contains("control.ApplyInputState()", StringComparison.Ordinal),
            "The temporary-eraser callback must re-apply input state, otherwise a session finalize can leave EditingMode stuck on Ink and InkCanvas will ink while you erase.");

        var eraserBegin = ExtractMethod(layerSource, "public void BeginEraserGesture");
        TestAssert.True(
            eraserBegin.Contains("FinalizeActiveHoldToShapeSession", StringComparison.Ordinal) &&
            eraserBegin.Contains("ApplyInputState()", StringComparison.Ordinal),
            "Every workspace mouse/secondary-button eraser entry must finalize the session and switch InkCanvas to EraseByStroke before the first erase packet.");

        var stylusEraserBegin = ExtractMethod(layerSource, "public void BeginStylusEraserGesture");
        TestAssert.True(
            stylusEraserBegin.Contains("FinalizeActiveHoldToShapeSession", StringComparison.Ordinal) &&
            stylusEraserBegin.Contains("ApplyInputState()", StringComparison.Ordinal),
            "The external stylus-button eraser entry must finalize the session and switch the input mode before erasing.");

        // 会话自己也必须拒绝在“正在擦除”时启动：右键擦除/工作区 BeginMouseEraser /
        // 外侧笔按键擦除都不改 IsTemporaryEraserActive，只开历史批次。
        var sessionStart = ExtractMethod(layerSource, "private bool TryBeginHoldToShapeSession");
        TestAssert.True(
            sessionStart.Contains("IsAnyEraserGestureActive", StringComparison.Ordinal),
            "The session must refuse to start while any eraser gesture is in progress, otherwise the erase path gets sampled and committed as a stroke.");
        TestAssert.True(
            layerSource.Contains("public bool IsAnyEraserGestureActive", StringComparison.Ordinal) &&
            layerSource.Contains("_isErasingStrokeBatch", StringComparison.Ordinal) &&
            layerSource.Contains("_isExternalStylusEraserGesture", StringComparison.Ordinal),
            "The aggregate eraser predicate must cover every eraser entry point, including the ones that never set IsTemporaryEraserActive.");

        // E/侧键可在原生书写跟踪内触发；若仍等待抬笔，同一批数据包会同时进入
        // 显式擦除和 InkCanvas 的 Ink 模式，出现“擦除路径旁边跟着一笔”。
        var inputState = ExtractMethod(layerSource, "private void ApplyInputState");
        TestAssert.True(
            inputState.IndexOf("if (inputTool == EditorToolKind.Eraser || IsAnyEraserGestureActive)", StringComparison.Ordinal) <
            inputState.IndexOf("if (_isNativeStrokeActive)", StringComparison.Ordinal),
            "Eraser state must bypass native-stroke deferral so InkCanvas can never collect while erasing.");
        TestAssert.True(
            inputState.Contains("ApplyInkCanvasInputState(InkCanvasEditingMode.EraseByStroke, true);", StringComparison.Ordinal),
            "Any active eraser entry must switch the native canvas to EraseByStroke immediately.");
        TestAssert.True(
            ExtractMethod(layerSource, "private void InkSurface_PreviewStylusDown")
                .Contains("IsAnyEraserGestureActive", StringComparison.Ordinal) &&
            ExtractMethod(layerSource, "private void InkSurface_PreviewMouseLeftButtonDown")
                .Contains("IsAnyEraserGestureActive", StringComparison.Ordinal),
            "The handwriting layer must skip native stroke tracking whenever an eraser gesture is active.");

        var editorSource = ReadSource("src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs");

        // 三个显式手势入口：键盘 V/E/L、侧键临时工具、右键擦除。
        TestAssert.True(
            ExtractMethod(editorSource, "private bool TryBeginStylusKeyboardShortcut").Contains(
                "FinalizeActiveInkGesture(discardInFlightInk:", StringComparison.Ordinal),
            "The keyboard pen shortcut must finalize the session before switching tools.");
        TestAssert.True(
            ExtractMethod(editorSource, "private bool TryBeginStylusSelectionGestureAction").Contains(
                "FinalizeActiveInkGesture()", StringComparison.Ordinal),
            "The stylus selection gesture must finalize the session before switching tools.");

        var callLines = editorSource
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("FinalizeActiveInkGesture(", StringComparison.Ordinal))
            .ToArray();
        var standaloneCalls = callLines.Count(line => line == "FinalizeActiveInkGesture();");
        var discardCalls = callLines.Count(line => line.Contains("discardInFlightInk:", StringComparison.Ordinal));
        TestAssert.True(
            standaloneCalls + discardCalls >= 6,
            $"Every conflicting gesture entry must finalize first; found {standaloneCalls + discardCalls} call sites.");
        TestAssert.True(
            discardCalls >= 3,
            $"All eraser entries must discard the in-flight stroke; found {discardCalls} discard call sites.");
    }

    /// <summary>
    /// 真实回归：手动选中橡皮擦后切回钢笔/荧光笔，若鼠标擦除的 Up 事件丢失
    /// （数位笔提升鼠标、捕获被夺走、页面切换），擦除批次会跨工具存活。
    /// 之后每一笔都会被 InkCanvas 按擦除处理，提交时又被当成幽灵笔迹删除。
    /// 工具切换必须清掉全部擦除手势状态并结束批次。
    /// </summary>
    private static void StaleEraserGesture_MustBeClearedOnToolChange()
    {
        var layerSource = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        TestAssert.True(
            ExtractMethod(layerSource, "private static void OnInputStateChanged").Contains(
                "ClearStaleEraserGestureState()", StringComparison.Ordinal),
            "Changing SelectedTool must clear any eraser gesture left over from the previous tool.");

        var clear = ExtractMethod(layerSource, "private void ClearStaleEraserGestureState");
        foreach (var flag in new[]
                 {
                     "_isMouseEraserGesture",
                     "_isStylusEraserGesture",
                     "_isExternalStylusEraserGesture",
                     "_isErasingStrokeBatch",
                 })
        {
            TestAssert.True(
                clear.Contains(flag, StringComparison.Ordinal),
                $"Stale eraser cleanup must reset {flag}.");
        }

        TestAssert.True(
            clear.Contains("EndEraserBatchIfNeeded()", StringComparison.Ordinal),
            "Stale eraser cleanup must close the erase history batch so ghost-stroke removal stops.");
        TestAssert.True(
            clear.Contains("SelectedTool == EditorToolKind.Eraser", StringComparison.Ordinal) &&
            clear.Contains("IsTemporaryEraserActive", StringComparison.Ordinal),
            "Cleanup must not run while the eraser is still the active tool.");
    }

    /// <summary>
    /// 真实回归：会话接管笔事件时若标 e.Handled，WPF 就不再做 Stylus→Mouse 提升，
    /// 伴生 StylusButton 也不再派发——EditorLayout 的笔快捷键全部失效
    /// （实测 [PenButton] 从 206 条掉到 0 条、[World] leftDown 消失）。
    /// </summary>
    private static void SessionOwnership_MustNotHideEventsFromEditorLayout()
    {
        var source = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        foreach (var signature in new[]
                 {
                     "private void HandwritingLayer_PreviewStylusDown",
                     "private void HandwritingLayer_PreviewStylusInAirMove",
                     "private void HandwritingLayer_PreviewStylusUp",
                 })
        {
            var body = ExtractMethod(source, signature);
            TestAssert.True(
                !body.Contains("e.Handled", StringComparison.Ordinal),
                $"{signature} must only return; marking the routed Stylus event handled is what hid every pen event from EditorLayout.");
        }

        // InkSurface 各处理器里的会话守卫同理：跳过本控件的处理，但不吞掉整个路由事件。
        var index = 0;
        var guardCount = 0;
        while ((index = source.IndexOf("if (HasActiveHoldToShapeSession", index, StringComparison.Ordinal)) >= 0)
        {
            var open = source.IndexOf('{', index);
            var close = source.IndexOf('}', open);
            guardCount++;
            TestAssert.True(
                !source[open..close].Contains("e.Handled = true;", StringComparison.Ordinal),
                $"Session guard #{guardCount} must return without marking the event handled.");
            index = close + 1;
        }

        TestAssert.True(
            guardCount >= 6,
            $"Expected the session guards across the ink surface handlers, found {guardCount}.");

        // 不再用 Handled 拦截，就说明“原生不落笔”必须由 EditingMode=None 结构化保证：
        // 既要在会话开始时关掉，也要在会话期间任何 ApplyInputState 调用中保持关闭。
        // 幂等写入封装为 ApplyInkCanvasInputState（mode + hitTest 一次写入）。
        TestAssert.True(
            ExtractMethod(source, "private bool TryBeginHoldToShapeSession").Contains(
                "ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);", StringComparison.Ordinal),
            "The session must disable native ink collection before InkCanvas sees the down event.");
        TestAssert.True(
            ExtractMethod(source, "private void ApplyInputState").Contains(
                "ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);", StringComparison.Ordinal),
            "ApplyInputState must keep native ink disabled for the whole session, not only once at session start.");
        TestAssert.True(
            ExtractMethod(source, "private void ApplyInputState").Contains(
                "ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);", StringComparison.Ordinal),
            "The canvas must stay hit-testable during the session so EditorLayout can still resolve pen-shortcut context.");
    }

    private static void Feature_ShouldDefaultOffAndClampTheDwellWindow()
    {
        var source = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        TestAssert.True(
            source.Contains(
                "nameof(HoldToShapeEnabled),\n            typeof(bool),\n            typeof(HandwritingLayer),\n            new PropertyMetadata(false,",
                StringComparison.Ordinal),
            "停顿成形 must default to off at the dependency-property level so a fresh session never activates it.");

        TestAssert.True(
            source.Contains("Math.Clamp(value, 250, 900)", StringComparison.Ordinal) &&
            source.Contains("Math.Clamp(HoldToShapeDwellMilliseconds, 250, 900)", StringComparison.Ordinal),
            "The dwell window must stay inside the agreed 250-900ms range wherever it is read or written.");
    }

    private static void HandwritingLayer_ShouldExposeTheSessionApiAndANonHittablePreview()
    {
        var document = XDocument.Load(SourcePath("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml"));
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var source = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");

        // 单一原生 InkCanvas 是“不让成形污染输入模式”的结构保证。
        TestAssert.Equal(
            1,
            document.Descendants().Count(element => element.Name.LocalName is "InkCanvas" or "PenInkCanvas"),
            "There must stay exactly one native InkCanvas; the hold-to-shape preview is a separate non-ink layer.");

        var preview = document.Descendants(ns + "Polyline")
            .Single(element => HasName(element, "HoldToShapePreview"));
        var previewCanvas = preview.Parent ?? throw new InvalidOperationException("The preview must live in a canvas.");

        TestAssert.Equal("False", (string?)previewCanvas.Attribute("IsHitTestVisible") ?? string.Empty,
            "The hold-to-shape preview must never be selectable, erasable or saveable.");
        TestAssert.True(
            HasName(previewCanvas, "HoldToShapePreviewOverlay"),
            "The preview must live in its own dedicated, named overlay canvas.");

        TestAssert.True(
            source.Contains("public bool HasActiveHoldToShapeSession", StringComparison.Ordinal) &&
            source.Contains("public bool FinalizeActiveHoldToShapeSession(bool suppressUntilTipUp = true, bool discardInFlightInk = false)", StringComparison.Ordinal),
            "The layer must expose an explicit, idempotent finalization entry point for input arbitration and persistence.");

        // 会话只在真实数位笔 + Pen 工具下启动；鼠标/触控/高亮笔不进入状态机。
        TestAssert.True(
            source.Contains("device.TabletDevice?.Type != TabletDeviceType.Stylus", StringComparison.Ordinal) &&
            source.Contains("SelectedTool != EditorToolKind.Pen", StringComparison.Ordinal),
            "The session must be restricted to a real stylus device with the Pen tool selected.");

        // 成形过程中绝不能写工具状态——这正是旧实现“笔变选择”的根因。
        TestAssert.True(
            !source.Contains("IsTemporarySelectionActive = ", StringComparison.Ordinal) &&
            !source.Contains("IsTemporaryLassoActive = ", StringComparison.Ordinal) &&
            !source.Contains("SelectedTool = ", StringComparison.Ordinal),
            "The handwriting layer must never write tool/selection state; conflicts are resolved by finalizing the session instead.");

        // 会话期间把原生画布置 None 挡住原生收集；收尾必须恢复，否则笔从此写不出字。
        TestAssert.True(
            source.Contains("ApplyInkCanvasInputState(InkCanvasEditingMode.None, true);", StringComparison.Ordinal),
            "The session must disable native ink collection before InkCanvas can start a stroke.");
        TestAssert.True(
            ExtractMethod(source, "public bool FinalizeActiveHoldToShapeSession").Contains("ApplyInputState();", StringComparison.Ordinal),
            "Every finalization path must restore the native editing mode, otherwise the pen would stop writing.");
        TestAssert.True(
            ExtractMethod(source, "private void HandwritingLayer_LostStylusCapture").Contains(
                "FinalizeActiveHoldToShapeSession", StringComparison.Ordinal),
            "Losing stylus capture (focus loss) must safely commit the in-flight session.");

        // 数位笔会提升为鼠标事件，活动会话期间必须挡住，否则多出一条原生鼠标笔迹。
        var mouseDown = ExtractMethod(source, "private void InkSurface_PreviewMouseLeftButtonDown");
        TestAssert.True(
            mouseDown.Contains("HasActiveHoldToShapeSession", StringComparison.Ordinal),
            "Promoted mouse events must be swallowed while a hold-to-shape session owns the stroke.");
    }

    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        TestAssert.True(start >= 0, $"Expected to find method '{signature}'.");

        var bodyStart = source.IndexOf('{', start);
        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0) return source[bodyStart..index];
            }
        }

        throw new InvalidOperationException($"Unbalanced braces while extracting '{signature}'.");
    }

    private static void Workspaces_ShouldBindBothSettingsToTheHandwritingLayer()
    {
        foreach (var workspace in new[] { "PdfWorkspace.xaml", "WhiteboardWorkspace.xaml", "ContinuousPageSurface.xaml" })
        {
            var source = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", workspace);
            TestAssert.True(
                source.Contains("HoldToShapeEnabled=\"{Binding", StringComparison.Ordinal),
                $"{workspace} must bind HoldToShapeEnabled.");
            TestAssert.True(
                source.Contains("HoldToShapeDwellMilliseconds=\"{Binding", StringComparison.Ordinal),
                $"{workspace} must bind HoldToShapeDwellMilliseconds.");
            TestAssert.True(
                !source.Contains("IsShapeFormingEnabled", StringComparison.Ordinal),
                $"{workspace} must not reference the removed 手写成形 switch.");
        }
    }

    private static void ToolSettingsPopover_ShouldExposeTheGlobalSwitchAndDwellSlider()
    {
        var document = XDocument.Load(SourcePath("src", "InkboardPdfStudio", "Views", "Controls", "ToolSettingsPopover.xaml"));
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;

        var toggle = document.Descendants(ns + "CheckBox")
            .Single(box => (string?)box.Attribute("Content") == "停顿成形");

        TestAssert.Equal(
            "{Binding EditorViewModel.HoldToShapeEnabled, ElementName=Root, Mode=TwoWay}",
            (string?)toggle.Attribute("IsChecked") ?? string.Empty,
            "The switch must bind the global editor flag so it applies without a restart.");

        // 只在 Pen 工具显示：HasHoldToShape 对其它工具为 false，触发器控制整块可见性。
        TestAssert.True(
            document.Descendants(ns + "DataTrigger").Any(trigger =>
                (string?)trigger.Attribute("Binding") == "{Binding HasHoldToShape}"),
            "The 停顿成形 block must only surface for the Pen tool.");
        TestAssert.True(
            document.Descendants(ns + "CheckBox").Any(box =>
                (string?)box.Attribute("Content") == "停顿成形" &&
                IsInsideElement(box, ns + "StackPanel")),
            "The switch must live in a visibility-gated container rather than being always visible.");

        var slider = document.Descendants(ns + "Slider")
            .Single(element => ((string?)element.Attribute("Value") ?? string.Empty)
                .Contains("HoldToShapeDwellMilliseconds", StringComparison.Ordinal));
        TestAssert.Equal("250", (string?)slider.Attribute("Minimum") ?? string.Empty);
        TestAssert.Equal("900", (string?)slider.Attribute("Maximum") ?? string.Empty);
        TestAssert.Equal("True", (string?)slider.Attribute("IsSnapToTickEnabled") ?? string.Empty);
    }

    private static void EditorLayout_ShouldFinalizeTheSessionBeforeConflictingGestures()
    {
        var source = ReadSource("src", "InkboardPdfStudio", "Views", "EditorLayout.xaml.cs");

        TestAssert.True(
            source.Contains("private void FinalizeActiveInkGesture(bool discardInFlightInk = false)", StringComparison.Ordinal),
            "EditorLayout must own a single input-arbitration entry point.");

        // 侧键临时工具、选择手势、中键套索、右键擦除、撤销/重做
        var callCount = source
            .Split('\n')
            .Count(line =>
            {
                var trimmed = line.Trim();
                return trimmed == "FinalizeActiveInkGesture();" ||
                       trimmed.StartsWith("FinalizeActiveInkGesture(discardInFlightInk:", StringComparison.Ordinal);
            });
        TestAssert.True(
            callCount >= 5,
            $"Every conflicting gesture must finalize the active session first; found {callCount} standalone call sites.");

        TestAssert.True(
            source.Contains("WhiteboardWorkspace.FinalizeActiveInkGesture(discardInFlightInk)", StringComparison.Ordinal) &&
            source.Contains("Workspace.FinalizeActiveInkGesture(discardInFlightInk)", StringComparison.Ordinal),
            "Both workspace kinds must be reachable from the arbitration entry point.");
    }

    private static void Persistence_ShouldFinalizeTheSessionBeforeSaveRecoveryAndClose()
    {
        var viewModelSource = ReadSource("src", "InkboardPdfStudio", "ViewModels", "EditorViewModel.cs");

        TestAssert.True(
            viewModelSource.Contains("public Func<bool>? ActiveInkCommitProvider { get; set; }", StringComparison.Ordinal),
            "The editor must expose a dedicated active-ink commit hook.");

        foreach (var reason in new[] { "\"save\"", "\"recovery snapshot\"", "\"close\"" })
        {
            TestAssert.True(
                viewModelSource.Contains($"FinalizeActiveInkGesture({reason});", StringComparison.Ordinal),
                $"The active session must be finalized before {reason} reads the stroke collection.");
        }

        // 保存时不得重复记历史：EditorViewModel 已由 CollectionChanged 记录。
        var layerSource = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", "HandwritingLayer.xaml.cs");
        TestAssert.True(
            CountOccurrences(layerSource, "InkEdited?.Invoke(this, EventArgs.Empty);") >= 1 &&
            !layerSource.Contains("EndHistoryBatch(commitIfChanged: true);\n            InkChanged?.Invoke(this, EventArgs.Empty);\n            InkEdited?.Invoke(this, EventArgs.Empty);", StringComparison.Ordinal),
            "Committing must not raise InkEdited, otherwise one stroke would record two undo entries.");

        foreach (var workspace in new[] { "PdfWorkspace.xaml.cs", "WhiteboardWorkspace.xaml.cs" })
        {
            var source = ReadSource("src", "InkboardPdfStudio", "Views", "Controls", workspace);
            TestAssert.True(
                source.Contains("_viewModel.ActiveInkCommitProvider = _activeInkCommitProvider;", StringComparison.Ordinal),
                $"{workspace} must register its commit hook.");
            TestAssert.True(
                source.Contains("_viewModel.ActiveInkCommitProvider = null;", StringComparison.Ordinal),
                $"{workspace} must unregister its commit hook on detach.");
        }
    }

    private static void OldShapingImplementation_ShouldStayRemoved()
    {
        foreach (var token in new[]
                 {
                     "ShapeFormation", "StrokePrediction", "IsShapeFormingEnabled", "LinePredictionEnabled",
                     "PendingInkCommitProvider", "CommitPendingPredictionStroke", "手写成形", "线条预测",
                 })
        {
            foreach (var area in new[] { "src", "tests" })
            {
                TestAssert.True(
                    !DirectoryContainsToken(area, token),
                    $"The removed 手写成形 implementation must stay removed, but found '{token}' under {area}/.");
            }
        }
    }

    private static bool DirectoryContainsToken(string root, string token)
    {
        var rootPath = RepositoryPath(root);
        foreach (var file in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            // 本测试自身就持有这些字面量，扫描自己会得到永远失败的假阳性。
            if (string.Equals(Path.GetFileName(file), "HoldToShapeIntegrationTests.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.ReadAllText(file).Contains(token, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsideElement(XElement element, XName ancestorName)
        => element.Ancestors(ancestorName).Any();

    private static bool HasName(XElement element, string expected)
        => element.Attributes().Any(attribute =>
            attribute.Name.LocalName == "Name" && attribute.Value == expected);

    private static int CountOccurrences(string source, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    private static string ReadSource(params string[] segments)
        // File.ReadAllText 会保留 CRLF；断言里写的是 \n 多行字面量，统一归一化再比对。
        => File.ReadAllText(SourcePath(segments)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string SourcePath(params string[] segments)
    {
        var parts = new string[segments.Length + 1];
        parts[0] = RepositoryRoot();
        Array.Copy(segments, 0, parts, 1, segments.Length);
        return Path.GetFullPath(Path.Combine(parts));
    }

    private static string RepositoryRoot()
        => Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string RepositoryPath(string relative)
        => Path.GetFullPath(Path.Combine(RepositoryRoot(), relative));
}
