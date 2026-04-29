# 真实 PDF 缩略图实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把左侧缩略图从“模拟预览”改成 Windows 原生渲染出来的真实 PDF 页面图像，同时保留页码和当前页标记。

**Architecture:** 新增一个专门的 PDF 缩略图渲染服务，负责把每一页渲染成 `ImageSource`；`EditorViewModel` 只负责生成卡片、接收缩略图结果和处理页面选中状态；`EditorLayout.xaml` 只负责把真实图像绑定到卡片上。这样中间工作区和右侧浮动栏都不需要改动。

**Tech Stack:** .NET 10、WPF、Windows.Data.Pdf、现有测试程序、`dotnet build`、`dotnet test`

---

### Task 1: 补缩略图渲染服务

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\PdfThumbnailPreview.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Services\Documents\IPdfThumbnailService.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Services\Documents\PdfThumbnailService.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Services\Documents\PdfThumbnailServiceTests.cs`

- [ ] 先写一个会失败的测试，确认缩略图服务还不存在或还不会返回真实图片。
- [ ] 运行测试，确认失败点是“服务缺失 / 返回空图像”，不是拼写或引用错误。
- [ ] 实现最小可用的 PDF 页渲染，把每页变成可绑定的 `ImageSource`。
- [ ] 再运行测试，确认服务能返回每页对应的真实缩略图。

### Task 2: 让 ViewModel 接住真实缩略图

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\ThumbnailItem.cs`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorViewModel.cs`
- Modify: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorViewModelTests.cs`

- [ ] 先把测试改成会检查 `ThumbnailItem.PreviewImage` 是否真的被填充。
- [ ] 运行测试，让它先失败，确认当前还是模拟缩略图链路。
- [ ] 增加缩略图服务注入、版本保护和取消保护，避免切换文档时旧结果回写。
- [ ] 让 `EnsureInitialDocumentLoadedAsync()` 完成时，左侧缩略图已经准备好。

### Task 3: 更新左侧模板

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\EditorLayout.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Views\EditorLayoutTemplateTests.cs`

- [ ] 先把模板测试改成检查真实的 `Image` 绑定，而不是旧的模拟几何图形。
- [ ] 运行测试，确认模板还没切到真实预览图。
- [ ] 把缩略图卡片内部改成真正的页面图片显示区，只保留页码和当前页标记。
- [ ] 再运行测试，确认左侧模板已经绑定到真实页面图像。

### Task 4: 最终验证

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Program.cs`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`（如需补 WinRT 依赖）

- [ ] 把新测试挂进测试入口。
- [ ] 跑 `dotnet build` 和 `dotnet test`，确认没有回归。
- [ ] 如果编译器提示缺少 Windows PDF / WinRT 相关引用，只补最小依赖，不碰其他模块。

