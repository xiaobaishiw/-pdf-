# 调查发现

## 2026-09-07：白板推展边限制

- 自动扩展的唯一核心判断位于 `EditorViewModel.GrowWhiteboardToBoundsIfNeeded`：左、上通过平移整个世界扩容，右、下通过增加画布尺寸扩容。
- `WhiteboardWorkspace.GrowCanvasAndKeepViewportStable` 在笔迹、形状、图片或批注边界改变时调用该方法，因此在 ViewModel 判断中读取限制状态即可覆盖既有写入与对象逻辑。
- 白板文件与恢复快照均复用 `WhiteboardDocument`，将限制作为可选文档字段可保持旧 `.inkboard` 文件兼容。
- “页面”标签栏由 `Views/Controls/RibbonToolbar.xaml` 的 `EditorRibbonTab.Page` 面板实现；限制控件仅应在 `IsWhiteboardDocument` 时显示。

## 2026-09-06 保存与重载调查

- 旧流程将 `StrokeCollection` 转成点位后调用 `HandwritingStrokeOptimizer`，再用新的 `StylusPointCollection` 重建；这会丢掉原始 Ink 的完整点位、压力描述和 `DrawingAttributes` 细节。
- 使用 WPF 压缩 ISF 保存原始 `StrokeCollection` 可以保留压力与笔刷属性，并且比未压缩逐点 JSON 更适合作为高保真恢复数据；兼容点位继续保留用于 PDF 矢量输出和旧文件读取。
- 旧荧光笔使用不等宽尺寸和斜切变换（宽度约为粗细的 0.42、高度约为 1.95 倍），重载时重新构造属性容易与实时效果不一致；新逻辑统一使用等宽等高的 `StylusTip.Ellipse`。

## 初始状态

- 工作区已有大量用户改动，不能用基线回退或批量清理；本次只触碰手写输入/预测相关文件及对应测试。
- 项目包含两个实现：`src/InkboardPdfStudio` 的 WPF/C# 主应用，以及 `ipadOS-inkboard` 的独立 JS 原型；用户描述的数位板/数位笔逻辑更符合 WPF 主应用，先以该实现为准。
- 已发现 `StrokePrediction.cs` 与 `StrokePredictionTests.cs`，需要继续查看 `HandwritingLayer.xaml.cs`、工具状态和落笔入口的完整实现。
- `EditorLayout` 在 `PreviewStylusButtonDown` 时调用 `editor.SelectTool(Eraser)`，悬停切换本身已更新绑定图标；笔尖落下时由 `WorkspaceHost_PreviewStylusDown` 调用各工作区的 `BeginStylusEraser`，理论上应走 `EraseStrokesAtPoint`。
- `HandwritingLayer` 自身也监听同一条 `PreviewStylusDown/Move/Up`，当 `SelectedTool == Eraser` 时直接捕获笔并擦除。当前存在“外层 EditorLayout 手动橡皮”和“内层 HandwritingLayer 默认橡皮”两套并行处理，需要验证事件处理和工具恢复的竞态。
- 预测路径在启用时完全把 `InkCanvas.EditingMode` 设为 `None`，落笔后用 `_predictionStrokePoints`/`StrokePrediction.TryPredict` 生成替代轨迹；`PredictionPauseDuration=420ms`，并且 `BuildAdjustedPrediction` 会在预测激活后随指针变化重塑结果。这正是用户所说“预测太强、造成偏差”的主要风险点。
- 修复后，笔身键路径通过 `BeginStylusEraserGesture`/`EndStylusEraserGesture` 显式包住工作区坐标转换后的擦除批次，悬停按键再落笔时不会回到原来的绘制工具。
- 修复后预测输入不再接管落笔期间的 `InkCanvas`，原始笔迹即时显示；用户手动开启时仍保留 `StrokeCollected` 的停顿后几何校正能力，但不再持续跟随指针缩放预测结果。
- 默认工具设置中的 Pen/Highlighter 线条预测已关闭，旧配置中用户主动保存为开启的值仍会按用户选择加载。
- 用户反馈的回归已定位：部分驱动会把笔尖报告为 `StylusButton`，原处理没有检查 `StylusButton.Name`，因此普通落笔也进入临时橡皮流程；过宽的 `Button` 名称匹配也会复现该问题。
- 已将触发条件收紧为明确的 `Barrel`、`Side`、`Secondary`、`Auxiliary` 侧键名称，排除笔尖按钮。
- 用户继续反馈普通落笔仍进入橡皮；进一步确认临时路径调用 `SelectTool(Eraser)` 会污染持久化 `SelectedTool`，且驱动可能把笔身键映射为普通键盘输入。已改为独立的 `IsTemporaryEraserActive`/`DisplayedTool` 状态，临时手势不再修改用户选中的工具。
- 兼容键盘映射时，`E` 只有在 `Stylus.CurrentStylusDevice.InRange && InAir` 且直接位于工作区画布上才被视为数位笔侧键；没有数位笔上下文时继续走原有普通键盘工具切换。

## 2026-09-02 本轮实现发现

- `HandwritingLayer` 是 PDF 单页、连续页面和白板共用的输入层，适合承载统一的笔尖悬停圆环；白板外层使用 `LayoutTransform`，因此圆环需要通过 `TipHighlightExternalScale` 反向补偿以保持固定屏幕尺寸。
- 工具配置通过 `ToolSettingsEntry` JSON 持久化；新增布尔字段可安全兼容旧配置，缺失字段默认 `false`。
- 侧键临时橡皮由 `EditorLayout` 代理到三个工作区，再进入 `HandwritingLayer.BeginStylusEraserGesture`；为该入口增加可选命中直径即可只影响临时侧键手势。
- 工具图标在主功能区使用 `RibbonToolbar`，浮动工具栏使用 `EditorToolbarEntryViewModel`，全屏工具栏复用 `RibbonToolbar`；颜色画刷需分别从编辑器工具设置绑定到两类图标路径。
- 白板视口的 `RestoreViewport` 通过 Render 优先级异步执行；首次输入前若存在待处理恢复，`ScrollChanged` 可能把中间布局状态写回 ViewModel，因此增加待恢复标记和版本号来丢弃过期回调。

## 2026-09-06 用户复测后的审查重点

- 用户仍反馈四个体验缺口：白板首次创建/重开后落笔跳屏、笔尖圆环在书写期间不持续跟随、数位笔快捷橡皮粗细未完全同步、荧光笔头尾仍需圆滑。
- 当前实现已加入白板恢复版本控制、临时橡皮命中直径和笔尖圆环，但需要继续核对它们与 `LayoutTransform`、Stylus 事件捕获及 `DrawingAttributes` 的实际时序。
- 荧光笔此前强制使用矩形笔尖；圆头效果需要在实时绘制、加载恢复和 PDF 导出三条路径保持一致。

## 2026-09-06 首笔跳屏继续调查

- 用户实机确认此前的视口恢复代际保护与首笔同步稳定方案仍未消除跳屏，白板跳屏阶段重新进入调查。
- 当前桌面自动化接口未暴露正在运行的 WPF 应用，无法直接通过可访问性树复现；下一步改为分析真实输入事件与滚动/扩容时序，并加入可验证的锁定策略。
- 白板的 `World` 同时使用绑定的 `Width`/`Height` 与 `LayoutTransform.ScaleTransform`；首笔前的 `RestoreViewport`、`ScrollChanged` 补偿和首笔后的 `GrowWhiteboardToBoundsIfNeeded` 都可能在同一输入周期修改 `ScrollViewer` 内容几何，存在中间滚动状态被写回 ViewModel 的窗口。
- `HandwritingLayer.InkChanged` 不是每个采样点触发，而是在笔迹收集/显式编辑完成后触发；因此首笔跳屏更像是首个 `StrokeCollected` 后的扩容/布局变化，或首笔 `PreviewStylusDown` 内同步滚动改变了同一事件的坐标基准。
- 当前 `World_PreviewStylusDown` 会在首笔事件处理中调用 `ScrollWorldPointToViewportPoint`；即使布局恢复正确，也可能在 `InkCanvas` 处理同一个 StylusDown 前改变 `ScrollViewer` 偏移，导致首个输入包按新旧坐标系混合解释。
- 外层 `EditorLayout` 仅在笔身快捷键路径处理 StylusDown，普通白板笔尖仍由 `World`/`InkCanvas` 直接接收；因此首笔视口修复必须在白板工作区自身完成，不能依赖外层事件代理。
- 白板模板测试目前只断言“首笔前同步恢复”相关源码存在，尚未约束首笔事件不得调用滚动；测试需要同步改为验证首笔输入路径只消费待处理状态，不在事件处理中移动 `ScrollViewer`。
- 既有调试日志只记录保存结果，没有首笔输入/滚动事件；最近一次保存显示白板画布与缩放均可能很大（例如 `1536x3072`、缩放约 `5.08`），进一步说明必须使用变换后的锚点而不能依赖默认像素坐标。
- 目标修复策略：初始化/文档切换路径先同步完成一次布局和视口定位；首笔输入生命周期内忽略 `ScrollChanged` 的中间回写；白板扩容在同一 UI 周期内用扩容前屏幕中心加内容平移量恢复锚点，避免异步 Render 回调产生可见跳变。
- 2026-09-06：笔快捷键复测确认 `E` 只有临时橡皮路径，`V` 仍持久化切换工具；现已新增隔离的临时选取状态和统一 `InputTool`，松开恢复原工具。
- 2026-09-06：原生第二侧键名称（`BarrelButton2`、`Side2`、`XButton2` 等）映射临时选取，第一侧键保持临时橡皮；键盘映射 `V`/`E` 同样按住生效。
- 2026-09-06：橡皮命中直径统一取当前 `DrawingAttributes.Width/Height` 的较大值，荧光笔按椭圆笔尖较大轴同步，持久橡皮和笔划擦除也走同一命中逻辑。
- 本轮实现已按该策略落地：`InitializeCanvasAndRestoreViewport` 在首笔前同步调用 `TryRestoreInitialViewportImmediately`；`World_PreviewStylusDown` 只标记输入生命周期；`GrowCanvasAndKeepViewportStable` 在 ViewModel 扩容通知前设置恢复锁，并在 `UpdateLayout` 后同步恢复锚点。
- 回归验证：主项目构建 0 警告/0 错误；全量测试 `ALL TESTS PASSED`；`git diff --check` 通过。由于当前桌面自动化未暴露 WPF 窗口，仍需用户用数位笔实机确认视觉跳屏已消失。
- 静态复核发现 `GetWhiteboardContentBounds` 使用笔迹自身世界坐标，未额外乘白板缩放；本轮锚点补偿也保持世界坐标单位，避免高缩放白板下重复换算。
- 第三轮补充保护：没有实际扩容时保留既有恢复回调和代际号，避免一笔普通书写取消正在进行的缩放恢复；发生扩容时才递增代际并执行同步补偿。
- 最终构建验证后确认测试入口名称仍是旧的 `WhiteboardWorkspace_ShouldStabilizeViewportBeforeFirstStylusInput`，但其断言内容已覆盖新的同步初始化、首笔不滚动和扩容锚点保护；仅是测试方法名未重命名，不影响执行。
- 鼠标书写原先只进入预测/选择事件，没有更新笔尖圆环；现在鼠标按下 Pen 时激活圆环，鼠标移动持续用 `InkSurface` 坐标更新位置，抬起、擦除、工具切换和失去捕获时清理状态，并与数位笔共用同一显示核心。

## 2026-09-08 批注重设计调查

- 当前 `HandwritingCommentState` 只有页码、坐标、文本和颜色字段；`CommentAnnotationViewModel` 直接把批注渲染成页面内的大型可编辑卡片，因此需要从模型和视觉层同时拆开“泡泡标记”和“注释内容”。
- `EditorViewModel` 已有跨白板/PDF 的批注集合、编辑/移动/缩放/保存链路，可作为新模型的兼容入口；当前 `CurrentPageCommentAnnotations` 按页切换，PDF 图层则需要额外的文档级集合。
- `EditorLayout.xaml` 已存在统一的全屏遮罩弹层层级，`PageManagerOverlay`、`AddPageOverlay` 和 `WhiteMarginOverlay` 可复用其“前景弹层 + 背景禁点”模式。
- `WhiteboardWorkspace.xaml` 与 PDF 工作区都通过共享 `HandwritingLayer` 接收输入，但现有批注 UI 位于工作区 Canvas 内，需要在输入层增加注释模式的预览/落点事件，并由外层弹层承接创建操作。
- `RibbonToolbar.xaml` 的 Comment 标签已经包含注释工具按钮，需把旧批注按钮从现有注释栏移出到独立工具框；`FloatingToolbar.xaml` 使用 `ItemsControl` 渲染工具条，适合在注释项前后加短分隔线。
- 工作区已有页面缩略图侧栏与 PDF 页面管理弹层；新的“图层页”应独立于 PDF 页面缩略图，避免混淆页面单位和文档/子图层单位。
- 当前工作区含上一轮大量未提交改动，本轮只能做相关文件的增量修改，不能回退或批量清理。

## 2026-09-08 批注实现复查

- 当前实现已添加批注泡泡、前景操作弹层、图层页和删除确认的初版，主项目构建与全量测试均通过，但仍存在行为缺口。
- `PdfWorkspace.xaml` 的泡泡按钮在 `DataTemplate` 内直接绑定 `OpenCommentCommand`，其数据上下文是 `CommentAnnotationViewModel`，因此应改为从外层 `PdfWorkspace` 的 `DataContext` 获取命令。
- PDF 与连续页面的 `PreviewStylusDown` 当前直接调用 `AddCommentAnnotation`，违反“抬起后才创建、拖动不创建”；需要增加数位笔批注放置状态，在 `PreviewStylusUp` 中按是否移动决定创建或取消。
- `EditorViewModel.CloseAllPopups` 当前只关闭旧页面弹层，没有关闭批注/图层弹层；遮罩点击和 Escape 会留下批注弹层状态。
- `ApplyEditableState` 没有清空 `DocumentLayers`，同一编辑器重复打开/恢复会累积图层；图层对象也没有接入脏状态追踪。
- 图层缩略图仅在本次会话的 `LayerEditorOverlay.Save_Click` 中生成，关闭后重载 `PreviewImage` 为空；层内容已持久化，但需要从内容生成可用预览或提供稳定占位。

## 2026-09-09 工作区整理审计

- 当前 `main` 分支相对 `origin/main` 已领先 1 个提交，工作区另有 89 个已修改文件和一批新功能源码/测试/文档未提交。
- `dotnet build InkboardPdfStudio.sln --configuration Release` 已通过，结果为 0 警告、0 错误。
- 当前自定义测试入口执行结果为 5 个失败，均来自界面模板断言与当前重构后的 XAML 不一致：`HomeViewTemplateTests`、`EditorLayoutTemplateTests`、`PdfWorkspaceTemplateTests`、`WhiteboardWorkspaceTemplateTests`、`MainWindowTemplateTests`；其余测试通过。
- 有效源码按 SHA-256 审计未发现完全相同的重复 `.cs`/`.xaml` 文件。
- 唯一明确的冗余代码相关文件是 `src/InkboardPdfStudio/InkboardPdfStudio_wom1v3o0_wpftmp.csproj`，内容为 WPF/MSBuild 生成的临时项目快照，不被任何源码引用。
- `src/**/bin`、`src/**/obj`、`src/**/artifacts`、`tests/**/bin`、`tests/**/obj`、`tests/**/artifacts`、`installer/bin`、`installer/obj` 均为构建生成物；根目录日志、截图和文本记录由 `.gitignore` 忽略，不纳入源码提交。
- `.claude/worktrees` 与 `.worktrees` 存在多个并行工作树，清理时必须保留，避免影响其他任务。
