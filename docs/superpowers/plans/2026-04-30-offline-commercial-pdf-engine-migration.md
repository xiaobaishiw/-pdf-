# 离线商业 PDF 引擎迁移实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 用一个可离线运行的商业 PDF SDK 替换当前 iText / PDFtoImage 页面管线，同时保留 WPF 外壳、手写层、OCR、标签页和会话恢复。

**Architecture:** 先建立一个最小的 `PdfEngine` 抽象层，把文档元数据、页面渲染、原生文字命中、注释写入和合并导出都收进统一边界，再把现有 `PdfDocumentService`、`PdfPageImageService`、`PdfTextSelectionService` 和 `PdfHandwritingPersistenceService` 逐个接到这个边界上。UI 层不直接认识商业 SDK，仍然通过当前的 `EditorViewModel` 和 `PdfWorkspace` 工作，这样替换底层时只需要改服务层和少量交互层代码。

**Tech Stack:** WPF, .NET 10, 当前测试 harness, 本地离线商业 PDF SDK（先做 Apryse 预研，保留 Foxit 备用）, 现有 Tesseract OCR。

---

## 非目标

- 不重做首页、Ribbon、标签页、窗口布局。
- 不把 OCR 改成云服务。
- 不把手写、批注、形状、缩略图这些 UI 面板重写成新的交互系统。
- 不在这一步删除 `Tesseract`，它先继续保留为本地 OCR。

## 任务 1：建立商业 SDK 边界并锁定离线 POC

**Files:**
- Create: `src/InkboardPdfStudio/Services/PdfEngine/IPdfEngine.cs`
- Create: `src/InkboardPdfStudio/Services/PdfEngine/PdfEngineCapabilities.cs`
- Create: `src/InkboardPdfStudio/Services/PdfEngine/CommercialPdfEngine.cs`
- Create: `src/InkboardPdfStudio/Services/PdfEngine/PdfEngineFactory.cs`
- Modify: `src/InkboardPdfStudio/InkboardPdfStudio.csproj`
- Create: `tests/InkboardPdfStudio.Tests/Services/Documents/CommercialPdfEngineSmokeTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Program.cs`

- [ ] **Step 1: Write the failing smoke test**

让测试覆盖最小闭环：
- 打开 `LoadInitialDocument()` 生成的样本 PDF。
- 读取页数与第一页布局。
- 渲染第一页为 `ImageSource`。
- 抽取第一页原生文字，确认不是空字符串。
- 暴露引擎能力标志，确认本地引擎支持原生文字、渲染和写回。

- [ ] **Step 2: Run the harness and confirm it fails**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 失败，原因是新的 `PdfEngine` 边界还不存在，或者商业 SDK 还没有接入。

- [ ] **Step 3: Add the minimal engine boundary and package reference**

先把商业 SDK 选择锁进 `CommercialPdfEngine`，要求它只能走本地文件，不允许云 API。  
这里优先试 Apryse；如果 Apryse 的本地 SDK 或授权在当前环境不可用，就在同一个边界里切到 Foxit，但不要把选择逻辑泄露到 UI 层或 ViewModel。

- [ ] **Step 4: Run the smoke test again**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: `CommercialPdfEngineSmokeTests` 通过，且不再依赖 iText / PDFtoImage 的旧实现来完成这条最小闭环。

- [ ] **Step 5: Commit**

```bash
git add src/InkboardPdfStudio/Services/PdfEngine tests/InkboardPdfStudio.Tests/Services/Documents/CommercialPdfEngineSmokeTests.cs src/InkboardPdfStudio/InkboardPdfStudio.csproj tests/InkboardPdfStudio.Tests/Program.cs
git commit -m "feat: add offline commercial pdf engine boundary"
```

## 任务 2：迁移文档元数据、页面渲染和缩略图

**Files:**
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfDocumentService.cs`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfPageImageService.cs`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfThumbnailService.cs`
- Modify: `src/InkboardPdfStudio/Models/PdfPageLayoutInfo.cs`
- Modify: `src/InkboardPdfStudio/Models/PdfDocumentInfo.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfDocumentServiceTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfPageImageServiceTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfThumbnailServiceTests.cs`

- [ ] **Step 1: Write the failing service tests**

把测试目标收紧成三件事：
- `PdfDocumentService` 仍能给出页数、标题、页面尺寸和样本文件标记。
- `PdfPageImageService` 仍能把指定页渲染成 WPF 图片。
- `PdfThumbnailService` 仍能批量产出缩略图，而且每页的缩略图顺序不变。

- [ ] **Step 2: Run the harness and confirm the old path is still active**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 这一步应该暴露旧的 iText / PDFtoImage 依赖，还没有完全切到商业 SDK。

- [ ] **Step 3: Rewire the three services to the engine**

让 `PdfDocumentService` 只负责应用级文档信息，真正的页面大小、页数、旋转、文本可用性都从商业 SDK 读取。  
让 `PdfPageImageService` 只做页面渲染包装。  
让 `PdfThumbnailService` 复用同一套渲染结果，不再自己单独走一套底层管线。

- [ ] **Step 4: Run the harness again**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 文档加载、第一页渲染、缩略图列表都通过，且样本 PDF 的页面顺序和尺寸没有变化。

- [ ] **Step 5: Commit**

```bash
git add src/InkboardPdfStudio/Services/Documents/PdfDocumentService.cs src/InkboardPdfStudio/Services/Documents/PdfPageImageService.cs src/InkboardPdfStudio/Services/Documents/PdfThumbnailService.cs src/InkboardPdfStudio/Models/PdfPageLayoutInfo.cs src/InkboardPdfStudio/Models/PdfDocumentInfo.cs tests/InkboardPdfStudio.Tests/Services/Documents/PdfDocumentServiceTests.cs tests/InkboardPdfStudio.Tests/Services/Documents/PdfPageImageServiceTests.cs tests/InkboardPdfStudio.Tests/Services/Documents/PdfThumbnailServiceTests.cs
git commit -m "feat: route document rendering through commercial pdf engine"
```

## 任务 3：迁移原生文字选择、高亮和 I-beam 悬停光标

**Files:**
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfTextSelectionService.cs`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfTextSelectionResult.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfTextSelectionServiceTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Views/PdfWorkspaceTemplateTests.cs`

- [ ] **Step 1: Write the failing selection tests**

测试要明确验证这几件事：
- 只对原生文字做选择，不把 OCR 当成原生文字。
- 选区高亮是浅蓝填充，不出现外框，也不出现单词级小框。
- `Ctrl+C` 只复制当前选中的原生文字。
- 鼠标悬停在可选文字上时，指针切换成文本选择状态。
- 点在空白区域时仍然可以拖页面。

- [ ] **Step 2: Run the harness and confirm the old boxy selection still fails**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 现有的矩形选区或空白区拖动门槛还没有完全改成商业引擎行为。

- [ ] **Step 3: Replace the old iText-based selection path**

把 `PdfTextSelectionService` 改成直接消费商业 SDK 的原生文字命中和 selection span。  
把 `PdfWorkspace.xaml` 的高亮层改成只画 fill，不画边框，不画每个单词的小方块。  
把 `PdfWorkspace.xaml.cs` 的命中逻辑改成：
- 命中原生文字时进入选字。
- 没命中文字时把手势还给页面拖动。
- 悬停在可选文字上时切成文本光标。

- [ ] **Step 4: Run the harness again**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 选区高亮像普通软件里的文字高亮，不像框选；空白区域还能拖页；复制结果和视觉选区一致。

- [ ] **Step 5: Commit**

```bash
git add src/InkboardPdfStudio/Services/Documents/PdfTextSelectionService.cs src/InkboardPdfStudio/Services/Documents/PdfTextSelectionResult.cs src/InkboardPdfStudio/ViewModels/EditorViewModel.cs src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml src/InkboardPdfStudio/Views/Controls/PdfWorkspace.xaml.cs tests/InkboardPdfStudio.Tests/Services/Documents/PdfTextSelectionServiceTests.cs tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelTests.cs tests/InkboardPdfStudio.Tests/Views/PdfWorkspaceTemplateTests.cs
git commit -m "feat: switch text selection to native pdf spans"
```

## 任务 4：把手写保存和合并切到商业引擎写回路径

**Files:**
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfHandwritingPersistenceService.cs`
- Modify: `src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentState.cs`
- Modify: `src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentStateSerializer.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`
- Modify: `src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml`
- Modify: `src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Services/Documents/PdfHandwritingPersistenceServiceTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Views/HandwritingLayerTemplateTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelHandwritingTests.cs`

- [ ] **Step 1: Write the failing handwriting persistence tests**

测试要覆盖三条主线：
- 保存后重新打开，手写仍然可编辑。
- 合并后，手写变成 PDF 页内容，不再可编辑。
- 从其他 PDF 阅读器打开时，手写内容仍然可见，不会因为坐标系变化而错位。

- [ ] **Step 2: Run the harness and confirm the old iText write path still exists**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 旧的写回路径还在工作，但还没有完全通过商业 SDK 完成保存/合并的一致性迁移。

- [ ] **Step 3: Rework the write path around the commercial SDK**

保留现有手写 JSON payload 作为“可编辑真相”，但把 PDF 文件本身的写入、注释、合并交给商业 SDK。  
合并时要保证：
- 画到 PDF 页内容里的是平滑矢量。
- 保存时仍保留可重新编辑的数据。
- 页面缩放、旋转和重开后坐标一致。

- [ ] **Step 4: Run the harness again**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 保存、重开、合并、跨阅读器可见性都通过，手写层仍然和页面贴合。

- [ ] **Step 5: Commit**

```bash
git add src/InkboardPdfStudio/Services/Documents/PdfHandwritingPersistenceService.cs src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentState.cs src/InkboardPdfStudio/Editor/Ink/HandwritingDocumentStateSerializer.cs src/InkboardPdfStudio/ViewModels/EditorViewModel.cs src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml src/InkboardPdfStudio/Views/Controls/HandwritingLayer.xaml.cs tests/InkboardPdfStudio.Tests/Services/Documents/PdfHandwritingPersistenceServiceTests.cs tests/InkboardPdfStudio.Tests/Views/HandwritingLayerTemplateTests.cs tests/InkboardPdfStudio.Tests/ViewModels/EditorViewModelHandwritingTests.cs
git commit -m "feat: preserve editable handwriting with commercial pdf backend"
```

## 任务 5：清理旧依赖、补部署说明并做全量验收

**Files:**
- Modify: `src/InkboardPdfStudio/InkboardPdfStudio.csproj`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfRenderGate.cs`
- Modify: `src/InkboardPdfStudio/Services/Documents/PdfImageSourceConverter.cs`
- Modify: `docs/Architecture.md`

- [ ] **Step 1: Run the full test harness**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Expected: 除了当前已知的 `MainWindowViewModelTests.Run` 和 `MainWindowViewModelTabTests.Run` 之外，其余与迁移相关的测试都要绿。

- [ ] **Step 2: Remove no-longer-needed legacy references**

把 `itext` / `itext.bouncy-castle-adapter` / `PDFtoImage` 从 `InkboardPdfStudio.csproj` 里删掉，只保留迁移后仍在使用的本地依赖。  
如果 `PdfRenderGate.cs` 和 `PdfImageSourceConverter.cs` 不再有消费者，就一并删掉。

- [ ] **Step 3: Update the architecture doc**

把 `docs/Architecture.md` 改成现在的真实结构：
- 商业 PDF SDK 在底层。
- WPF 只负责壳层和交互。
- 手写和 OCR 仍是独立子系统。
- 离线约束和本地依赖写清楚。

- [ ] **Step 4: Do a real app smoke pass**

启动应用，打开样本 PDF，手动确认：
- 页面能渲染。
- 原生文字能像普通软件一样被选中。
- 高亮是浅蓝填充，不是方框。
- 空白区域还能拖页。
- 手写仍然可见且能保存。

- [ ] **Step 5: Commit**

```bash
git add src/InkboardPdfStudio/InkboardPdfStudio.csproj src/InkboardPdfStudio/Services/Documents/PdfRenderGate.cs src/InkboardPdfStudio/Services/Documents/PdfImageSourceConverter.cs docs/Architecture.md
git commit -m "chore: remove legacy pdf dependencies after engine migration"
```

## 验收标准

- 原生文字选择像普通软件里的高亮选字，不是每个单词一个框。
- 空白区域仍然能拖页面。
- 复制得到的内容与选中文字一致。
- 手写保存、重开、合并都保留现有行为。
- 整个方案能完全离线运行。
- 最终只剩下一个商业 PDF SDK 底层，不再依赖 iText / PDFtoImage 作为主渲染路径。

