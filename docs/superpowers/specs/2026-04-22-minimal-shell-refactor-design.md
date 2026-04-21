# 最小可启动壳体重构设计

## 目标

将当前 `InkboardPdfStudio` 工程从包含 PDF、手写、导出、主题、会话缓存与 WebView2 桥接的复杂原型，重构为一个“最小可启动的 WPF 桌面壳体”。

本次重构的优先级不是保留现有功能，而是：

- 让工程结构显著变薄
- 降低目录层级与依赖关系复杂度
- 删除当前大部分试验性与半成品逻辑
- 重新编译并产出一个可启动的 `exe`

## 当前问题

当前项目的主要复杂度集中在以下文件和目录：

- `src/InkboardPdfStudio/MainWindow.xaml.cs`
- `src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs`
- `src/InkboardPdfStudio/MainWindow.xaml`
- `src/InkboardPdfStudio/PdfViewer`
- `src/InkboardPdfStudio/Services`
- `src/InkboardPdfStudio/Models`

现状问题不是文件数量太多，而是主窗口承担了过多职责：

- UI 布局
- 命令绑定
- PDF 浏览器宿主
- 手写工具逻辑
- 会话持久化
- 文档缓存
- 导出与固化
- 主题切换
- 多文档状态管理

这些职责都堆在一个窗口与一个 ViewModel 附近，导致结构难以继续稳定迭代。

## 已批准路线

采用**方案 1：保留现有工程壳，删到最小可启动**。

这意味着本次重构不追求保留当前业务能力，而是把当前项目收缩为一个轻量桌面程序骨架，后续需要的新功能再以更清晰的结构重新加回去。

## 目标结构

重构后，核心工程只保留最小启动链路所需的文件：

- `src/InkboardPdfStudio/InkboardPdfStudio.csproj`
- `src/InkboardPdfStudio/App.xaml`
- `src/InkboardPdfStudio/App.xaml.cs`
- `src/InkboardPdfStudio/MainWindow.xaml`
- `src/InkboardPdfStudio/MainWindow.xaml.cs`

窗口内容将简化为最小壳体：

- 一个应用标题
- 一个主体说明区域
- 少量说明文字，明确当前是精简后的启动壳

不再保留：

- PDF 打开与渲染
- WebView2 嵌入浏览器
- 手写笔迹逻辑
- 导出与固化
- 主题切换
- 会话保存与恢复
- 多文档管理
- 复杂 Ribbon、工具面板与工作区状态

## 删除范围

以下目录或文件将在重构中移除，因为它们对“最小可启动壳体”目标属于冗余：

- `src/InkboardPdfStudio/ViewModels`
- `src/InkboardPdfStudio/Services`
- `src/InkboardPdfStudio/Models`
- `src/InkboardPdfStudio/Infrastructure`
- `src/InkboardPdfStudio/PdfViewer`
- `src/InkboardPdfStudio/UnsavedChangesDialog.cs`

以下项目依赖和资源配置也将同步移除：

- `Docnet.Core`
- `itext7`
- `itext.bouncy-castle-adapter`
- `Microsoft.Web.WebView2`
- `PdfViewer\**\*` 的内容复制配置
- 对 `artifacts` 的特殊编译移除配置（若重构后不再需要）

## 保留范围

以下内容保留：

- 解决方案文件 `InkboardPdfStudio.sln`
- 主工程目录 `src/InkboardPdfStudio`
- 最小 WPF 启动链路
- 已整理过的工作区辅助文档
- 备份压缩包

## 目录关系优化目标

重构后的工程层级目标是：

1. 工作区顶层只承担解决方案、文档、源码与备份归档
2. `src/InkboardPdfStudio` 内只保留真正参与启动的最小文件
3. 删除为了试验 PDF/批注能力而引入的大量中间层目录
4. 让“打开源码到看到主逻辑”的层级缩短为：
   - 工程文件
   - 应用入口
   - 主窗口

## 实施方式

本次重构将分为三步：

1. 先删除与最小壳体目标无关的目录、文件和依赖
2. 再把 `App.xaml`、`App.xaml.cs`、`MainWindow.xaml`、`MainWindow.xaml.cs` 精简为轻量实现
3. 最后使用 `dotnet build` 重新编译，确认生成可启动的 `exe`

## 编译与交付标准

重构完成后，必须满足以下条件：

- `dotnet build` 成功
- 主工程能够重新产出 `exe`
- 目标路径为：
  - `src/InkboardPdfStudio/bin/Debug/net10.0-windows10.0.19041.0/InkboardPdfStudio.exe`
- 工程目录结构显著收缩
- 主窗口不再依赖旧的 PDF、WebView2、导出、主题与会话逻辑

## 风险与应对

### 风险 1：删除过多导致 WPF 启动链路断裂

应对：

- 保留 `csproj`、`App`、`MainWindow` 四个核心入口文件
- 重构时以“先简化再编译”而不是“先全部删除再猜补”

### 风险 2：项目文件残留旧依赖导致编译失败

应对：

- 同步清理 `PackageReference`
- 同步清理 `Content Include`
- 同步清理失效的编译排除配置

### 风险 3：以后想恢复旧功能时上下文丢失

应对：

- 当前工作区已有备份压缩包
- 本次只把主工程收回到最小壳体，不影响备份归档

## 非目标

本次重构不会做以下事情：

- 不保留原 PDF 批注能力
- 不保留手写或导出主流程
- 不尝试把旧复杂逻辑“拆分重构后继续可用”
- 不在本次内重新设计新的业务模块架构

本次的成功标准不是“旧功能继续工作”，而是“工程大幅瘦身，并重新回到一个清晰、可启动、可继续开发的最小壳体状态”。
