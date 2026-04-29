# 可编辑手写保存与合并 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把手写层做成一套能保存、能重开、能合并压平的 PDF 编辑流程，保存后仍可继续编辑，只有点击“合并”才把字迹变成不可编辑的最终 PDF 内容。

**Architecture:** 现有 `PdfWorkspace` 继续只负责 PDF 页面显示、页码和文本/OCR 选区；新增的手写层单独放在透明覆盖层里，负责采集笔迹、橡皮擦和选择操作。`EditorViewModel` 只维护当前页的手写状态、工具模式和命令，不直接处理像素渲染；真正的 PDF 写回、恢复和压平交给独立的 `PdfHandwritingPersistenceService`。保存时，编辑层数据写入 PDF 本体中的附加文件，同时保留标准 PDF 注释层做兼容；合并时，把向量笔迹画回页面内容并清掉可编辑数据。

**Tech Stack:** WPF、.NET 10、现有 iText 9.6、`System.Text.Json`、WPF `InkCanvas` / `StrokeCollection`、现有测试壳。

---

### Task 1: 定义手写数据模型和序列化

**Files:**
- Create: `src/InkboardPdfStudio/Editor/Ink/HandwritingPoint.cs`
- Create: `src/InkboardPdfStudio/Editor/Ink/HandwritingStroke.cs`
- Create: `src/InkboardPdfStudio/Editor/Ink/HandwritingPageState.cs`
- Create: `src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentState.cs`
- Create: `src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentStateSerializer.cs`
- Modify: `src/InkboardPdfStudio/Editor/Core/ToolSettingsState.cs`
- Add: `tests/InkboardPdfStudio.Tests/Editor/Ink/HandwritingDocumentStateTests.cs`

- [ ] **Step 1: 写会失败的测试**

```csharp
var state = new HandwritingDocumentState(
    "C:\\docs\\sample.pdf",
    new[]
    {
        new HandwritingPageState(
            1,
            new[]
            {
                new HandwritingStroke(
                    1,
                    EditorToolKind.Pen,
                    Colors.DarkRed,
                    2.5,
                    1.0,
                    true,
                    new[]
                    {
                        new HandwritingPoint(10, 20, 0.55, 0),
                        new HandwritingPoint(16, 28, 0.61, 16),
                    })
            })
    });

var json = HandwritingDocumentStateSerializer.Serialize(state);
var restored = HandwritingDocumentStateSerializer.Deserialize(json);

TestAssert.Equal(state.SourcePath, restored.SourcePath);
TestAssert.Equal(1, restored.Pages.Count);
TestAssert.Equal(2, restored.Pages[0].Strokes[0].Points.Count);
TestAssert.Equal(16, restored.Pages[0].Strokes[0].Points[1].X);
```

- [ ] **Step 2: 先跑测试确认当前还失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: `HandwritingDocumentStateTests` 失败，因为序列化器和模型还没补齐。

- [ ] **Step 3: 写最小实现**

实现一组只做数据承载的 `record`，再补一个 `HandwritingDocumentStateSerializer`，用 `System.Text.Json` 读写页面、笔迹点、颜色、粗细和透明度。`ToolSettingsState` 只加默认值/便捷构造，不改现有语义。

- [ ] **Step 4: 再跑测试确认通过**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 新增的手写模型测试通过，现有测试不回退。

### Task 2: 增加透明手写覆盖层

**Files:**
- Create: `src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml`
- Create: `src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml.cs`
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml.cs`
- Add: `tests/InkboardPdfStudio.Tests/Views/HandwritingLayerTemplateTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Views/PdfWorkspaceTemplateTests.cs`

- [ ] **Step 1: 写会失败的测试**

```csharp
TestAssert.True(
    document.Descendants(ns + "InkCanvas").Any(),
    "PDF 工作区上方应该有一层透明的手写编辑层。");

TestAssert.True(
    source.Contains("SelectedTool") &&
    source.Contains("IsRecognitionModeEnabled"),
    "手写层必须沿用现有工具模式，而不是把文本识别逻辑打散。");
```

- [ ] **Step 2: 先跑测试确认当前还失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 模板测试先失败，因为覆盖层和绑定还不存在。

- [ ] **Step 3: 写最小实现**

在 `PdfWorkspace` 的页面容器上方加一个透明 `HandwritingLayer`，用 `InkCanvas` 负责展示和编辑当前页笔迹。覆盖层只吃手写相关输入，滚轮仍交给页面滚动；缩放时按当前页显示尺寸重新映射笔迹坐标，保证笔迹始终贴着页面，不跟着屏幕跑偏。

- [ ] **Step 4: 再跑测试确认通过**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 覆盖层模板测试通过，文本 OCR 和页面选区的现有测试保持绿灯。

### Task 3: 接入编辑器命令和工具路由

**Files:**
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`
- Modify: `src/InkboardPdfStudio/Views/Controls/RibbonToolbar.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/ToolSettingsPopover.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/FloatingToolbar.xaml.cs`
- Add: `tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelHandwritingTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Views/RibbonToolbarTemplateTests.cs`

- [ ] **Step 1: 写会失败的测试**

```csharp
var viewModel = CreateViewModel();

TestAssert.True(viewModel.SaveDocumentCommand is not null);
TestAssert.True(viewModel.MergeDocumentCommand is not null);
TestAssert.True(viewModel.SelectedTool == EditorToolKind.Select);
```

- [ ] **Step 2: 先跑测试确认当前还失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 由于还没有保存/合并命令，新的 ViewModel 测试会失败。

- [ ] **Step 3: 写最小实现**

在 `EditorViewModel` 里增加 `SaveDocumentCommand`、`MergeDocumentCommand`、`UndoHandwritingCommand`、`RedoHandwritingCommand` 和当前页手写状态入口。`RibbonToolbar` 里的“保存”“合并”按钮直接绑定到这些命令；工具切换仍然沿用现有 `SelectedTool`，但只有画笔、高亮、橡皮擦、套索会驱动手写层，`Select` 继续保留给现有文本选取流程。

- [ ] **Step 4: 再跑测试确认通过**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: ViewModel 命令测试通过，Ribbon 绑定测试继续通过。

### Task 4: 把编辑层写进 PDF 本体并支持重开恢复

**Files:**
- Create: `src/InkboardPdfStudio/Services/Documents/IHandwritingPersistenceService.cs`
- Create: `src/InkboardPdfStudio/Services/Documents/PdfHandwritingPersistenceService.cs`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfDocumentService.cs`
- Modify: `src/InkboardPdfStudio/InkboardPdfStudio.csproj`
- Add: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfHandwritingPersistenceServiceTests.cs`

- [ ] **Step 1: 写会失败的测试**

```csharp
var service = new PdfHandwritingPersistenceService();
var restored = service.LoadEditableState(pdfPath);

TestAssert.True(restored.Pages.Count > 0);
TestAssert.Equal(2, restored.Pages[0].Strokes.Count);
```

- [ ] **Step 2: 先跑测试确认当前还失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 持久化测试失败，因为还没有保存与恢复实现。

- [ ] **Step 3: 写最小实现**

保存时先把 `HandwritingDocumentState` 序列化成 JSON，再用 iText 的 `PdfFileSpec.CreateEmbeddedFileSpec(...)` 创建一个内嵌文件，挂到 `PdfDocument.AddAssociatedFile("InkboardHandwriting.json", fileSpec)` 上；同时给每一页写一个兼容性的标准 `Ink` 注释层。恢复时优先读内嵌 JSON，缺失时再看页面注释层。这里的 JSON 是编辑层的唯一真源，页面注释层只是兼容和兜底。

示意代码：

```csharp
using var reader = new PdfReader(pdfPath);
using var writer = new PdfWriter(tempPath);
using var pdf = new PdfDocument(reader, writer);

var payload = JsonSerializer.SerializeToUtf8Bytes(state, HandwritingJsonOptions.Default);
var fileSpec = PdfFileSpec.CreateEmbeddedFileSpec(
    pdf,
    payload,
    "Inkboard handwriting",
    "Inkboard handwriting",
    PdfName.ApplicationJson);

pdf.AddAssociatedFile("InkboardHandwriting.json", fileSpec);
pdf.Close();
File.Copy(tempPath, pdfPath, overwrite: true);
```

- [ ] **Step 4: 再跑测试确认通过**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 保存/恢复测试通过，重新打开同一 PDF 后仍能拿回可编辑笔迹。

### Task 5: 合并压平与最终回归

**Files:**
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfHandwritingPersistenceService.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`
- Add: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfHandwritingMergeTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Program.cs`

- [ ] **Step 1: 写会失败的测试**

```csharp
service.MergeIntoPdf(pdfPath, state);

TestAssert.True(File.Exists(pdfPath));
TestAssert.True(service.LoadEditableState(pdfPath).Pages.Count == 0);
```

- [ ] **Step 2: 先跑测试确认当前还失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 合并测试失败，因为还没有真正把笔迹压平回 PDF。

- [ ] **Step 3: 写最小实现**

把每一页的笔迹按页面尺寸映射回 PDF 坐标，用 `PdfCanvas` 画出向量路径，线帽和线连接都用圆角，透明度按工具设置写入。合并完成后删除附加文件和编辑层 JSON，只留下最终 PDF 内容。`EditorViewModel` 的合并命令只负责把当前编辑状态交给服务，不做额外 UI 提示。

- [ ] **Step 4: 跑完整回归**

Run:
`dotnet build InkboardPdfStudio.sln`
`dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 编译和测试都通过，现有 PDF 渲染、OCR、页码导航、缩略图和文本选区都不回退。

### 覆盖检查

- 保存会把可编辑笔迹写进 PDF 本体。
- 重开会自动恢复可编辑笔迹。
- 合并只做一次性压平，不再保留可编辑层。
- 手写层不新增状态提示条。
- 现有 OCR、文本选区和页面导航逻辑保持原样。

