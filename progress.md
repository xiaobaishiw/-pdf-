# 工作进度

## 2026-09-07：白板推展边限制

- 已定位页面标签栏、白板自动扩展入口、白板持久化和恢复保存路径。
- 已增加上、下、左、右四个限制属性，并将其写入白板文件与恢复快照；旧文件缺少字段时默认全部不限制。
- 已将四个勾选框放入“页面”标签栏，仅白板文档显示；勾选后立即阻止对应方向扩展，取消后立即恢复。
- 已添加四方向行为、实时解除、保存重开和页面栏模板回归测试。
- 验证：独立输出构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`。

## 2026-08-23

- 已创建任务计划、调查记录和进度日志。
- 下一步：扫描项目文件并定位数位笔工具切换、落笔处理、轨迹预测实现。
- 已确认工作区存在大量既有未提交改动；后续采用局部差异检查保护这些改动。
- 已定位轨迹预测测试入口，下一步阅读实际落笔事件处理和工具状态绑定。
- 已完成主要事件时序梳理：笔身按键切换发生在 `EditorLayout`，落笔/擦除既有外层工作区代理，也有内层 `HandwritingLayer` 处理。
- 预测实现确认会在停顿后把原始手写替换成识别后的几何轨迹，并继续按指针水平移动缩放形状；需要改成更保守的启用门槛/替换策略。
- 已完成橡皮修复：`PdfWorkspace`、连续页面和白板工作区均改用手写层的显式临时笔身键橡皮手势入口。
- 已完成预测修复：停顿阈值改为 520ms；预测激活后不再按后续指针包重塑几何；预测默认关闭；提示文案已同步说明普通书写保留真实笔迹。
- 验证完成：`dotnet build InkboardPdfStudio.sln --no-restore` 通过，0 警告/0 错误；测试程序全部通过；`git diff --check` 无空白错误。
- 用户反馈普通落笔被误切到橡皮；已修正过滤条件，仅允许 Barrel/Side/Secondary/Auxiliary 侧键触发临时橡皮，笔尖按钮事件直接忽略。

- 2026-08-24：进一步收紧临时数位笔橡皮：仅处理 PreviewStylusButtonDown 的 InAir 事件，并保存/校验 StylusButton.Guid，防止普通笔尖事件及不同按钮释放误切换工具。已补充 EditorLayout 模板测试断言。
- 2026-08-24：应用主项目通过独立输出目录编译（0 警告/0 错误）；测试工程补充排除生成目录后重新编译通过（0 警告/0 错误），全量测试 ALL TESTS PASSED。标准输出目录仍被运行中的 PID 12996 锁定，未强制结束。
- 2026-08-24：用户反馈仍会一落笔进入橡皮；移除临时手势对 `SelectTool(Eraser)` 的调用，新增 `DisplayedTool` 与 `IsTemporaryEraserActive`，临时状态只影响图标/工具栏展示，释放时显式清除，不写入工具设置。
- 2026-08-24：补充驱动兼容路径：数位笔侧键映射为键盘 `E` 时，仅在悬停于画布且确有数位笔在范围内才启动临时橡皮，并通过 `PreviewKeyUp`/笔尖事件清理；普通键盘 `E` 仍为持久工具选择。主项目、测试项目均 0 警告/0 错误，完整测试 `ALL TESTS PASSED`，`git diff --check` 通过。

- 2026-09-02：完成第 2 项“笔尖高亮”：新增铅笔设置开关并持久化；共享 `HandwritingLayer` 在 PDF 单页、连续页面和白板接入固定约 20px 的悬停圆环，颜色跟随当前铅笔颜色，悬浮保持可见，离开/切换工具/临时橡皮时 200ms 淡出；加入模板回归断言。主项目与测试项目构建通过（0 警告/0 错误），全量测试 `ALL TESTS PASSED`。
- 2026-09-02：完成其余三项：白板在首次数位笔事件前同步完成待处理视口恢复并丢弃过期恢复回调；侧键临时橡皮支持按当前铅笔/荧光笔粗细传入命中直径（键盘 E 路径未改变）；铅笔与荧光笔图标在 Ribbon、浮动工具栏和全屏 Ribbon 中使用独立颜色画刷填充笔形。补充 HandwritingLayer、WhiteboardWorkspace、EditorLayout、Ribbon/FloatingToolbar 模板断言。构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`。

- 2026-09-06：用户复测后重新审查相关链路；修正书写期间笔尖圆环持续跟随、侧键橡皮按实际 DrawingAttributes 尺寸换算、荧光笔实时/恢复路径使用椭圆笔尖，并加强白板恢复回调代际校验。
- 2026-09-06：第二轮回归完成；修正快捷橡皮直径保持画布单位、临时橡皮启动时立即隐藏光标环，并补充视口代际失效回调的状态清理。主项目构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。
- 2026-09-06：用户复测确认首笔跳屏仍存在；重新开启根因调查，优先检查首笔 `InkChanged` 扩容和 `ScrollChanged` 中间状态回写。
- 2026-09-06：完成第三轮白板跳屏修复：文档/初始化路径同步恢复视口；首笔 StylusDown 不再移动 ScrollViewer；Stylus 生命周期内屏蔽 ScrollChanged 回写；扩容改为同步锚点补偿并防止属性通知排队二次恢复。主项目 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。
- 2026-09-06：尝试通过桌面 CUA 做实机回放，但当前运行时未提供 `cua.getApp`，无法控制 WPF 窗口；未终止任何用户进程。
- 2026-09-06：最终回归确认：主项目构建成功、全量测试 `ALL TESTS PASSED`、`git diff --check` 通过；`final-whiteboard-build.log` 与 `final-whiteboard-test.log` 仅作为本地验证日志保留。
- 2026-09-06：按用户要求将笔尖光标环加入鼠标书写；补充鼠标按下/移动/抬起、丢失捕获和工具切换清理，并统一鼠标/数位笔圆环渲染逻辑。构建与全量测试通过。
- 2026-09-06：修复笔身快捷键：`E` 与 `V` 在数位笔上下文中均进入隔离的按住临时模式，`V` 临时选取、`E` 临时橡皮，松开恢复原工具；原生第二侧键也映射为临时选取。
- 2026-09-06：橡皮擦命中直径统一按当前绘画属性实际宽高计算，荧光笔取椭圆笔尖较大轴；设置面板改为只读说明“始终跟随笔尖大小”。
- 2026-09-06：主项目构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。
- 2026-09-06：修复保存重载保真度：页面状态新增压缩原始 Ink 流，优先恢复完整压力点位和原始笔刷属性，旧版 JSON 点位保留兼容回退。
- 2026-09-06：荧光笔实时绘制、旧数据回退和原始 Ink 重载统一为圆形笔尖，并对历史长方形荧光笔属性做归一化；构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。

- 2026-09-08：开始批注功能重设计；完成现状调查并确认采用文档坐标泡泡、前景编辑卡片、文档内子图层和不可撤销二次删除确认的实施方向。

- 2026-09-09：完成批注重设计最终回归；修正悬浮工具栏批注分隔线的本地尺寸覆盖，使水平/垂直方向触发器分别显示短横线/短竖线，并保留两端空白。主项目构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。

- 2026-09-08：复查批注初版并修复关键链路：PDF 泡泡按钮改为从工作区 ViewModel 获取命令；PDF 与连续页面的数位笔批注改为抬起提交，拖动不创建；遮罩/Escape 关闭所有批注弹层并清理未完成泡泡；重复恢复时清空旧图层。
- 2026-09-08：图层加入名称、内容与视图状态脏追踪；图层编辑器增加缩放/滚动状态写回；关闭重启后从持久化 Ink 内容重建图层缩略图；新增批注/图层序列化与 ViewModel 回归测试。
- 2026-09-08：主项目与测试项目构建 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。

- 2026-09-08：开始批注功能重设计；完成现状调查并确认采用文档坐标泡泡、前景编辑卡片、文档内子图层和不可撤销二次删除确认的实施方向。

- 2026-09-08：开始批注功能重设计；完成现状调查并确认采用文档坐标泡泡、前景编辑卡片、文档内子图层和不可撤销二次删除确认的实施方向。
## 2026-09-09 工作区整理与备份

- 已盘点当前 `main` 分支、Git 工作树、源码目录、测试目录和并行 worktree。
- 当前主程序 Release 构建通过：0 警告、0 错误。
- 当前自定义测试入口有 5 个已知界面模板断言失败，其余测试通过；失败原因已记录在 `findings.md`，暂不在本次工作区清理中扩大修复范围。
- 已确认没有内容完全重复的有效源码；待清理对象限定为 WPF 临时项目文件和构建生成目录。
- 下一步：先生成源码快照和 Release 发布包备份，再清理生成物、提交有效进度并重新构建核对。
- 已创建 `backups/InkboardPdfStudio-runnable-20260909-231309-source.zip` 源码快照和 `backups/InkboardPdfStudio-runnable-20260909-231309-publish.zip` Release 发布包；备份目录含 `BACKUP_INFO.txt` 与发布日志。
- 已把 `**/*_wpftmp.csproj` 加入 `.gitignore`，避免 WPF 构建生成的临时项目文件再次进入工作区。
- 已删除已核准的 `bin`、`obj`、`artifacts` 生成目录，以及 `InkboardPdfStudio_wom1v3o0_wpftmp.csproj` 临时项目文件；并行 worktree 未触碰。
- 下一步：检查差异、提交当前有效进度，然后用独立输出目录重新构建验证。
- 已在正常项目目录完成清理后复核：Release 构建 0 警告/0 错误，完整自定义测试 `ALL TESTS PASSED`。
- 已再次移除复核生成的 `bin`、`obj`、`artifacts`，主工作区保持无构建缓存。
- 源码备份已修正并重新打包，SHA-256 为 `03a16bd5091ec846d4c753205e5195739d4eb4d7a2e9c653d175201a1cdcd9d7`。
- 当前任务可提交：保留有效源码、测试、安装器和文档；不提交构建产物、日志、截图或并行 worktree。

## 2026-09-10 批注嵌入白板升级

- 用户确认开始实施：悬浮工具栏保持不变；设置回到现图层页位置，图层页迁移到独立 Ribbon 组框；批注添加窗口需要完整界面；纯文本直接创建并编辑，白板进入完整白板添加界面；所有批注图标改为气泡；白板直接切换主工作区；仅隔离 Ribbon 状态。
- 当前阶段：先扩展状态模型与主工作区路由，随后接入完整白板控件并补齐持久化。

## 2026-09-11 批注嵌入白板升级完成

- 完成 Ribbon 重新分组：注释组原图层页位置恢复设置，图层页移入独立图层组；未修改悬浮工具栏。
- 完成批注添加窗口：支持关闭、纯文本直接编辑、白板初始名称/尺寸/颜色/样式配置，以及白板卡片直接创建。
- 完成统一气泡批注图标：PDF、白板、连续页面、悬停预览和工具栏不再使用圆形加“•••”样式。
- 完成嵌入白板主工作区路由：图层内容、资源、视口、画布、当前页、工具和 Ribbon 标签独立保存，关闭后恢复 PDF 主工作区并写回父 PDF。
- 修正嵌入白板的恢复保存边界，避免把父 PDF 路径误当作独立 `.inkboard` 文件。
- 新增嵌入白板 ViewModel 回归测试；主项目与测试项目 Release 构建均为 0 警告/0 错误，全量测试 `ALL TESTS PASSED`，`git diff --check` 通过。


## 2026-09-11 白板批注创建修复

- 修正白板模式批注文字框创建的坐标、边界和缩放逻辑，使用白板世界坐标。
- 修正独立白板进入子图层时对 PDF 文档状态的错误依赖。
- 新增回归测试覆盖白板文字批注、文字编辑器、子图层创建、保存和退出恢复。
- 主项目与测试项目 Release 构建均为 0 警告、0 错误，全量测试 ALL TESTS PASSED，git diff --check 通过。

- 2026-09-11：继续调查用户反馈的压感笔迹持久化异常与白板边缘扩展背景漂移；保留现有未提交修改，开始定位保存/恢复与画布锚定代码。

## 2026-09-11 压感笔迹与白板背景修复完成

- 保存链路不再对压感笔迹做持久化抽稀；新增共享转换器逐点保存坐标和压力，PDF/白板均使用完整数据。
- ISF 恢复增加笔画数和点数完整性校验，兼容旧版没有计数元数据的文件，并在失败时回退 JSON 点位。
- 白板背景点阵、网格和横线纹理绑定世界背景原点；左/上扩展、压缩、嵌入图层保存和重开均维持纹理相位。
- 新增 `HandwritingDocumentStateTests`、`EditorViewModelHandwritingTests` 和 `WhiteboardWorkspaceTemplateTests` 回归覆盖。
- 主项目构建通过：0 警告、0 错误；测试项目构建通过：0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`；`git diff --check` 通过。
- 追加修复图层编辑器保存边界：图层保存现在同步写入完整点位和 ISF 计数，重载嵌入白板不会因校验回退到空笔迹；图层页面尺寸改用实际画布尺寸。

- 2026-09-12：完成数位板 E/V/L 临时快捷键适配，以及鼠标右键按住套索、拖动采样、释放选区的统一输入链路。
- 2026-09-12：主项目与测试项目 Release 构建均为 0 警告、0 错误；全量自定义测试 ALL TESTS PASSED；git diff --check 通过。

## 2026-09-12 手写输入优化

- 已完成高频输入热路径定位，确认提示环、压力读取和预测层清空是优先优化点。

- 完成手写输入优化：减少重复 Stylus 路由、预测关闭时的无效工作、提示环对象分配，以及橡皮擦/批量编辑中的重复历史快照。
- 主项目与测试项目 Release 构建均为 0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`；`git diff --check` 通过。

## 2026-09-13 笔尖跟手性优化

- 已确认掉帧感的主要风险来自笔尖环逐包布局更新和重复动画操作，准备改为渲染帧合并刷新。

- 完成笔尖环渲染优化：按渲染帧合并位置、使用矩阵变换、避免重复透明度动画，并在空闲时解绑帧回调。
- 追加缩放中心与帧回调解绑回归断言；主项目/测试项目构建 0 警告 0 错误，全量测试通过。

## 2026-09-13 批注设置、快捷键与右键菜单优化完成

- 完成批注设置模型、文档状态持久化、即时应用和默认值兼容。
- 完成工具设置面板重构：批注显示专属外观设置，隐藏无关笔迹选项并删除不可配置的冗余橡皮项。
- 完成三种工作区批注气泡的统一颜色绑定和右键操作菜单；普通画布右键临时橡皮逻辑保持不变。
- 完成 `Alt+C` 批注设置快捷键、`C` 工具提示和批注设置入口。
- 新增批注设置行为、完整样式持久化、快捷键和右键菜单回归测试。

## 2026-09-13：统一选取与历史性能优化进行中

- 已完成选取链路审计：PDF 单页/连续页、白板和共享手写层存在重复的套索、选框及拖拽实现。
- 已确认文字选取拖动框当前没有视觉反馈；套索移动/缩放会逐输入包修改内容并重复标记脏状态，是编辑卡顿的重要候选根因。
- 已确认笔迹、对象和图片历史没有共享事务，下一步将以“开始手势时记录一次、结束手势时提交一次”的方式统一边界。

## 2026-09-15 统一选取、撤回/前进与保存优化完成

- 完成 PDF 单页、连续页面、白板及嵌入图层的统一选框、套索、拖拽、缩放和命中逻辑；选框样式、手柄和高对比度显示已统一。
- 将移动、缩放、删除和键盘微调合并为一次历史事务；修正几何变换不触发集合变更时的手写历史快照同步，避免后续书写覆盖套索撤回点。
- 统一白板/PDF/连续页面撤回与前进优先级，避免图片历史抢先消费快捷键；保存改为异步磁盘写入、版本校验和保存门闩，防止卡顿及旧快照覆盖新编辑。
- 主项目和测试项目 Release 构建均为 0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`；`git diff --check` 通过（仅 Git 换行符提示）。

## 鼠标手型工具与批注就地编辑启动

- 已定位单页 PDF、连续 PDF、白板的鼠标按下/移动/释放路径，以及现有文字点探测和批注右键菜单。
- 计划在保留笔迹/对象命中优先级的前提下，将空白区域统一切换为可拖动画布的手型光标，并新增批注气泡旁的直接编辑面板。

## 2026-09-15 鼠标手型工具与批注就地编辑完成

- 单页 PDF、连续 PDF、白板统一为对象命中优先；识别到原生文字时用 IBeam 拖选，空白处用手型长按拖动画布。
- 批注气泡右键新增“编辑批注”，就地打开气泡旁设置面板；可即时调整标记/卡片颜色、边框、尺寸、圆角、字号、预览开关，也可进入内容编辑或删除确认。
- 主项目/测试项目 Release 构建 0 警告、0 错误；自定义全量测试 `ALL TESTS PASSED`；`git diff --check` 通过。

## 2026-09-15 撤回/前进卡顿修复启动

- 已确认卡顿根因是完整文档快照与全量 ApplyEditableState 重建，而非单纯 CommandManager 重查询。
- 已确认现有历史栈按控件拆分，无法覆盖形状、图片、页面、图层和白板设置，也会让图片历史抢占或错过快捷键。
- 下一步：引入 EditorViewModel 统一历史事务与轻量页面快照，工作区只负责手势边界；删除批注保持不可撤回。
## 2026-09-15 全局性能优化第一、二批完成

- 连续 PDF 页面容器改用 `VirtualizingStackPanel` 回收模式，并启用像素滚动，降低长文档中一次性生成全部页面视觉树的成本。
- 单页 PDF 在交互缩放期间使用低质量位图采样，缩放停止后恢复高质量采样；连续页面原有交互缩放采样策略保持一致。
- 移除白板、连续页面中每次布局更新都重算批注面板位置的 `LayoutUpdated` 高频回调，改为尺寸/可见性变化时更新。
- PDF 原生文字光标探测增加 32ms 防抖；新增页面字形几何缓存，避免鼠标移动时反复打开并解析同一 PDF 页面。
- 主项目、测试项目 Release 构建均为 0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`。
- 白板 Ctrl+滚轮缩放改为渲染优先级合并，同一帧最多执行一次视口布局与指针锚定。
- 页面级文字字形缓存增加 64 页 LRU 上限，并在切换到新的引擎文档实例时自动清空，避免长期运行的内存增长和旧文档命中。
- PDF 单页与连续页面中的图片批注在交互缩放时也使用低质量采样，停止缩放后恢复高质量采样。
- 性能专项回归断言已补充；最终 Release 构建、全量测试和 `git diff --check` 均通过。

## 2026-09-15 页面拖动帧率优化完成

- 单页 PDF 拖动由逐鼠标事件同步 `ScrollToHorizontalOffset/ScrollToVerticalOffset` 改为记录目标偏移，并在 `DispatcherPriority.Render` 每帧最多提交一次。
- 连续 PDF 页面拖动同样改为合帧提交父 `ScrollViewer` 偏移，覆盖 `ContinuousPageSurface` 的实际拖动入口。
- 白板空白区域平移改为合帧滚动，并在鼠标抬起时立即提交最后位置；新增丢失捕获、卸载时的调度清理。
- 页面拖动性能回归断言已补充；主项目/测试项目 Release 构建 0 警告、0 错误，全量测试 `ALL TESTS PASSED`。

## 2026-09-15 批注编辑悬浮窗口与套索命中修复进行中

- 已完成现状梳理：三个工作区的编辑层是全尺寸透明 `Canvas`，套索对批注只命中中心点。
- 下一步先替换为 `Popup` 并绑定当前批注气泡，再实现通用矩形/多边形相交算法与回归测试。

## 2026-09-15 批注编辑悬浮窗口与套索命中修复完成

- 三类工作区的批注编辑层改为 `Popup`，使用自定义候选位置靠近当前气泡，并通过最大宽高与内部滚动实现自适应；`StaysOpen=False` 和关闭回调保证点击外部可关闭，不再覆盖画布输入。
- 通过命名批注 `ItemsControl` 查找当前气泡按钮作为弹窗定位目标，保留右键菜单编辑入口；同步覆盖 PDF 单页、连续页面和白板。
- 套索选择改为判断批注气泡矩形与套索多边形的点内、边界和边段相交，部分覆盖气泡时也可选中；选中后的边界、移动和删除继续复用现有注释选取链路。
- 新增“只擦过气泡边缘也能选中”的回归测试，以及 PDF/白板自适应 `Popup` 模板断言。
- 独立主项目与默认测试目录 Release 构建均 0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`；`git diff --check` 通过。

## 2026-09-15 启动异常根因修复

- 通过 `inkboard-debug.log` 定位到 `Popup.IsOpen` 绑定只读属性时继承了默认双向模式，WPF 在启动布局阶段抛出 `InvalidOperationException` 并退出。
- 三个工作区已明确使用 `Mode=OneWay`，外部点击关闭继续由 `StaysOpen=False` 与 `Closed` 回调处理。
- 已执行 Release 干净构建并启动最新程序；进程稳定保持运行，未再出现启动异常。
- 全量自定义测试再次通过：`ALL TESTS PASSED`。
## 2026-09-15 批注 Popup 多实例与关闭卡顿修复完成

- 根因确认：连续 PDF 的每个 `ContinuousPageSurface` 都绑定同一全局 `IsInlineCommentSettingsOpen`，页面虚拟化后会同时创建多个独立 Popup HWND。
- 三类工作区改为按当前页面/文档模式判断 Popup owner，手动同步 `Popup.IsOpen`；非 owner 强制关闭，关闭事件增加重入保护。
- 工作区卸载、页面切换和模式切换时主动释放 Popup，避免残留输入捕获覆盖画布。
- 最新 Release 实测右键菜单、编辑悬浮窗口、颜色按钮、关闭按钮、关闭后的拖动均正常；主项目/测试项目构建 0 警告、0 错误，测试通过。

## 2026-09-17 批注气泡本体编辑修复完成

- 确认图层批注气泡不是文本批注，旧面板会禁用其文本编辑，且气泡图标固定为 `28×28`/`24×24`，导致尺寸、边框和文字色等修改无法反映到气泡本体。
- 所有气泡统一支持文本/图层标签编辑，并新增可持久化的图标尺寸、图标圆角和图标内边距；图标边框、填充、点位文字色和尺寸改为绑定批注实例。
- 为每个气泡接入按批注开关控制的悬停预览，预览卡片使用批注自己的颜色、字号、宽度、高度、内边距和圆角。
- 同步图层批注的标签与图层名称，避免编辑后气泡文本和图层页名称不一致。
- Release 构建无警告无错误；全量自定义测试通过；已重新发布 `artifacts/publish/InkboardPdfStudio.exe`。

## 2026-09-19 悬浮气泡注释缩放与右键菜单修复

- 定位悬浮气泡注释链路：状态与几何在 `CommentAnnotationViewModel`，坐标刷新与命中的唯一入口是 `EditorViewModel`，渲染与右键菜单分别落在 `PdfWorkspace`、`ContinuousPageSurface`、`WhiteboardWorkspace` 三个工作区。
- 修正缩放不一致的根因：气泡原本以左上角作为锚点、却按屏幕固定尺寸绘制，缩放后气泡会偏离落点（PDF 连续模式还会整体留在上一次缩放位置甚至停在原点）。改为以落点为中心锚定，显示左上角由“锚点 × 当前比例 − 半个图标”推导；白板悬停幽灵气泡改为同步做 1/缩放 补偿，悬停预览卡片与图标尺寸不再受缩放影响。
- 连续页面模式下批注、图形、图片的显示坐标改为按全部页面刷新；它们在非当前页不再停留在 0,0 或旧缩放位置。
- 命中框、套索选择、拖动与缩放的判定改用气泡自身实际显示的图标尺寸，用户改大图标后命中范围随之变化。
- 右键菜单改回由 WPF `ContextMenuService` 统一打开（覆盖鼠标、触摸与键盘），菜单在 `Opened` 时绑定当前批注；工作区级 `ContextMenuOpening` 通过 `PlacementTarget` 识别气泡菜单，不再误判为“无选中项”而拦截。
- 批注设置悬浮面板改为按设备无关单位限宽（去掉按显示器 DPI 二次缩小），并以工作区视口宽度约束，避免高分屏下编辑面板异常变小。
- 新增回归测试：气泡锚点跨缩放保持、连续模式非当前页刷新、图标尺寸驱动命中框、悬停卡片屏幕尺寸、右键菜单由内置服务打开与处理函数存在性。
- 验证：主项目与测试项目构建 0 错误；全量自定义测试 `ALL TESTS PASSED`；`git diff --check` 无空白错误。

## 2026-09-20 批注编辑面板改为工作区内悬浮层

- 用户实测反馈：右键气泡 → "编辑批注" 后出现一个极大窗口，且点击其中任何位置该窗口立即消失。
- 根因确认：编辑面板当时由三个工作区内的 `Popup` 承载，而白板的 `Popup` 位于带 `LayoutTransform` 的 `World` 网格内。运行日志显示应用 DPI 为 1.0、面板内容却被放大到约 2.3 倍（等于当时白板缩放），即弹窗内容被父级缩放变换放大；弹窗窗口本身仍是未缩放尺寸，于是可见面板远大于其真实命中区域，点击多落在窗口外的画布上，被 `EditorLayout_PreviewMouseDown` 当作"点击外部"关闭。
- 修复：三个工作区的编辑面板全部从 `Popup` 改为工作区内的悬浮层（`Grid` + 背景点击层 + `CommentInlineSettingsPopover`）。白板的面板放在缩放网格之外，因此不再随白板缩放变形；PDF 单页放在页面滚动区之外；连续页放在对应页面的显示坐标层。
- 面板尺寸与位置改由 `CommentPanelPlacement` 计算：优先放在气泡右侧、放不下时翻到左侧，并始终夹在工作区范围内；尺寸上限 360×520（最小 280×300，随工作区高度收缩），不再出现超出窗口的巨型面板。
- `EditorLayout_PreviewMouseDown` 增加来源判断：来自面板内部的点击不再触发"点击外部关闭"，"完成/关闭"按钮、颜色块、文本框与删除入口均可正常响应；点击面板之外的工作区仍会关闭面板。
- 面板每次显示时主动聚焦文本编辑框（原先只在 `Loaded` 时聚焦一次，重开面板不会自动聚焦）。
- 新增 `CommentPanelPlacementTests` 覆盖尺寸收敛、气泡右侧放置、空间不足时翻转、边缘气泡不越界；工作区模板断言改为校验悬浮层结构（不再是 Popup）。
- 验证：主项目与测试项目构建 0 错误；全量自定义测试 `ALL TESTS PASSED`；已重新发布 `artifacts/publish`、`bin\Release\...\publish` 与 `win-x64`。

## 2026-09-20 批注面板卡死与气泡固定尺寸修复

- 用户实测反馈：点击"编辑批注"后整个软件卡死；气泡应固定大小，不应随缩放变化。
- 卡死根因：上一轮改动里，面板更新在工作区尺寸为 0 时会用 `Dispatcher.BeginInvoke` 重新排队自身；而悬浮层在关闭时是 `Collapsed`，`ActualWidth/ActualHeight` 恒为 0，于是进入无限重排循环，UI 线程被占满，表现为整个程序卡死。
- 修复：面板改为测量始终参与布局的父元素（工作区/页面 Surface），并彻底移除自重排逻辑；尺寸仍不可用时只记录一次日志并依赖后续 `SizeChanged/Loaded` 事件重试。
- 气泡尺寸根因：白板气泡的渲染尺寸来自缓存的 `DisplayMarkerSize`（= MarkerSize × 1/白板缩放），一旦刷新时机错过就会按旧缩放放大或缩小，看起来像"气泡跟着缩放变大变小"（实测截图里 28 DIP 的气泡被画成了约 1.79 倍）。
- 修复：白板气泡的 Canvas.Left/Top/Width/Height 全部改为由实时 `WhiteboardInverseZoom` 与 `MarkerSize` 通过 `CommentMarkerSizeConverter` 计算，不再依赖缓存值；命中框、套索与拖动同样改为按实时缩放推算，因此气泡在任何缩放下都保持固定屏幕尺寸并始终以落点为中心。
- 新增回归测试：`WhiteboardCommentBubbles_ShouldKeepAConstantScreenSizeAtAnyZoom`（在缩放 3.38 与 0.5、以及保存重开后断言 `DisplayMarkerSize × 缩放 == MarkerSize`），并更新白板模板断言覆盖新的实时绑定。
- 验证：主项目与测试项目构建 0 错误；全量自定义测试 `ALL TESTS PASSED`；已重新发布三个输出目录并重启实例。

## 2026-09-20 批注气泡改为文档尺寸（跟随页面缩放）

- 用户澄清期望：气泡图标应跟随页面缩放得到相应大小，而不是固定屏幕尺寸。
- 模型调整：气泡尺寸重新定义为**文档单位**尺寸。白板气泡为 `MarkerSize` 世界单位（随白板缩放放大/缩小）；PDF 气泡为 `MarkerSize` 页面单位，显示尺寸 = `MarkerSize × PageScale`。
- 随之移除此前的反向缩放补偿（`ViewportCompensationScale`/`UpdateViewportCompensationScale`）与 `CommentMarkerSizeConverter`，`DisplayMarkerSize` 直接等于“文档尺寸 × 当前显示比例”，位置仍以落点为中心（`X = 锚点 × 比例 − 半个图标`）。
- 命中框、套索、拖动、白板内容边界与禁建范围全部改为同一套文档尺寸换算，保证与视觉一致；白板悬停幽灵气泡恢复为 28 世界单位（与新气泡同尺寸）。
- 图标尺寸取值范围放宽为 4–128 文档单位，便于在高缩放下把气泡调小（尺寸设置现在表示文档内大小，与缩放无关）。
- 面板本身仍是工作区内的屏幕尺寸卡片（属于界面而非文档内容）。
- 测试更新：气泡缩放语义改为“跟随页面比例”，新增白板在缩放 0.5/3.38 与保存重开后保持同一文档尺寸的断言；白板模板断言恢复为文档坐标绑定。
- 验证：主项目与测试项目构建 0 错误；全量自定义测试 `ALL TESTS PASSED`；已重新发布并重启实例。

## 2026-09-20 禁止在子图层内创建白板批注

- 需求：子图层内禁止继续创建批注图层；切换到子图层后隐藏"批注 → 白板"创建入口。
- ViewModel 新增 `CanCreateCommentLayer => !IsEmbeddedWhiteboardDocument` 并在进出图层时通知；`BeginCreateLayer()`/`CreateLayer()` 增加守卫，子图层内即使用命令触发也不会创建嵌套图层。
- `CommentActionOverlay` 在子图层内隐藏"白板批注"类型按钮、"白板初始配置"整块以及底部"创建白板并打开"按钮，并显示提示"当前在子图层内，只能创建纯文本批注（白板批注不能嵌套在子图层中）"；纯文本批注仍可正常创建。
- 顺带修正同一流程的相邻问题：批注弹层的关闭按钮（×）与 Esc 原先是 `CloseAllPopups()`，在子图层内会直接退出图层；现改为新的 `CancelCommentAction()`，只取消待创建气泡并保留当前图层（`CancelCommentActionCommand`）。
- 测试：新增 `NestedLayerComments_ShouldBeForbiddenInsideAChildLayer`；原先把"编辑中再建图层"当作预期行为的用例改写为"子图层内创建图层被拒绝且保留现有图层内容"；模板测试断言三处白板入口均已按 `CanCreateCommentLayer` 隐藏并带提示文案。

## 2026-09-22 软件内数位笔按键映射（通用数位板输入层）

- 需求：用户已在软件里实现了“长按笔侧键切换橡皮擦、落笔生效、放开消失”，但 Wacom 驱动里被固定为“右键单击”的另一个侧键（截图中红圈）无法在驱动内改绑；希望在软件里直接找到相关选项，改完就由软件适配该按键。
- 方案：不安装驱动，而是在输入层实现等价的“通用数位板驱动”——识别笔上报的每一个按键，并把按键映射为软件内动作，默认值与现有行为完全一致。
- 新增 `Services/Input/PenButtonMapping.cs`：动作目录（无操作/临时橡皮擦/临时选择/临时套索/选择套索手势/撤销/重做/等同鼠标右键）、中文名与说明、按键键值生成、默认动作解析，以及原 `EditorLayout` 内的按键名启发式（Barrel/Side/Button2/Right/Middle/Select）统一迁移到这里。
- 按键键值优先使用 `StylusButton.Guid`（同一支笔稳定），没有 GUID 时回退到归一化名称；驱动把按键映射成鼠标右键/中键时使用虚拟键 `pen:right-click` / `pen:middle-click`，因此“驱动不给绑定项”的按键同样可以在软件内改绑。
- 新增 `ViewModels/PenInputSettingsViewModel.cs`：收集识别到的按键、保存用户绑定、提供 `Resolve/Observe/Export/Import/ResetToDefaults`；只持久化与默认值不同的绑定。
- 设置持久化：`ToolSettingsSnapshot` 增加 `PenButtonBindings`，随 `tool-settings.json` 一起保存/加载（`SaveToolSettings`/`LoadToolSettings`）。
- 新增 `Views/Controls/PenSettingsOverlay`：标题、说明、“最近识别”状态、按键列表（原始驱动名称 + 友好名称 + 动作下拉 + 动作说明说明）、空状态提示、“恢复默认”按钮。入口有两个：Ribbon「视图」→「数位笔与数位板」→「笔按键」，以及工具设置面板底部的「数位笔按键设置」（批注设置下隐藏）。
- `EditorLayout` 改为查表派发：`WorkspaceHost_PreviewStylusButtonDown` 先上报识别结果，再按映射执行（临时工具走原有 `_stylusButtonRestoreTool` 机制，撤销/重做单次执行，等同右键走 `BeginRightButtonEraser`，显式“无操作”时吞掉事件且不影响驱动上报的笔尖包）；鼠标路径上驱动发送的右键/中键同样按映射派发。
- 识别覆盖：`WorkspaceHost` 侧监听到画布内的按键；布局根节点新增 `EditorLayout_PreviewStylusButtonDownDetect`（面板浮在画布之上时也能识别，且不改变工具状态）；`EditorLayout_PreviewMouseDown` 额外识别“驱动发送右键/中键”的笔按键。
- 面板关闭路径：Esc 分支新增 `IsPenSettingsOpen`，遮罩点击关闭，`OpenSettings`/`OpenCommentSettings` 会关闭笔按键设置。
- 测试：新增 `PenButtonMappingTests`（默认动作、GUID 键值稳定性、用户覆盖、导出只含自定义项、恢复默认、`ToolSettingsStore` 往返、友好名称）；`EditorViewModelTests` 新增 `PenButtonBindings_ShouldDriveTheEditorActionLookup`；`EditorLayoutTemplateTests` 更新笔键断言到映射链路并新增 `EditorLayout_ShouldExposePenButtonSettingsLayer`。
- 验证：主项目与测试项目构建 0 警告、0 错误；全量自定义测试 `ALL TESTS PASSED`；已重新发布 `artifacts/publish`、`bin\Release\...\publish`、`win-x64` 并重启实例（pid 14744）。


## 2026-09-22 修复「数位笔按键设置界面无法关闭」

- 现象：从工具设置面板打开「数位笔按键设置」后，面板关不掉——右上角 ×、「完成」、「恢复默认」全都无反应，Esc 也无效，只能强退软件。
- 根因：`EditorLayout.xaml` 里该层同时写了 `DataContext="{Binding PenSettings}"` 与 `EditorViewModel="{Binding}"`。局部 `DataContext` 会把绑定源换掉，于是 `{Binding}` 变成了在 `PenSettings` 上取 `EditorViewModel` 属性 —— 结果永远为 null。面板内部的所有命令绑定（关闭/恢复默认/完成）因此全部失效，表现为"点了没反应"。
- 对照实验证实：先 `EditorViewModel=` 再设 `DataContext=` 时解析为 null，即使跑完 dispatcher 队列仍为 null；只写 `EditorViewModel="{Binding DataContext, RelativeSource=AncestorType=UserControl}"` 则正常解析。
- 修复（`Views/EditorLayout.xaml`）：去掉 `PenSettingsLayer` 内的局部 `DataContext`，改为从宿主用户控件取数据上下文；同一文件里 `CommentSettingsLayer` 的 `ToolSettingsPopover` 存在同类隐患，一并改为祖先相对绑定。
- 修复（`Views/Controls/PenSettingsOverlay.xaml`）：卡片根节点改用 `DataContext="{Binding EditorViewModel.PenSettings, ElementName=Root}"`；× /「恢复默认」/「完成」由命令绑定改为 `Click` 事件处理器。
- 修复（`Views/Controls/PenSettingsOverlay.xaml.cs`）：新增 `CloseButton_Click` / `DoneButton_Click` / `ResetButton_Click` 与 `ResolveEditorViewModel()`（优先用依赖属性，否则沿视觉/逻辑树找承载 `EditorViewModel` 的元素），保证即使依赖属性绑定失败，关闭按钮依然可用。
- 修复（`Views/EditorLayout.xaml.cs`）：遮罩关闭改为 `PenSettingsLayer_PreviewMouseLeftButtonDown`，仅当点击落在卡片之外才关闭；Esc 分支加入 `IsPenSettingsOpen`（优先关闭笔按键设置）。
- 顺带确认打开路径会收起其他弹层：`OpenPenSettings()` 关闭工具设置/批注设置/批注动作弹层，避免弹层窗口抢走点击。
- 测试：新增 `Views/PenSettingsOverlayTests`（宿主绑定解析、× / 完成 / 恢复默认三个入口都能关闭或复位面板），`EditorLayoutTemplateTests` 增加「该层必须有隧道鼠标处理与透明背景」「面板不得再写局部 DataContext」的断言；全量测试 `ALL TESTS PASSED`。
- 验证：主项目与测试项目构建 0 警告、0 错误；已重新发布 `artifacts/publish`、`bin\Release\...\publish`、`win-x64` 并重启实例（pid 7184，DLL 2026/09/22 10:17:24）。

## 2026-09-22 调整主题切换入口（不再遮挡标签栏）

- 现象：暗色模式入口是一个带文字的胶囊按钮（`MinWidth=110`），浮在标签栏所在的第 0 行右端（`Panel.ZIndex=100`），在编辑器里会压住标签栏右侧的“+”新建按钮，标签多时还会盖住最后一个标签。
- 修复（`MainWindow.xaml`）：第 0 行改为两列布局——第 0 列放 `DocumentTabStrip`，第 1 列放主题入口。入口不再叠在标签栏之上，两者互不遮挡；标签栏右端与主题按钮之间用一块同样用 `AppChromeBrush` 的 `Border`（仅 `HasOpenTabs` 时可见）延续底色与下边线，避免出现断层。
- 入口本身压缩为 38×30 的纯图标按钮，文字标签“暗黑模式/浅色模式/跟随系统”移入悬停提示；提示文案改为“界面主题：<当前模式>（点击或 Ctrl+Shift+L 切换）”，在缩小占位的同时保留可发现性（`MainWindowViewModel.ThemeToggleToolTip`）。
- 无标签页（首页）时该列只剩按钮，主题入口仍在右上角原位置；工具栏层、全屏模式与 Ctrl+Shift+L 快捷键均未改动。
- 测试：`MainWindowTemplateTests` 新增 `MainWindow_ShouldKeepTheThemeToggleOutOfTheTabStrip`（标签栏独占第 0 列、入口位于第 1 列且不再直接声明 `Grid.Row="0"`、同列有延续底色的 `Border`、入口为不显示模式名的紧凑图标按钮）；`MainWindowViewModelTests` 新增 `ThemeToggleToolTip_ShouldMentionTheShortcut`。全量测试 `ALL TESTS PASSED`。
- 验证：已重新发布 `artifacts/publish`、`bin\Release\...\publish`、`win-x64` 并重启实例（pid 24804，DLL 2026/09/22 11:28:08）。

## 2026-09-23 修复手写“超前预测”

- 现象：开启“线条预测”后，书写过程中墨迹会出现在笔尖前方位置；中途停顿会突然跳变，继续移动时形状还会跟着放大/缩小，出现明显外推。
- 根因：`HandwritingLayer` 的预测实现把输入流整个接管了——`IsCustomPredictionInput()` 在笔/荧光笔 + 开启预测时恒为真，于是 `InkSurface.EditingMode` 被置成 `None`，真实墨迹不再由 InkCanvas 原生实时渲染，改由 `PredictionOverlay` 重画；同时 `PredictionPauseTimer` 只按“停顿 520ms”触发预测，落笔后任意中途停顿都会把整笔替换成预测几何，`BuildAdjustedPrediction`/`ScaleShapeFromHorizontalAdjustment` 还会随指针移动对形状做旋转缩放，于是墨迹跑到笔尖之外。
- 方案：墨迹只保留原生实时渲染这一条链路；预测退化为“抬笔之后的一次性几何校正”，并由新的守门人严格把关。
- `Views/Controls/HandwritingLayer.xaml.cs`：删除 `IsCustomPredictionInput`、`PredictionOverlay` 预览、`PredictionPauseTimer`、`CommitCustomPredictionStroke` 以及随指针缩放的 `BuildAdjustedPrediction`/`AdjustArrowToPointer`/`ScaleShapeFromHorizontalAdjustment`；`ApplyInputState` 永远使用 `ResolveEditingMode`（笔/荧光笔 => `Ink`）。指针事件只记录时长、终点停顿时长与峰值速度，不再绘制任何预览。
- `Views/Controls/HandwritingLayer.xaml`：移除 `PredictionOverlay`，整层只剩一个 InkCanvas，结构上保证不会有东西画在实时墨迹之上。
- 新增 `Editor/Ink/StrokePredictionGuard.cs`：`StrokeStabilityStats` + `AllowsSnapshot`。只有同时满足「时长≥90ms、轨迹长度≥20px、采样≥4 点、终点停顿≥320ms、峰值速度≤3500px/s、压感起伏≤0.6」才允许校正；平滑形状（直线/椭圆）末段方向突变 >120° 视为连笔收笔直接放弃；预测几何必须落在实际笔迹包围盒（±1.5px）内，从结构上杜绝“墨迹出现在笔尖没去过的位置”。
- `Views/Controls/HandwritingLayer.xaml.cs` 新增 `ResolveCollectedStrokePrediction`：在 `StrokeCollected` 里统一判定，未通过守门人则完全保留真实笔迹；`CommitPendingPredictionStroke()` 保留为兼容 API 并返回 false（不再存在挂在预览里的未提交笔画）。
- 工具提示同步更新（`ToolSettingsPopover.xaml` 的“线条预测”）：说明书写过程墨迹始终跟随笔尖，只有终点停顿约 0.3 秒且轨迹稳定时才校正。
- 未改动任何平滑/稳定参数，也没有用强平滑掩盖问题——精细书写、连笔、顿笔、快速划线的原始笔迹完全保持原样。
- 测试：新增 `Editor/Ink/StrokePredictionGuardTests`（终点停顿、点按/短笔、压感突变、速度突变、超出包围盒的外推、连笔收笔、直角形状豁免、无笔迹时失败关闭、几何度量）；`HandwritingLayerTemplateTests` 的预测用例改写为新契约（全层只有一个 InkCanvas、不存在 PredictionOverlay、笔永远走原生编辑模式、只有通过守门人的预测才会 `ReplaceCollectedStroke`、压感取自完成后的笔画）。全量测试 `ALL TESTS PASSED`。
- 验证：已重新发布 `artifacts/publish`、`bin\Release\...\publish`、`win-x64` 并重启实例（pid 13444，DLL 2026/09/23 09:29:05）；发布产物中不再包含 `PredictionOverlay` / `CommitCustomPredictionStroke` / `IsCustomPredictionInput`，并已包含 `StrokePredictionGuard`。

## 2026-09-23 为“手写成形”增加开关

- 需求：把抬笔后的几何校正（原“线条预测”）做成一个清晰、可开关的“手写成形”；开关要实时生效、跨重启保持，并且不得改变书写手感。
- 位置与文案：工具设置面板（笔/荧光笔）中原来的“线条预测”勾选框改为“手写成形”，下方补一行说明“全局开关，立即生效并自动保存；只作用于抬笔之后的成形处理，不改变书写手感”；悬停提示写明“书写过程与关闭时完全一致（相同的采样、压感、平滑与跟手度），只在抬笔前于终点停顿约 0.3 秒、整段轨迹稳定时校正为直线/矩形/椭圆；关闭后完全保留原始笔迹”。
- 存储：`ToolSettingsSnapshot` 新增全局 `ShapeFormingEnabled`，随 `tool-settings.json` 一起读写；每工具条目里的旧字段 `LinePredictionEnabled` 保留为兼容镜像（读取时若无总开关则按旧值迁移，写出时镜像总开关，降级到旧版本行为不变）。
- 链路：`EditorViewModel.IsShapeFormingEnabled`（全局、可绑定、改动即保存）→ 三个工作区的 `HandwritingLayer.IsShapeFormingEnabled` 依赖属性（`PdfWorkspace` / `WhiteboardWorkspace` / `ContinuousPageSurface`）→ `IsShapeFormingEligible()`。原 `IsLinePredictionEnabled` 依赖属性及相关绑定、VM 属性全部改名为成形语义，避免“预测”与“成形”两套说法。
- 关键约束落实：开关**只**出现在“是否在抬笔后尝试几何校正”这一个判定里（新增测试逐行断言 `IsShapeFormingEnabled` 在输入层只被这一处读取）。它不参与编辑模式、采样、压感、平滑、笔宽、渲染时机与事件顺序：`ApplyInputState` 始终使用 `ResolveEditingMode`（笔/荧光笔 => `Ink`），开启时墨迹仍由 InkCanvas 原生实时渲染，成形计算在 `StrokeCollected`（抬笔后）一次性完成。关闭时直接不记录、不判定、不替换，等于原始未成形逻辑。
- 唯一的诚实说明：开启时每个“位移≥2px”的包会多记一个时间戳、距离与峰值速度（几十纳秒级、无绘制、无重渲染、不拦截输入），用于抬笔后判断“是否停顿过、速度是否可信”；如果要求开启时连这点逐包开销也没有，就只能去掉停顿/速度门槛、只按几何判定，成形会变得更容易误伤，因此没有采用。
- 顺带修复：测试套件过去会通过 `ToolSettingsStore` 默认路径读写用户真实的 `%LOCALAPPDATA%\InkboardPdfStudio\tool-settings.json`（会踩掉用户的偏好，包括新开关的持久化）。`ToolSettingsStore.GetDefaultPath` 现在接受 `INKBOARD_TOOL_SETTINGS_PATH` 覆盖，测试进程启动时指向临时文件；已验证跑完整测试后用户设置文件哈希不变。
- 测试：新增 `EditorViewModelTests` 三个用例（默认关闭、开关状态跨“重启”往返、旧版每工具开关迁移、切换开关不改动颜色/粗细/透明度/平滑且不开关面板）；新增 `ToolSettingsPopoverTemplateTests`（文案、全局 TwoWay 绑定、提示语、仅笔画类工具可见、旧“线条预测”标签已移除）；`HandwritingLayerTemplateTests` 新增 `HandwritingLayer_ShouldLetShapeFormingOnlyGatePostLiftCleanup`。全量测试 `ALL TESTS PASSED`。
- 验证：主项目与测试项目构建 0 警告、0 错误；已重新发布 `artifacts/publish`、`bin\Release\...\publish`、`win-x64` 并重启实例（pid 17116，DLL 2026/09/23 09:37:41）；发布产物含 `IsShapeFormingEnabled` / `ShapeFormingEnabled` / `HasShapeForming` / `IsShapeFormingEligible`，不再含 `IsLinePredictionEnabled`。

# Progress

- 已读取 planning skill 与现有任务计划。
- 已完成第一轮精确定位：UI、设置键、HandwritingLayer 主链路、文档状态和历史相关文件。
- 下一步分段读取实现与测试，形成根因结论。

- 已完成新架构代码接入；Release solution build 0 警告 0 错误。
- 已新增 `ShapeFormationRecognizerTests` 与 `HandwritingLayerShapeFormationTests`。
- 自定义测试套件当前 `ALL TESTS PASSED`。
- 下一步执行最终 Release 全量验证、`git diff --check` 和变更清单核对。

- 最终验证：`dotnet build .\InkboardPdfStudio.sln -c Release --warnaserror --nologo` → 0 警告、0 错误。
- 最终验证：`dotnet run --project .\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj -c Release --no-build` → PASS_COUNT=55，`ALL TESTS PASSED`。
- 最终验证：`git diff --check` → 通过（仅有既有 LF/CRLF 提示）。
- 最终验证：临时脚本数量 0。

- 已将最新手写成形 Release 刷新到 `C:\Users\Administrator\Documents\New project\artifacts\publish`。
- 发布 DLL 与最新 Release SHA-256 均为 `D20BDE63339D06E99E21B4EF9DE76FE4E5C93208CCCE8F7608EA3AA046B25BA0`。
- 暂存目录已删除；源码和测试目录未被发布操作覆盖；发布目录内 `.inkboard` 文档哈希保持不变。

- 新增 `PenButtonActionDispatcher`：每个可选动作都有真实回调和明确状态。
- `EditorLayout` 原生/提升事件与根节点回退路径均调用统一分发器。
- `Lasso` 改为真正的临时套索工具；自定义笔尖键可执行；右键有直接菜单/原生提升路径。
- 配置导入会清除旧绑定、拒绝重复 key 和非法 action，并写调试日志。
- 设置面板显示最近执行/阻止结果；保存/加载异常不再静默。
- 当前 Release solution build：0 警告、0 错误；全量测试 `ALL TESTS PASSED`。

- 最终 Release warnings-as-errors 构建：0 警告、0 错误。
- 最终全量测试：PASS_COUNT=56，`ALL TESTS PASSED`。
- `git diff --check`：通过（仅既有 LF/CRLF 提示）；临时脚本 0。
- 最新发布 DLL SHA-256：`F0498A2990802691FADB586D64A81D799FAD4955E4C9AA98025B4C50E3DC97BD`。
- publish 全文件哈希差异 0；`.inkboard` 文档保持原哈希；暂存目录已删除。
- 复核并收敛数位笔按键链路：新增按下动作锁存、Stylus/Promoted Mouse 去重、根节点抬起兜底，重复/长按统一忽略。
- 兼容旧配置的 JSON 数字动作索引，保持版本 2 迁移、备份和日志行为。
- 新增 `PenButtonActionSessionTests`、`PenButtonEventGateTests`，并补充数字 JSON 迁移测试。
- 最终验证：Release warnings-as-errors 构建 0 警告/0 错误；自定义测试 runner 全部通过；`dotnet test .\InkboardPdfStudio.sln --no-restore --nologo` 退出码 0；`git diff --check` 退出码 0。

## 2026-10-19 外部文件打开 + 缩放渲染修复

- 外部文件打开：新增 `SingleInstanceActivation`（互斥体单实例 + 命名管道转发）；`App.OnStartup` 解析命令行文档路径，二次启动转发给主实例并前置窗口；`MainWindow.OpenExternalFiles` 为统一入口。
- 全窗口拖拽：`MainWindow` 挂窗口级 PreviewDragOver/Drop，任意界面拖入 `.pdf`/`.inkboard` 直接按原路径打开（不复制进库，保存写回原文件）；内部拖拽（页面缩略图排序）不受影响。
- 打开语义：文件关联/拖拽走 `MainWindowViewModel.OpenExternalFilesAsync` → `OpenDocumentAsync`（原路径直开）；“打开”对话框维持导入文档库语义不变。
- 缩放白屏/卡顿：连续模式不再清空视口附近的页面位图（回收半径 Buffer+2）；位图按分辨率桶按需重渲染（`ContinuousPageItemViewModel.RenderedScale`），同一桶内缩放不重渲染；白板 World 由 `LayoutTransform` 改为 `RenderTransform` + `WorldExtent` 显式滚动范围，缩放不再全量重排画布视觉树。
- 阈值后内容移位/消失：
  - 连续模式 `DisplayScale` 去掉 `Math.Max(0.5, PageScale)` 钳制，与批注/图形/命中换算统一用 `PageScale`（钳制仅保留在位图渲染分辨率 `GetPageRenderScale`）；
  - `UpdateCurrentPageLayoutMetrics` 回推版面改除以实际渲染比例，不再错算版面；
  - 新增渲染安全上限（约 30000 设备像素）钳制 PDF `PageFitScale/PageZoom` 与白板 `WhiteboardZoom`，杜绝超过 WPF/MIL 坐标范围后笔迹整块消失；
  - 白板滚动范围四周留一个视口余量、`ConstrainWhiteboardViewportCenter` 允许同范围悬出，贴边缩放锚点不再被钳制回拉（对应放宽 `WhiteboardCanvas_ShouldGrowFromContentAndClampBlankPanning` 断言到“仍钳制但允许一个视口悬出”）。
- installer：`Product.wxs` 注册 `.inkboard` ProgId、`.pdf`/`.inkboard` 的 OpenWithProgids（不抢占 .pdf 系统默认）。
- 验证：Debug 构建 0 警告 0 错误；自定义测试全量 `ALL TESTS PASSED`（新增 `ExternalFileActivationTests`）。

## 2026-10-20 笔迹反白 / 状态加载崩溃 / 缩放跳页修复

- 现象定位（含运行日志 `artifacts/publish/inkboard-debug.log` 证据）：
  - `Editable state load failed: NotSupportedException`（CollectionView 跨线程）——延迟加载在后台线程调 `ApplyEditableState`，该方法先清空笔迹字典再改 ObservableCollection，抛异常后整页内容丢失；
  - PDF 页笔迹被渲染成白色（白纸上“消失”）——暗色模式颜色翻转未按文档类型把关，且 `HandwritingStrokeCollectionConverter` 持久化写的是“显示色”（翻白色）而非“作者色”；
  - 缩放中途视图跳到其它页并闪白——缩放的滚动偏移调整触发 ScrollChanged → `SyncContinuousCurrentPageFromViewport` 误判翻页 → `SelectPage` 清空当前页位图。
- 修复：
  1. 着色策略：新增 `IsColorInversionDocument`（回溯父文档类型，内嵌白板期间 DocumentKind 被切成 Whiteboard）；`IsWhiteboardDarkSurface`/`EffectiveWhiteboardBackgroundColor` 仅对白板文档生效，PDF（含批注层内嵌白板）永远保持文档本色。
  2. 持久化：`HandwritingStrokeCollectionConverter` 写作者色（ISF 登记色，缺省回落当前色）；`CreateStrokeCollection` 恢复时登记作者色；不透明度仍取显示色 alpha。
  3. 线程：`LoadEditableStateIfAvailable` 读取后经 `RunOnUiThread` 应用状态，跨线程崩溃不再发生。
  4. 缩放：`PageScrollViewer_OnScrollChanged` 在缩放抑制期内不重算当前页；抑制期拖尾（`ScheduleZoomScrollSyncEnd`，ContextIdle）结束后补一次同步；`SelectPage` 在目标页有缓存位图时不再闪白清空。
- 测试：改写 `WhiteboardThemeMapping_ShouldFlipLightBackgroundInDarkMode`（原先加载的是示例 PDF 却断言翻黑，正是泄漏本身），新增 `InkColorPolicyTests`（PDF 不翻色 / 白板翻色 / 持久化写作者色）。全量 `ALL TESTS PASSED`。
- 注意：历史已存盘的“白色笔迹”是旧版把显示色写进文档造成的，需选中后改回黑色；本次修复保证不再发生。

## 2026-10-20 (续) 缩放闪页 / 滚动丝滑 / 数位笔光标环帧率

- 连续模式缩放“中间闪其他页”：缩放锚点原为 `contentPos*factor` 近似——页间距/边距不随缩放线性变化，每步累积漂移把视口带到别的页。改为几何精确锚点：记录鼠标下的页面与页内坐标，布局后按该页真实位置反推目标偏移（`FindContinuousPageSurfaceAncestor` + `TransformToAncestor`），漂移归零；找不到锚页时回退旧公式。
- 滚动丝滑：新增 `Infrastructure/SmoothScrollController`（滚轮离散步进 → 逐帧指数趋近动画，外部偏移变化自动跟随）；PDF `PageScrollViewer` 与白板 `Viewport` 的无修饰/Shift+滚轮都接入，Ctrl+滚轮缩放不变。
- 数位笔光标环低帧率（鼠标顺、系统笔尖光标顺）：渲染循环里轮询 `Stylus.CurrentStylusDevice.GetPosition` 在渲染上下文中常为 null/过期，回退“提升鼠标位置”（驱动合并、低速率）。改为真实输入事件（MouseMove/StylusMove/InAirMove/TouchMove/Down）以全采样率喂点（`RecordTipHighlightInputPoint`），每帧同步器取最新点渲染；300ms 新鲜度窗口外回退设备/鼠标轮询兜底。
- 验证：输出目录被运行中的实例锁定，改用临时输出目录构建（0 警告 0 错误），产物复制回 tests 常规 bin 后全量 `ALL TESTS PASSED`；临时构建目录已删除。注意：正在运行的实例仍是旧构建，重启后生效。

## 2026-10-27 发布同步

- `artifacts/publish` 已刷新到最新源码（此前 DLL 停留在 10-06，不含 10-19/10-20 的全部修复）。
- 执行 `installer/publish.ps1 -Configuration Release`（应用 + WinTabSidecar 同步发布）。
- 验证：发布 DLL 与 Release 构建 SHA-256 一致（`5E02C5BA…`）；保留文件未受影响——`pdfium.dll`/`libSkiaSharp.dll` 原样、`英文单词1.inkboard` 哈希不变（`8BFB3D56…`）。
- 全内容核对(2026-10-27 补):publish 与 Release 构建逐文件比对 32/32 一致、无陈旧残留;runtimes/x64/x86 目录递归一致;tessdata(chi_sim/eng)哈希一致;WinTabSidecar.dll 与 tools 构建一致。publish 仅多出预期保留件:Sidecar 全套、libSkiaSharp(.dll/.pdb)、pdfium.dll、运行日志、`英文单词1.inkboard`(哈希不变)。
- 清理(2026-10-27):删除 `artifacts/publish-next` ~ `publish-next5` 五个旧测试部署目录(共约 3.2GB,均为历史构建副本,无用户文档/独有文件,删除前已确认无进程占用);`artifacts` 现仅保留 `publish`。

## 2026-11-01 书写跳屏修复（书写层/显示层同步）

- 现象：部分情景下写字出现跳屏；根因是书写期间显示层（视口/滚动）与模型视口中心失去同步，笔末按过期中心回滚。
- 白板修复（`WhiteboardWorkspace.xaml.cs` + XAML、`SmoothScrollController`）：
  - 新增笔画会话 `BeginPointerStroke/EndPointerStroke`：落笔冻结平滑滚动动画（`SmoothScrollController.Stop`），并以显示层为准把模型视口对齐实际视口；收尾延到 `DispatcherPriority.Input`（布局/Render 队列之后），读到画布扩容滚动补偿后的实际视口再回写模型，消除笔画期间被 `ScrollChanged` 屏蔽的回写所积累的漂移；会话号防止迟到收尾误杀下一笔。
  - 笔画期间屏蔽一切延迟视口移动：`RestoreViewport` 入口与内部 Render 回调、`Viewport_ScrollChanged` 钳制回拉回调、`TryRestoreInitialViewportImmediately` 均加 `_isStylusStrokeActive` 检查——扩容后按过期中心排队的“二次恢复”不再执行。
  - 鼠标书写/擦除纳入同级保护：`World_PreviewMouseLeftButtonDown` 书写工具分支、`Begin/EndMouseEraser`、`Begin/EndStylusEraser` 接入笔画会话（此前鼠标笔画完全无保护）。
  - 收尾兜底：`StylusUp`/冒泡 `MouseLeftButtonUp` 改为 `AddHandler(handledEventsToo)` 注册（InkCanvas 收笔可能标记已处理，普通实例处理器收不到会导致保护标志卡死、回写永久失效）；`World_LostMouseCapture` 兜底收尾。
  - 笔画中的滚轮改为直接落偏移（`ScrollByNow`），不再启动逐帧动画（动画帧会在笔下移动页面且不回写模型，事后必然跳屏偿还）。
- PDF 连续模式修复（`PdfWorkspace.xaml.cs`、`ContinuousPageSurface.xaml.cs`）：
  - 落笔/擦除/套索/批注直接选页改为 `SelectPageFromPointerInteraction`：先 `SuppressContinuousScrollIntoViewForPointerInput` 抑制一次 `ScrollContinuousPageIntoView`。原行为在落笔瞬间把新当前页页顶对齐到视口上方 12px——视口中心页≠触碰页时（书写最常见布局）笔尖下内容直接被拉走，这是连续模式“写字跳屏”的主因；被触碰的页面本来就可见，无需对齐。缩略图/页码跳转等导航不受影响（标志在当前输入处理结束即失效）。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`（含 WhiteboardWorkspaceTemplateTests/PdfWorkspaceTemplateTests/HandwritingLayerTemplateTests）；`git diff --check` 通过（仅既有 LF/CRLF 提示）。

## 2026-11-04 白板滚轮不生效修复（SmoothScrollController 自跟随死锁）

- 根因：`SmoothScrollController` 用构造时缓存的目标偏移 + 每帧 `SyncTargetsFromExternalChange`（对比当前偏移与“上次 Apply 读回值”）实现外部变化跟随。视口恢复/扩容补偿/缩放锚定都会在控制器之外移动偏移，而 `_lastApplied` 只在 `Apply` 里更新——首次滚轮时两者不一致，帧首的自跟随把刚加上的滚轮步进清零（目标 := 当前），动画立即以零差距退出、`Apply` 永不执行 → `_lastApplied` 永远追不上 → 此后每一格滚轮都被吞掉。白板初始视口中心非零，必然触发；PDF 在首次翻页/缩放到非零偏移后同样中招。
- 修复（`Infrastructure/SmoothScrollController.cs` 重写）：
  - 删除 `_lastApplied*` 与每帧 `SyncTargetsFromExternalChange`；`ScrollBy` 在空闲时一律从“当前真实偏移”起算（动画进行中则在目标上累加步进，连续滚轮不丢量）。
  - 帧循环只做“当前偏移 → 目标”的指数趋近，不依赖偏移读回时序；`Stop()` 冻结并吸附目标。
- 外部滚动与动画的互斥改为显式停止（程序化定位优先于滚轮动画）：
  - 白板：`ScrollWorldPointToViewportPoint`（恢复/扩容补偿/缩放锚定统一入口）、Space+左键平移开始、触控按下；笔画中的滚轮仍走 `ScrollByNow` 直接落偏移。
  - PDF：`ScrollContinuousPageIntoView`、Ctrl+滚轮缩放锚定、单页平移开始、连续页面内拖动平移（`ContinuousPageSurface` 经 `StopSmoothScroll` 通知工作区）。
  - 生命周期：白板/PDF 的 `Unloaded` 不再把控制器置空（`Loaded` 不会重建，置空会让滚轮静默失效），只停动画。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；改动文件 `git diff --check` 通过。
- 发布同步（2026-11-04）：`artifacts\publish` 已刷新到包含本轮跳屏+滚轮修复的 Release 构建（`installer/publish.ps1 -Configuration Release`）。发布 DLL SHA-256 `A121EB2C…` 与 Release 构建一致；顶层 32/32、runtimes 30/30、x64/x86 各 2/2 逐文件哈希一致；保留件未受影响：`pdfium.dll`/`libSkiaSharp.dll` 原哈希、`英文单词1.inkboard` 哈希不变（`8BFB3D56…`）；发布前确认无 Inkboard/WinTab 进程占用。

## 2026-11-04 拖拽平移卡顿优化（平移渲染缓存）

- 实测定位（临时探针 + `INKBOARD_PAN_BENCH` 自动平移，已移除）：
  - 白板拖拽平移 1302 条笔迹时 **35.1ms/帧（≈28fps）**，空闲帧 8.5ms；隐藏书写层后恢复到 **9.2ms/帧**——瓶颈是 ScrollViewer 改偏移时整棵矢量内容（InkCanvas 笔迹）被重复布局/重绘；
  - `Viewport_ScrollChanged` 应用层逻辑仅 0.6–1.5ms，不是瓶颈；平移期间每帧约 10MB 托管分配来自笔迹重绘。
  - 挂 `BitmapCache` 后平移 **9.0ms/帧**，与空闲一致（约 4 倍提升）。
- 新增 `Infrastructure/PanRenderingCache`：按显示比例（`RenderAtScale`）把元素光栅化一次，平移只做位图位移；带像素预算（≤1600 万像素、单边 ≤8192），超预算自动退回原渲染。
- 白板（`WhiteboardWorkspace`）：
  - 平移（空格+左键、选择工具拖动）按下时建立缓存、抬起/取消时移除；按下→开始拖动之间完成光栅化，不占用拖动帧。
  - 选择工具触控拖动：按下即建立缓存（触控惯性由 `ScrollChanged` 存活 + 400ms 释放计时器撤销）。
  - 平滑滚轮动画期间同样启用缓存（`SmoothScrollController.AnimationStateChanged`），动画结束后移除。
  - 书写落笔（`BeginPointerStroke`）、缩放变化时强制移除缓存，保证实时笔迹与清晰度。
- PDF：
  - 单页平移缓存 `PageStage`；连续模式拖动由工作区统一给**所有与视口相交的已实页面**建立缓存（`ContinuousPageSurface.Attach/DetachPanRenderingCache`）。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；`artifacts\publish` 已刷新（DLL `48E1F4E8…` 与 Release 一致，顶层 32/32、保留件哈希不变）。注：基准测试期间应用按正常行为把 `英文单词1.inkboard` 的视口写回文档（哈希变化为 `6F1208B9…`，内容结构不变）。

## 2026-11-04 工具状态同步 + 启动标签懒加载

- 工具状态（“启动后显示笔、实际按套索工作”）：
  - `LoadToolSettings` 直写 `_selectedTool` 后原先只补发 `InputTool/DisplayedTool`，**漏发 `SelectedTool`**——书写层/连续页书写面的 `SelectedTool` DP 直接绑定该属性，漏发会让笔迹层停留在默认/旧工具（工具栏却已显示新工具）。现补发 `SelectedTool` 并重建工具栏。
  - 文档加载完成（`IsInitializingDocument` 由 true→false）时统一重推 `SelectedTool/InputTool/DisplayedTool`，强制书写层等控件与最终工具值对齐，杜绝“显示与生效工具长期不一致”。
  - 实测（新构建启动并恢复白板）：`DisplayedTool → Pen`、`[InputState] tool=Pen`、画布落笔 `[World] leftDown inputTool=Pen`，显示与生效一致。
- 启动标签懒加载（“每次启动全部文件加载、内存占用高”）：
  - `RestorePreparedSessionAsync` 改为**只完整加载启动时显示的标签页**；其余会话标签保留占位（标题/路径已由 `PrepareDocumentOpen` 就绪），登记到 `_lazyTabLoads`，用户第一次切换过去（点击标签、Ctrl+Tab、快捷键切页、关闭当前标签后的邻近标签）才真正读文档。
  - 懒加载期间标签显示“· 正在打开”；加载失败移除标签并回退首页；加载过程中标签被关闭会立即收尾已载入文档；`CloseTab`/重复标签折叠/规范化等移除路径同步清理懒加载登记。
  - 实测：6 个会话标签启动后日志 `Session restore: active='英文单词1', lazy tabs=5`，进程工作集约 220–235MB（原先前一次旧构建全量打开时为 ~670MB）。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`。

## 2026-11-04 二次定位：「显示笔、实际套索」——侧键手势加固 + 落笔异常探针

- 实测复核（真实应用 + 隔离副本，合成输入）：
  - 启动后 `[Tool] DisplayedTool → Pen`、书写层 `[InputState] tool=Pen`、白板落笔 `[World] leftDown inputTool=Pen` 全部一致；
  - Pen 下鼠标拖动可正常生成白色笔迹并持久化——显示与生效工具在可观测路径上没有分叉。
  - 全量日志中近一个月没有任何 `[Tool] BeginTemporaryLasso` / `[PenButton]` 执行记录，说明套索从未通过这些入口启动过。
- 代码里能产生“套索”的入口只有两处，且都走笔侧键/中键手势：
  1. 笔侧键 `barrel 2` 默认动作＝「选择/套索手势」（`PenButtonMapping.ResolveDefaultAction`），按住侧键落笔即启动套索；
  2. 中键拖动＝套索（`HandleWorkspaceMouseButtonDown` → `BeginMiddleButtonLasso`）。
  用户数位笔确实有 `barrel 2` 键（日志有历史执行记录）。
- 加固（`EditorLayout`）：
  - `WorkspaceHost_PreviewStylusDown` 用 `PenButtonInputService.GetHeldSideButtonName` 校验“此刻物理侧键是否真的按着”；仅凭锁存标志残留不再启动套索，残留状态自动清除并记 `[Gesture] stale pen selection gesture cleared...`；
  - 侧键真正触发套索时记 `[Gesture] tip-down starts selection lasso; heldButton=...`；
  - 文档切换（DataContextChanged）时清除 `_penSelectionButtonIsDown/_isPenButtonSelectionGesture/_stylusTipIsDown` 等锁存状态，避免跨标签页残留。
- 新增落笔异常探针（`HandwritingLayer.LogPenDownAnomalyIfAny`）：笔/荧光笔落笔时若 InkCanvas 不处于 Ink 模式，记录 `[InputState] pen-down anomaly: tool=..., mode=..., inkHitTest=..., suppress=..., temp...`——正常路径永不输出，一旦复现即可锁定真实触发条件。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；已发布（DLL `F0E29BD5…`）。

## 2026-11-04 真正根因：「显示笔、实际套索」= 中键拖动被实现成套索

- 用户补充关键线索：套索是“橙色”的、与切到套索工具的效果不同、笔按键设置里调不出 barrel 2。
- 对应代码：白板提示写的是「拖动/**中键**/空格平移」（`WhiteboardWorkspace.xaml:543`），
  但 `EditorLayout.HandleWorkspaceMouseButtonDown` 把**鼠标中键拖动实现为 `BeginMiddleButtonLasso`**
  ——拖动即画出 `LassoDraft #CC4D4D`（橙红虚线套索，正是用户看到的“橙色套索”），
  而工具一直是笔（临时套索只在拖动瞬间改变高亮）。日志证据：2026-10-01/10-03 多次
  `BeginTemporaryLasso <- EditorLayout.BeginMiddleButtonLasso <- HandleWorkspaceMouseButtonDown`，
  其中一次圈选 1430 条笔迹。用户按界面提示用中键平移 → 得到套索 → “显示笔、实际套索”。
- 修复：
  - 鼠标**中键拖动改为平移**：白板 `Viewport_PreviewMouseDown`（中键或空格+左键）、
    PDF 单页 `PageStage`、PDF 连续页 `SurfaceRoot` 新增中键按下/抬起处理（复用各自 Begin/EndMousePan）；
    `EditorLayout` 删除“中键→套索”拦截。
  - 笔按键识别收紧：`DispatchPenPromotedMouseButton` 只在“事件提升自笔尖（StylusDevice 非空）
    或侧键物理按着”时才按笔按键执行；仅“笔在感应范围”不再把普通鼠标右键/中键当成笔按键，
    避免鼠标中键平移/右键被吞。
  - 侧键手势不再劫持进行中的书写：侧键在落笔后才按下时不切换套索，
    只有“先按住侧键、再落笔”（`WorkspaceHost_PreviewStylusDown`，且物理校验按键确实按着）才启动选择/套索手势。
  - 保留 `[Gesture]` 与 `[InputState] pen-down anomaly` 诊断日志。
- 实测（新发布包）：Pen 工具下中键拖动 = 画布平移、无橙色套索、无 `BeginTemporaryLasso`、工具栏保持笔；
  启动 `DisplayedTool=Pen`、`[InputState] tool=Pen`。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；
  已发布（DLL `BC9D972F…`）。测试期间临时改写的默认工具（曾被点成 Lasso）已恢复为 Pen，
  会话文件中的临时测试标签已清理。

## 2026-11-04 最终根因确认：「初始橙色套索」= InkCanvas EditingMode 漂移到 Select

- 用户反馈“中键应该是套索”“打开软件初始还是橙色套索”；按用户要求恢复中键＝套索
  （回退上一轮的中键平移改动；`EditorLayout.HandleWorkspaceMouseButtonDown` 中键→`BeginMiddleButtonLasso`）。
- 新版异常探针直接抓到现场证据（`artifacts/publish/inkboard-debug.log`）：
  `[InputState] pen-down anomaly: tool=Pen, mode=Select, inkHitTest=True, suppress=False, temp…=False`
  ——工具与显示都是笔，但 **WPF InkCanvas 的 `EditingMode` 实际是 `Select`**（内置“侧键/右键框选”模式），
  拖动即出现橙色虚线选择框。应用层 `_appliedEditingMode` 缓存仍认为已是 `Ink`，
  `ApplyInkCanvasInputState` 因此永远跳过纠正 → 一旦漂移就永久停留，正是“每次打开软件都是橙色套索”。
- 修复（`HandwritingLayer`）：
  1. `ApplyInkCanvasInputState` 改为与实际 DP 值比较（不再只看缓存），每次输入态应用都会纠正漂移；
  2. 新增 `EditingMode` 看门狗（`DependencyPropertyDescriptor.AddValueChanged`）：任何外部改写
     （InkCanvas 内置的 Select/框选）都会清缓存并推迟一拍按当前工具重新对齐，
     记录 `[InputState] editing-mode drift corrected: actual=…, expected=…, tool=…`；
  3. `ResolveExpectedEditingMode()` 与 `ApplyInputState` 的判定保持一致（擦除/会话抑制/工具映射）。
- 实测（新发布包，启动即复现并纠正）：启动阶段连续出现
  `editing-mode drift corrected: actual=Select, expected=Ink, tool=Pen`，随后鼠标拖动正常生成笔迹、
  `pen-down anomaly` 计数为 0——橙色套索不再出现。
- 配套：白板提示文字改为「拖动/空格平移 · 中键套索 · Shift+滚轮横移 · Ctrl+滚轮缩放」
  （中键按用户确认是套索，不再是平移）。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；
  已发布（DLL `6E3D0B9F…`）；测试会话/临时标签已清理，默认工具保持 Pen。

## 2026-11-04 笔尖高亮：屏幕空间独立渲染 + 模式选择（光标环 / 笔尖）

- 问题：笔尖高亮圆环原先画在 `HandwritingLayer` 内部覆盖层（白板世界/PDF 页面容器内），
  随画面滚动、缩放及拖拽平移位图缓存一起移动（平移时被光栅化进缓存，看起来“跟着屏幕跑”）。
- 独立渲染：
  - `HandwritingLayer` 新增 `TipHighlightHost` DP（`Canvas`）：设置后把圆环**换父**到工作区
    **屏幕空间覆盖层**（世界/滚动区之外），每帧用 `InkSurface.TranslatePoint(point, host)` 定位；
    宿主为空时退回内部覆盖层（图层编辑器缩略画布等场景不变）。
  - 白板（`WhiteboardWorkspace`）、PDF 单页与连续页（`PdfWorkspace`）各加一块屏幕空间
    `TipHighlightLayer` Canvas；连续页书写层在 `Surface_Loaded` 时挂到工作区同一块覆盖层。
  - 平移渲染缓存（`PanRenderingCache`）只作用于世界/页面容器，圆环不再被缓存光栅化。
- 模式选择（笔工具设置 → 笔尖高亮）：
  - 新增 `TipHighlightMode`：`Ring`（光标环，原有行为，默认）/ `Tip`（笔尖圆点）。
  - 笔尖圆点直径 = max(笔迹屏幕宽度, 用户配置的**最小显示大小**，4–48px，默认 10px)；
    笔迹再细也不会继续缩小；圆点填充笔迹显示色、外圈 1px **白色细边**、整体不透明度 0.88（环为 0.30）。
  - 设置项 `PenTipHighlightMode` / `PenTipMinimumSize` 持久化到 tool-settings.json；
    `ToolSettingsPopover` 增加“高亮样式”单选与最小显示大小滑杆（仅笔工具且开启高亮时显示）。
- 实测：滚轮滚动内容时词表滚走、圆环留在指针原处；Tip 模式在 2.71 粗细下按 12px 最小尺寸显示
  实心白点（暗色白板下笔色翻白）+ 白边。
- 验证：Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；
  已发布（DLL `D7B4407E…`）；测试用设置/临时标签已清理（恢复默认 Ring / 10px）。

### 笔尖模式改为一体化圆点（白边属于圆点自身）

- 用户反馈：笔尖模式应是在**实心圆点最外层加一圈白、与中心点是一个整体**，而不是一个独立描边环。
- 实现：`TipHighlightVisual` 改为视觉根容器（尺寸/变换/淡入淡出作用于整组），内部三层子元素：
  - `TipHighlightRing`：环模式（空心彩色圆环，原有行为）；
  - `TipHighlightDotOuter`：笔尖模式外层**白色整圆**；
  - `TipHighlightDotInner`：内层**笔色整圆**，按白边厚度（1.5px）内缩 → 白边是圆点自身的最外层。
  - 两种模式按 `TipHighlightMode` 切换子元素可见性；外观更新带缓存，避免逐帧重复写入。
- 实测（红笔 + Tip 模式 + 最小 18px）：屏幕截图确认红点外围白边与圆点连成一体、无悬浮描边。
- 更新 `HandwritingLayerTemplateTests` 断言到新结构（视觉根 + 环/外层/内层三元素）；
  Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；
  已发布（DLL `E8F75CED…`）；测试用笔色/高亮设置已还原（笔色 17,24,39，Ring / 10px）。

## 2026-11-04 PDF 笔尖高亮残影修复

- 现象：PDF 模式下笔尖高亮出现残影（多个指示点/环同时存在、不跟随指针）。
- 根因（两处叠加）：
  1. PDF 工作区多个 `HandwritingLayer`（单页层 + 各连续页层）共用同一块屏幕空间覆盖层
     `TipHighlightLayer`；`CanShowTipHighlight` 只判 `IsLoaded`，**折叠但已加载的书写层**
     仍会按过期布局把指针映射进自身表面，在共享覆盖层上留下不跟随指针的残影环/点；
  2. `IsPointInsideTipHighlightSurface` 留有 ±20px 余量，连续模式页间距（8+24=32px）内
     相邻两页会同时命中，同一覆盖层上出现两个笔尖指示。
- 修复（`HandwritingLayer`）：
  - `CanShowTipHighlight` 增加 `IsVisible` 判定：折叠/隐藏层永不绘制，每帧同步器会自动隐藏残留；
  - 表面内判定改为严格边界（去掉 ±20px），页间隙只命中指针所在页；
  - 屏幕空间宿主、按模式绘制（环 / 一体式笔尖点）逻辑不变。
- 实测：PDF 单页下指针处仅有一个笔尖指示、无静态残影；
  Release `--warnaserror` 构建 0 警告 0 错误；全量测试 68 项 `ALL TESTS PASSED`；
  已发布（DLL `9F053E88…`）；测试用临时 PDF/会话标签已清理（用户笔尖高亮设置保持不变）。

## 2026-11-04 落笔首点残影 / 缩放抽搐 / PDF 默认连续页

- 落笔首点“笔尖残留”：
  - 多页共用的屏幕空间笔尖覆盖层中，各层缓存点只按自身 300ms 新鲜度判定；
    指针换到相邻页/另一书写层后，旧层仍会把上一位置的点画在覆盖层上。
  - `HandwritingLayer` 新增进程级“最后一次指针活动”序号：只有真正收到最新输入的层
    可以使用缓存点，其它层立即隐藏（不再播放 200ms 淡出）。
  - 抬笔时把指示保留在抬笔位置（无屏数位板仍需要悬停光标），新增
    `StylusOutOfRange` 监听：笔真正离开感应范围时立即作废缓存点并撤掉指示，
    不再等 300ms 新鲜度超时 + 淡出。
  - 层级 `PreviewStylusDown` 补记落笔坐标，笔尖指示在接触瞬间对齐第一点；
    书写层卸载/连续页容器回收（DataContext 切换）时清空旧缓存点。
  - 新增 `PenFeedbackSettings`：在主窗口关闭 Windows 自带的笔点按/笔尖涟漪反馈，
    避免系统在落笔点额外留下的短暂笔尖图形。
  - InkCanvas 漂移到内置 Select 时，笔/荧光笔期望 Ink 的场景改为同步纠正，
    第一段输入不再先被框选消费。
- 缩放抽搐：
  - 同一渲染帧内的多个滚轮包合并为一次锚点补偿，不再按各自旧比例重复换算。
  - 补偿前先 `UpdateLayout()` 取得新比例下锚点页的真实位置；单页模式也按页内坐标
    精确锚定（此前只有连续页有几何锚点，单页用 contentPos*factor 近似，居中页每格漂移）。
  - 滚动偏移在同一渲染回合内落定，避免先画旧偏移一帧再修正。
- PDF 默认显示模式改为连续：`PageDisplayMode` 初始值改为 `Continuous`；白板仍强制单页，
  并记住进入白板前的 PDF 模式，打开 PDF 时还原。
- PDF 保存状态只包含真正有笔迹/批注/图形/图片的页，连续页初始化创建的空页不再写入；
  白板仍保留空页，避免“加页但未书写”的页丢失。
- 验证：Release 构建 0 警告/0 错误；全量测试 `ALL TESTS PASSED`。

## 2026-11-06 笔尖残留复测：确认旧构建未替换 + 接触期笔尖弱化

- 用户复测仍看到每笔第一点笔尖残留。检查发现 `artifacts/publish` 仍是 2026-11-04
  修复前的 DLL（当前进程 11:01 启动），上一轮新构建因旧进程长期未退出、后台更新超时
  而没有真正落盘——用户测试的是旧代码。
- 已处理：在旧进程运行中把 `InkboardPdfStudio.exe/.dll` 重命名为 `.old`，再把新构建
  复制回 `artifacts/publish`；运行中的旧窗口不受影响，下一次启动即为新版本。
- 书写体验追加优化（`HandwritingLayer`）：
  - 新增 `_isStylusInContact`：笔/荧光笔接触书写期间，Tip 模式的笔尖点改为
    最大 6px、无白色外圈、0.5 不透明度的同色细点；悬停时恢复原来的白边实心圆点。
  - 接触期首次显示不做 200ms 淡入，直接显示细点，避免第一点出现逐渐变亮的残影。
  - 这样第一点不会再出现一枚明显大于墨迹的“笔尖块”，同时保留无屏数位板需要的
    接触期定位光标；圆环模式与橡皮/套索外观不变。
  - 抬笔由 Up / in-air 包 / `StylusOutOfRange` 三种信号复位接触状态。
- 验证：Release 构建 0 警告/0 错误；全量 68 项测试 `ALL TESTS PASSED`；新 DLL 已复制到
  `artifacts/publish`（等待用户关闭旧窗口后重启生效）。

## 2026-11-06 子图层 / 大图层出笔收笔卡顿

- 用户补充：卡顿主要出现在子图层或笔迹量很大的图层，位置在落笔/收笔。
- 基准（Release、WPF，合成笔迹）：
  - 10000 笔 / 300000 点：旧缩略图管线 `HandwritingStroke 转换 + ISF 编码 + 解码 + 绘制` 约 0.82s；
  - 历史深拷贝全部 Stroke 约 0.28s；压缩 ISF 保存约 0.07s；
  - 活跃缩略图直接绘制仍约 0.40s（但只在提交/切换图层时发生）。
- 修复：
  - 子图层缩略图不再在每一笔 `MarkDocumentDirty` 后全量生成；改为 `CommitEmbeddedLayer`/切换/关闭图层时用**活动 StrokeCollection 直接绘制**，
    不再为 168x82 缩略图做全量转换 + ISF 编解码。
  - `HandwritingLayer` 撤销快照改为压缩 ISF 字节（大集合下比逐 Stroke 深拷贝更快），并改为停笔 400ms 后合并提交；
    `EditorViewModel` 统一历史快照延迟 650ms，签名改用文档变更版本，不再对整页 base64 墨迹和全部标注做全量哈希。
  - 白板扩容检查使用新笔迹的包围盒，不再每笔扫描全部笔迹求内容边界。
  - 白板恢复快照延迟从 1.5s 提高到 3s，避免大文档停笔后立刻做全量序列化。
- 验证：Release 0 警告/0 错误；68 项测试全部通过。当前运行中的是上一版，重启后加载最新构建。

## 2026-11-09 只读位置保存失败（微信/QQ 接收目录）

- 复现路径：双击/拖入微信接收目录中的 PDF 后编辑，保存时 iText 已写好临时文件，
  `File.Copy(temp, originalPath)` 因目录 ACL 拒绝写入抛 `UnauthorizedAccessException`
  （界面显示“无法保存当前文件。Access to the path ... is denied.”）。
- 修复：`EditorViewModel` 的保存链路（同步保存、异步保存、关闭前保存、合并到 PDF）
  在捕获访问被拒/共享冲突时，改为把当前文档复制到文档库根目录，切换标签页路径后重试写入；
  原文件保持不变，并在 UI 线程提示新位置。非访问类 IO 错误（如磁盘已满）仍按原样上抛。
- 联动：文档库导入回调由 `MainWindowViewModel` 注入（所有标签页编辑器共享）；
  重定位后刷新最近文件、标签页会话和文件库列表；页面操作/加页功能在保存后重新读取当前路径，
  避免继续写回旧路径。
- 验证：Debug/Release 构建 0 警告/0 错误；全量测试 `ALL TESTS PASSED`，新增异步/同步重定位与非访问类失败回归测试。

## 2026-12-06 橡皮擦切换后“边写边擦”修复

- 现象：手动选中橡皮擦后再切到钢笔/荧光笔等工具，每一笔既出现新笔迹，又沿笔迹擦除内容，抬笔后新笔迹本身也被删除。
- 根因（`artifacts/publish/inkboard-debug.log` 实证）：数位笔落笔时工作区收到提升出的 `MouseLeftButtonDown`，白板/页面级鼠标擦除与书写层自身的数位笔擦除同时启动；提升出的 `MouseLeftButtonUp` 丢失后，`_isMouseErasing` 与 `HandwritingLayer._isErasingStrokeBatch` 永久残留。切回书写工具时 `IsAnyEraserGestureActive` 仍为 true，日志表现为 `editing-mode drift corrected: actual=Select, expected=EraseByStroke, tool=Pen`，随后每笔都被当成幽灵笔迹删除。
- 修复：
  - 白板、PDF 单页、连续页面三条入口都不再为“数位笔提升出的鼠标事件”重复开启页面级擦除，由书写层统一处理数位笔擦除。
  - 鼠标捕获丢失、Up 事件丢失或工具切换时，统一结束 `_isMouseErasing` 并关闭擦除历史批次；Up/移动分支不再依赖 `IsMouseCaptured` 才收尾。
  - `HandwritingLayer` 在 `SelectedTool` 切换走橡皮擦（且无临时橡皮）时清理全部擦除手势标志与批次，作为最后兜底。
- 验证：Debug/Release 构建 0 警告/0 错误；全量测试 `ALL TESTS PASSED`；新增数位笔提升鼠标不重复开擦除、捕获丢失/工具切换收尾的回归断言。
- 已更新 `artifacts/publish/InkboardPdfStudio.dll`（旧进程仍持有旧 DLL，关闭后重新启动即加载修复版）。

## 2026-12-06 页面上下/左右滚动掉帧优化

- 现象：连续 PDF 页面纵向滚动、单页/连续页横向滚动时略有掉帧和卡顿，页面内容越多越明显。
- 根因与优化：
  1. PDF 滚轮平滑滚动此前没有接入平移渲染缓存（白板已有）。现在动画期间为单页 `PageStage` 或连续模式可见页 `SurfaceRoot` 挂 `BitmapCache`，滚动帧只做位图位移，不再每帧重绘页面位图 + 矢量笔迹；动画结束后延迟 450ms 释放，连续滚轮不会反复光栅化。
  2. 滚动条拖动、触控平移等不经过 `SmoothScrollController` 的滚动源，在 `ScrollChanged` 首次检测到位移时补挂缓存，停止滚动后延迟释放；书写/擦除/选择/拖动/缩放开始时立即停滚动并撤销缓存。
  3. 滚动页码同步不再每帧递归整棵视觉树：连续页 `Loaded/Unloaded` 向 `PdfWorkspace` 登记/注销，同步、缩放锚点、平移缓存都只遍历已实页列表。
  4. 连续页滚动中的当前页切换会更新 `CurrentPageImage/布局` 属性，旧逻辑会顺手拆掉滚动缓存，导致长距离滚动只缓存第一页；动画期间保留缓存（`BitmapCache` 自行失效重绘），并修正工具栏缩放期间遗漏的页码同步抑制标志。
  5. 笔迹进行中滚轮改为直接落偏移（与白板一致），避免动画移动笔尖下的页面、实时笔迹被冻进旧缓存。
- 验证：Debug/Release 构建 0 警告/0 错误；全量测试 `ALL TESTS PASSED`；新增滚轮缓存、已实页登记、交互撤销缓存和书写期间不挂缓存的回归断言。
- 已更新 `artifacts/publish/InkboardPdfStudio.dll`（运行中的旧窗口需重启后生效）。
