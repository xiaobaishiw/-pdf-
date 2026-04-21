# 最小可启动壳体重构实施计划

> **给代理执行者：** 必须使用 `superpowers:subagent-driven-development`（推荐）或 `superpowers:executing-plans` 来逐项执行本计划。步骤使用 `- [ ]` 复选框格式跟踪。

**目标：** 将 `InkboardPdfStudio` 从复杂原型收缩为最小可启动的 WPF 壳体，并重新编译产出可启动的 `exe`。

**架构：** 本次重构先用 Git 建立一个重构前快照，再删除 PDF/手写/导出/WebView2 等旧能力对应的目录、依赖与资源配置，最后将应用入口和主窗口改写成最小实现。收尾以 `dotnet build` 和 `exe` 路径校验作为交付标准。

**技术栈：** Git、PowerShell、.NET 10、WPF、`dotnet build`

---

## 文件结构与职责

- Modify: `C:\Users\Administrator\Documents\New project\.gitignore`
  - 忽略构建输出、Git 本机缓存和备份压缩包，避免污染仓库
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`
  - 去掉 PDF、导出、WebView2 等旧依赖，保留最小 WPF 工程配置
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml`
  - 保留最小应用入口资源定义
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml.cs`
  - 保留最小应用入口代码
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
  - 改为最小壳体窗口布局
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`
  - 改为仅负责初始化窗口的轻量代码后置
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Services`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\PdfViewer`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\UnsavedChangesDialog.cs`

### 任务 1：整理 Git 忽略规则并建立重构前快照

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\.gitignore`

- [ ] **步骤 1：将 `.gitignore` 更新为只跟踪真正有价值的工程文件**

```gitignore
bin/
obj/
buildtmp/
_buildtemp/
artifacts/
src/**/bin/
src/**/obj/
src/**/artifacts/
.appdata/
.dotnet-cli/
.dotnet-home/
.edge-profile/
.edge-profile-test/
.nuget/
backups/*.zip
```

- [ ] **步骤 2：检查 `.gitignore` 内容**

运行：

```powershell
Get-Content 'C:\Users\Administrator\Documents\New project\.gitignore'
```

预期：
- 输出包含 `.nuget/`
- 输出包含 `.edge-profile/`
- 输出包含 `backups/*.zip`

- [ ] **步骤 3：确认 Git 仓库状态只保留源码、文档和项目文件**

运行：

```powershell
git status --short --branch
```

预期：
- 顶部显示 `## main`
- 不再出现 `.nuget/`、`.edge-profile/`、`.dotnet-cli/` 这类本机缓存目录

- [ ] **步骤 4：提交重构前快照**

运行：

```powershell
git add .gitignore README.md NuGet.Config InkboardPdfStudio.sln docs src test.pdf
git commit -m "chore: snapshot prototype before shell refactor"
```

预期：
- 成功创建首个提交
- 提交信息为 `chore: snapshot prototype before shell refactor`

### 任务 2：把工程配置缩减到最小 WPF 壳体

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml.cs`

- [ ] **步骤 1：将项目文件改成最小 WPF 工程配置**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <SupportedOSPlatformVersion>10.0.19041.0</SupportedOSPlatformVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <UseWPF>true</UseWPF>
    <RootNamespace>InkboardPdfStudio</RootNamespace>
    <AssemblyName>InkboardPdfStudio</AssemblyName>
    <AssemblyInformationalVersion>minimal-shell-0.1</AssemblyInformationalVersion>
  </PropertyGroup>
</Project>
```

- [ ] **步骤 2：将 `App.xaml` 精简为最小入口**

```xml
<Application x:Class="InkboardPdfStudio.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             StartupUri="MainWindow.xaml">
    <Application.Resources>
    </Application.Resources>
</Application>
```

- [ ] **步骤 3：将 `App.xaml.cs` 精简为最小应用类**

```csharp
namespace InkboardPdfStudio;

public partial class App : System.Windows.Application
{
}
```

- [ ] **步骤 4：检查这三个文件内容**

运行：

```powershell
Get-Content 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj'
Get-Content 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml'
Get-Content 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml.cs'
```

预期：
- `csproj` 中不再出现 `PackageReference`
- `App.xaml` 仍以 `StartupUri="MainWindow.xaml"` 启动
- `App.xaml.cs` 只保留最小 `App` 类

### 任务 3：将主窗口改写为最小壳体并移除旧目录

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Services`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\PdfViewer`
- Delete: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\UnsavedChangesDialog.cs`

- [ ] **步骤 1：将 `MainWindow.xaml` 改为最小可启动界面**

```xml
<Window x:Class="InkboardPdfStudio.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Inkboard PDF Studio"
        Height="520"
        Width="860"
        MinHeight="420"
        MinWidth="720"
        WindowStartupLocation="CenterScreen">
    <Grid Background="#F5F7FA">
        <Border Margin="24"
                Padding="28"
                Background="White"
                CornerRadius="16"
                BorderBrush="#D7DEE7"
                BorderThickness="1">
            <StackPanel>
                <TextBlock Text="Inkboard PDF Studio"
                           FontSize="30"
                           FontWeight="SemiBold"
                           Foreground="#1F2937" />
                <TextBlock Margin="0,12,0,0"
                           Text="当前工程已被收缩为最小可启动壳体。"
                           FontSize="16"
                           Foreground="#334155" />
                <TextBlock Margin="0,8,0,0"
                           Text="旧版 PDF、手写、导出与主题逻辑已全部移除，后续功能将从这个更清晰的起点重新搭建。"
                           TextWrapping="Wrap"
                           FontSize="14"
                           Foreground="#475569" />
                <Border Margin="0,24,0,0"
                        Padding="16"
                        Background="#EEF4FF"
                        CornerRadius="12">
                    <TextBlock Text="重构目标：保证应用可启动、工程更轻、目录更浅、后续更容易继续开发。"
                               TextWrapping="Wrap"
                               FontSize="13"
                               Foreground="#1D4ED8" />
                </Border>
            </StackPanel>
        </Border>
    </Grid>
</Window>
```

- [ ] **步骤 2：将 `MainWindow.xaml.cs` 改为最小窗口后置**

```csharp
namespace InkboardPdfStudio;

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
    }
}
```

- [ ] **步骤 3：删除旧功能目录与文件**

运行：

```powershell
[System.IO.Directory]::Delete('C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels', $true)
[System.IO.Directory]::Delete('C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Services', $true)
[System.IO.Directory]::Delete('C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models', $true)
[System.IO.Directory]::Delete('C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure', $true)
[System.IO.Directory]::Delete('C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\PdfViewer', $true)
Remove-Item -LiteralPath 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\UnsavedChangesDialog.cs' -Force
```

预期：
- 上述目录和文件全部移除
- `src/InkboardPdfStudio` 只剩最小启动链路文件和重建后的 `bin/obj` 输出目录

- [ ] **步骤 4：检查主工程目录层级**

运行：

```powershell
Get-ChildItem 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio' -Force |
    Select-Object Name, Mode
```

预期：
- 输出不再包含 `ViewModels`、`Services`、`Models`、`Infrastructure`、`PdfViewer`
- 输出仍包含 `InkboardPdfStudio.csproj`、`App.xaml`、`App.xaml.cs`、`MainWindow.xaml`、`MainWindow.xaml.cs`

### 任务 4：重新编译并验证产物

**Files:**
- Test: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`

- [ ] **步骤 1：构建最小壳体工程**

运行：

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
```

预期：
- 输出包含 `Build succeeded.`
- 退出码为 `0`

- [ ] **步骤 2：验证 exe 已生成**

运行：

```powershell
Test-Path 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

预期：
- 输出 `True`

- [ ] **步骤 3：查看最终 Git 变更并提交重构结果**

运行：

```powershell
git status --short
git add .gitignore docs/superpowers/specs docs/superpowers/plans src/InkboardPdfStudio
git commit -m "refactor: reduce app to minimal WPF shell"
```

预期：
- `git status --short` 能看到重构后的目录删除与文件修改
- 成功创建第二个提交

- [ ] **步骤 4：记录最终可启动路径**

运行：

```powershell
Get-Item 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe' |
    Select-Object FullName, Length
```

预期：
- 输出 `InkboardPdfStudio.exe` 的完整路径
- `Length` 大于 `0`
