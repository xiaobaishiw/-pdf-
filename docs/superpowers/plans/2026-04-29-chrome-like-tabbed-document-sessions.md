# Chrome-like Tabbed Document Sessions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 把主窗口改成 Chrome 风格多标签会话管理，同一路径只保留一个标签页，标签之间完全隔离，关闭最后一个标签页后回到首页，并在启动时恢复上次打开的标签组。

**Architecture:** `MainWindowViewModel` 继续做主窗口外壳，但它不再只持有一个编辑器实例，而是持有标签集合、当前激活标签和会话存储入口。每个 `DocumentTabViewModel` 包一份独立的 `EditorViewModel`，这样页面、缩放、手写、OCR 和未保存状态都不会串台。`DocumentSessionStore` 只保存标签顺序和最后激活的文档路径，负责把上次关闭时的标签组恢复回来；窗口位置仍然沿用现有的 `WindowPlacementStore`。

**Tech Stack:** WPF、.NET 10、现有 MVVM 基类、`System.Text.Json`、现有 PDF/手写/OCR 服务、现有自定义测试运行器。

---

### Task 1: 先把标签页规则写成失败测试

**Files:**
- Create: `tests/InkboardPdfStudio.Tests/ViewModels/MainWindowViewModelTabTests.cs`
- Modify: `tests/InkboardPdfStudio.Tests/Program.cs`

- [ ] **Step 1: 写失败测试**

```csharp
public static void Run()
{
    MainWindowViewModel_ShouldExposeDocumentTabsAndActiveTab();
    OpenDocument_ShouldReuseExistingTabForSamePath();
    CloseLastTab_ShouldReturnToHomeView();
}
```

- [ ] **Step 2: 先运行一次确认它失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: fail，因为 `DocumentTabs` / `ActiveTab` / `OpenDocument(string)` 这类多标签页 API 还不存在。

- [ ] **Step 3: 只写最小测试辅助，不写实现**

```csharp
private static MainWindowViewModel CreateViewModel()
{
    var home = new HomeViewModel();
    var editor = TestEditorViewModelFactory.Create();
    return new MainWindowViewModel(home, editor);
}
```

- [ ] **Step 4: 再运行一次确认还是失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: fail，失败点应当来自标签页缺失，而不是语法或测试框架错误。

- [ ] **Step 5: 先不提交代码，继续下一任务**

---

### Task 2: 补会话快照和磁盘存储

**Files:**
- Create: `src/InkboardPdfStudio/Models/DocumentTabSessionSnapshot.cs`
- Create: `src/InkboardPdfStudio/Services/Documents/IDocumentSessionStore.cs`
- Create: `src/InkboardPdfStudio/Services/Documents/DocumentSessionStore.cs`
- Modify: `src/InkboardPdfStudio/InkboardPdfStudio.csproj`

- [ ] **Step 1: 写一个能保存和恢复标签组的快照模型**

```csharp
public sealed record DocumentTabSessionSnapshot(
    IReadOnlyList<string> OpenDocumentPaths,
    string? ActiveDocumentPath);
```

- [ ] **Step 2: 先跑测试，确认没有实现时会失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`
Expected: fail，因为 `DocumentSessionStore` 还没接上。

- [ ] **Step 3: 实现本地 JSON 读写**

```csharp
public interface IDocumentSessionStore
{
    DocumentTabSessionSnapshot? Load();
    void Save(DocumentTabSessionSnapshot snapshot);
}
```

- [ ] **Step 4: 再跑测试和构建**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Run: `dotnet build InkboardPdfStudio.sln`

Expected: 通过，且存储位置默认落到 `%LOCALAPPDATA%\\InkboardPdfStudio\\document-session.json`。

---

### Task 3: 引入 `DocumentTabViewModel` 并改造主窗口管理器

**Files:**
- Create: `src/InkboardPdfStudio/ViewModels/DocumentTabViewModel.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/EditorViewModel.cs`

- [ ] **Step 1: 先补一个新的标签页视图模型**

```csharp
public sealed class DocumentTabViewModel : ObservableObject
{
    public Guid TabId { get; }
    public string FilePath { get; }
    public string Title { get; }
    public bool IsActive { get; set; }
    public bool HasUnsavedChanges { get; }
    public EditorViewModel Editor { get; }
}
```

- [ ] **Step 2: 让 `MainWindowViewModel` 暴露标签集合和激活标签**

```csharp
public ObservableCollection<DocumentTabViewModel> DocumentTabs { get; }
public DocumentTabViewModel? ActiveTab { get; private set; }
public object CurrentViewModel => ActiveTab?.Editor ?? Home;
```

- [ ] **Step 3: 把打开同一路径时复用标签页的行为补进去**

```csharp
public void OpenDocument(string path);
public void CloseTab(DocumentTabViewModel tab);
public void ActivateTab(DocumentTabViewModel tab);
```

- [ ] **Step 4: 运行标签页测试，确认能从红灯变绿灯**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

---

### Task 4: 更新主窗口和首页入口

**Files:**
- Modify: `src/InkboardPdfStudio/MainWindow.xaml`
- Modify: `src/InkboardPdfStudio/MainWindow.xaml.cs`
- Modify: `src/InkboardPdfStudio/Views/HomeView.xaml`
- Create: `src/InkboardPdfStudio/Views/Controls/DocumentTabStrip.xaml`
- Create: `src/InkboardPdfStudio/Views/Controls/DocumentTabStrip.xaml.cs`

- [ ] **Step 1: 把顶部改成标签栏 + 当前内容**
- [ ] **Step 2: 首页最近文件按钮改成传入文件项**
- [ ] **Step 3: 补关闭最后一个标签页回首页的界面切换**
- [ ] **Step 4: 给标签栏加拖拽重排和关闭按钮**
- [ ] **Step 5: 跑视图模板测试，确认 XAML 没写坏**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

---

### Task 5: 会话恢复、关闭提示和最终验证

**Files:**
- Modify: `src/InkboardPdfStudio/MainWindow.xaml.cs`
- Modify: `src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs`
- Create or update: `tests/InkboardPdfStudio.Tests/ViewModels/MainWindowViewModelTabTests.cs`

- [ ] **Step 1: 关闭窗口前按标签逐个处理未保存内容**
- [ ] **Step 2: 保存当前标签组会话**
- [ ] **Step 3: 启动时恢复上次关闭的标签顺序和激活项**
- [ ] **Step 4: 跑完整测试和解决残余失败**

Run: `dotnet run --project tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj`

Run: `dotnet build InkboardPdfStudio.sln`

---

### 自检清单

- [ ] 每个标签页都有独立的 `EditorViewModel`
- [ ] 同一路径不会生成重复标签页
- [ ] 关闭最后一个标签页后回首页
- [ ] 最近文件和标签打开逻辑共用同一套入口
- [ ] 关闭和恢复逻辑不会改动窗口位置存储
- [ ] 测试和构建都通过
