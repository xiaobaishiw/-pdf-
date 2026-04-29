# 第 4 轮自动验收报告

日期：2026-04-26  
角色：总控 / 检测对话  
范围：真实 PDF 打开与浏览最小闭环

## 本轮目标

验证以下最小闭环是否真正成立：

1. 应用可启动
2. 编辑器可载入真实 PDF
3. 样例 PDF 可自动生成并用于自动验收
4. 中央工作区显示真实 PDF
5. 页码和缩略图来自真实文档状态

## 已验证通过的部分

### 编译

- 命令：`dotnet build .\InkboardPdfStudio.sln -v minimal`
- 结果：通过，`0` warning，`0` error

### 测试

- 命令：`dotnet run --project .\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
- 结果：`ALL TESTS PASSED`

### 代码层观察

当前代码确实已补进以下能力：

1. `PdfDocumentService`、`PdfFileDialogService`、`SamplePdfGenerator`
2. `EditorViewModel` 中真实文档标题、页数、页码、缩略图状态
3. `PdfWorkspace` 内嵌 `WebView2`
4. 首页与编辑器内的 `Open PDF` 入口

## 未通过项

### P0：应用真机启动未通过，主窗口未成功显示

现象：

1. 启动 `InkboardPdfStudio.exe` 后，进程存在，但 60 秒内没有拿到主窗口句柄。
2. 不论是否设置 `INKBOARD_START_EDITOR=1`，结果一致。
3. `tasklist /v` 只显示隐藏系统窗口 `SystemResourceNotifyWindow`，没有实际主窗口标题。

证据：

- 进程查询结果：
  - `MainWindowHandle = 0`
  - `MainWindowTitle = ""`
- `tasklist /v /fi "imagename eq InkboardPdfStudio.exe"` 结果显示：
  - `Window Title = SystemResourceNotifyWindow`

影响：

- 这是启动级阻塞，意味着本轮功能虽然“能编译、能跑测试”，但在真实桌面上还不能进入可操作状态。
- 因此本轮不能判定为通过。

## 当前判断

综合代码结构与现象，最可疑的根因不是布局，而是**主窗口在显示前被同步初始化卡住**。

关键线索：

1. `MainWindow` 构造函数里同步创建 `MainWindowViewModel`
2. `MainWindowViewModel` 构造函数里同步创建 `EditorViewModel`
3. `EditorViewModel` 构造函数里同步执行 `ApplyDocument(_documentService.LoadInitialDocument())`
4. 这意味着即使只是进入首页，真实 PDF 的样例生成与页数读取也会在窗口显示前发生

因此，若 `LoadInitialDocument()` 或样例 PDF 解析耗时、阻塞或挂起，主窗口就永远不会显示出来。

## 高概率根因候选

### 候选 1：样例 PDF 初始化链路同步阻塞主窗口

风险点：

- `EditorViewModel` 构造阶段同步载入样例文档
- 主窗口句柄在 DataContext 初始化完成前不会真正显示

这与当前“进程活着，但没有主窗口”的现象高度一致。

### 候选 2：自动生成的样例 PDF 对当前解析器并不稳定

风险点：

- 样例 PDF 由手工拼装字节生成
- 页数读取依赖当前 PDF 解析器
- 若样例文件结构对解析器不友好，可能导致初始化卡顿或异常

## 次级问题

### P2：界面文案语言回退为英文

现象：

- `HomeView.xaml` 与 `PdfWorkspace.xaml` 中新增按钮和提示大量改为英文，如：
  - `Open PDF`
  - `Open Editor`
  - `Recent Files`
  - `Current page`
  - `Previous`
  - `Next`

影响：

- 与用户“以后写稿全部改成中文”的要求不一致。
- 这不是本轮的最高阻塞，但应在运行问题修复后一起纠正。

## 下一轮修复建议

1. 不要在 `EditorViewModel` 构造函数中同步加载样例 PDF。
2. 把样例文档加载延后到真正进入编辑器后，或改成异步初始化。
3. 样例 PDF 生成方式应优先使用稳定生成器，而不是高风险的手工字节拼装。
4. 保证即使样例文档加载失败，主窗口也必须先显示，再给出可见错误态。
5. 修复后再做真机验收：
   - 首页启动
   - 直接进编辑器
   - 样例 PDF 自动加载
   - 手动打开 PDF
   - 页码/缩略图切换
