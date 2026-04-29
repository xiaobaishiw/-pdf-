# V0 编辑器骨架 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在当前最小可启动壳体之上，搭出一个可继续扩展的 PDF 编辑器平台骨架，包括主界面布局、基础状态模型、命令入口和可测试的 ViewModel 结构。

**Architecture:** 本阶段不实现真正的 PDF 整理、编辑或导出能力，只建立“编辑器平台”本身。实现方式是重新引入轻量 MVVM 基础设施、为主窗口建立可测试的骨架状态模型，并把主窗口改造成顶部工具区、左侧页面栏、中间工作区、右侧属性栏、底部状态栏的稳定布局。

**Tech Stack:** .NET 10、WPF、xUnit、MVVM、`dotnet build`、`dotnet test`

---

## 文件结构与职责

- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
  - 测试项目，负责运行 ViewModel 和状态模型测试
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`
  - 验证 V0 骨架的默认状态和命令行为
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
  - 提供最小属性通知基类
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`
  - 提供最小命令实现
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\ShellActionItem.cs`
  - 表示顶部工具区动作项
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\PageThumbnailItem.cs`
  - 表示左侧页面栏项
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\InspectorFieldItem.cs`
  - 表示右侧属性栏字段项
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
  - 统一承载 V0 骨架界面的状态、示例数据和命令入口
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`
  - 确保主项目支持新的 MVVM 文件结构
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
  - 改造成多区域编辑器平台布局
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`
  - 负责绑定 ViewModel

### Task 1: 建立可测试的骨架基础设施

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`

- [ ] **Step 1: 创建测试项目文件**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\InkboardPdfStudio\InkboardPdfStudio.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: 创建属性通知基类**

```csharp
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace InkboardPdfStudio.Infrastructure;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
```

- [ ] **Step 3: 创建最小命令实现**

```csharp
using System.Windows.Input;

namespace InkboardPdfStudio.Infrastructure;

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => _execute();

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
```

- [ ] **Step 4: 运行构建以确认基础设施文件可编译**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
```

Expected:
- `Build succeeded.`

- [ ] **Step 5: Commit**

```bash
git add tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj src/InkboardPdfStudio/Infrastructure/ObservableObject.cs src/InkboardPdfStudio/Infrastructure/RelayCommand.cs
git commit -m "test: add shell infrastructure foundation"
```

### Task 2: 定义编辑器骨架状态模型并写测试

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\ShellActionItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\PageThumbnailItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\InspectorFieldItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`

- [ ] **Step 1: 先写 ViewModel 测试**

```csharp
using InkboardPdfStudio.ViewModels;
using Xunit;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void Constructor_ShouldExposeDefaultEditorShellState()
    {
        var viewModel = new MainWindowViewModel();

        Assert.Equal("Inkboard PDF Studio", viewModel.WindowTitle);
        Assert.Equal("未打开文档", viewModel.DocumentTitle);
        Assert.Equal("V0 编辑器骨架已加载", viewModel.StatusText);
        Assert.Equal(6, viewModel.ToolbarActions.Count);
        Assert.Equal(4, viewModel.PageItems.Count);
        Assert.Equal(4, viewModel.InspectorFields.Count);
        Assert.Equal("第 1 页", viewModel.ActivePageLabel);
    }

    [Fact]
    public void SelectPageCommand_ShouldUpdateActivePage()
    {
        var viewModel = new MainWindowViewModel();

        viewModel.SelectPage(3);

        Assert.Equal(3, viewModel.ActivePageNumber);
        Assert.Equal("第 3 页", viewModel.ActivePageLabel);
        Assert.Equal("当前选中：第 3 页", viewModel.StatusText);
    }
}
```

- [ ] **Step 2: 创建三个骨架模型文件**

```csharp
namespace InkboardPdfStudio.Models;

public sealed record ShellActionItem(string Label, string Hint);
```

```csharp
namespace InkboardPdfStudio.Models;

public sealed record PageThumbnailItem(int PageNumber, string Title, bool IsActive);
```

```csharp
namespace InkboardPdfStudio.Models;

public sealed record InspectorFieldItem(string Label, string Value);
```

- [ ] **Step 3: 创建主窗口 ViewModel**

```csharp
using System.Collections.ObjectModel;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private int _activePageNumber = 1;
    private string _statusText = "V0 编辑器骨架已加载";

    public MainWindowViewModel()
    {
        ToolbarActions = new ObservableCollection<ShellActionItem>
        {
            new("打开", "打开 PDF 文档"),
            new("保存副本", "导出当前文档副本"),
            new("插入文本", "进入文本编辑模式"),
            new("插入图片", "进入图片编辑模式"),
            new("整理页面", "打开页面整理工具"),
            new("输出处理", "打开导出和转换工具")
        };

        PageItems = new ObservableCollection<PageThumbnailItem>
        {
            new(1, "封面", true),
            new(2, "目录", false),
            new(3, "正文 1", false),
            new(4, "正文 2", false)
        };

        InspectorFields = new ObservableCollection<InspectorFieldItem>
        {
            new("文档状态", "未打开文档"),
            new("当前工具", "选择器"),
            new("当前缩放", "100%"),
            new("输出模式", "未启用")
        };
    }

    public string WindowTitle => "Inkboard PDF Studio";

    public string DocumentTitle => "未打开文档";

    public ObservableCollection<ShellActionItem> ToolbarActions { get; }

    public ObservableCollection<PageThumbnailItem> PageItems { get; }

    public ObservableCollection<InspectorFieldItem> InspectorFields { get; }

    public int ActivePageNumber
    {
        get => _activePageNumber;
        private set
        {
            if (SetProperty(ref _activePageNumber, value))
            {
                OnPropertyChanged(nameof(ActivePageLabel));
            }
        }
    }

    public string ActivePageLabel => $"第 {ActivePageNumber} 页";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public void SelectPage(int pageNumber)
    {
        ActivePageNumber = pageNumber;
        StatusText = $"当前选中：第 {pageNumber} 页";

        for (var index = 0; index < PageItems.Count; index++)
        {
            var item = PageItems[index];
            PageItems[index] = item with { IsActive = item.PageNumber == pageNumber };
        }
        RaisePropertyChanged(nameof(ActivePageLabel));
    }
}
```

- [ ] **Step 4: 运行测试，确认测试先因 ViewModel 代码问题失败，再修正为通过**

Run:

```powershell
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:
- 在写完测试但未完成全部实现前，出现失败
- 完成上述模型与 ViewModel 后，测试通过

- [ ] **Step 5: Commit**

```bash
git add tests/InkboardPdfStudio.Tests/ViewModels/MainWindowViewModelTests.cs src/InkboardPdfStudio/Models/ShellActionItem.cs src/InkboardPdfStudio/Models/PageThumbnailItem.cs src/InkboardPdfStudio/Models/InspectorFieldItem.cs src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs
git commit -m "feat: add editor shell view model state"
```

### Task 3: 将主窗口改造成编辑器平台布局

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`

- [ ] **Step 1: 用骨架布局替换当前最小说明页**

```xml
<Window x:Class="InkboardPdfStudio.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        mc:Ignorable="d"
        Title="{Binding WindowTitle}"
        Height="840"
        Width="1380"
        MinHeight="700"
        MinWidth="1100"
        WindowStartupLocation="CenterScreen">
    <Grid Background="#EEF2F7">
        <Grid.RowDefinitions>
            <RowDefinition Height="72" />
            <RowDefinition Height="*" />
            <RowDefinition Height="32" />
        </Grid.RowDefinitions>

        <Border Grid.Row="0"
                Margin="16,16,16,10"
                Padding="18,12"
                Background="#FFFFFF"
                CornerRadius="14"
                BorderBrush="#D7DEE7"
                BorderThickness="1">
            <DockPanel>
                <TextBlock DockPanel.Dock="Left"
                           VerticalAlignment="Center"
                           Text="{Binding DocumentTitle}"
                           FontSize="22"
                           FontWeight="SemiBold"
                           Foreground="#0F172A" />
                <ItemsControl DockPanel.Dock="Right"
                              ItemsSource="{Binding ToolbarActions}">
                    <ItemsControl.ItemsPanel>
                        <ItemsPanelTemplate>
                            <StackPanel Orientation="Horizontal" />
                        </ItemsPanelTemplate>
                    </ItemsControl.ItemsPanel>
                    <ItemsControl.ItemTemplate>
                        <DataTemplate>
                            <Border Margin="8,0,0,0"
                                    Padding="12,8"
                                    Background="#F8FAFC"
                                    CornerRadius="10"
                                    BorderBrush="#CBD5E1"
                                    BorderThickness="1">
                                <StackPanel>
                                    <TextBlock Text="{Binding Label}" FontWeight="SemiBold" Foreground="#1E293B" />
                                    <TextBlock Text="{Binding Hint}" FontSize="11" Foreground="#64748B" />
                                </StackPanel>
                            </Border>
                        </DataTemplate>
                    </ItemsControl.ItemTemplate>
                </ItemsControl>
            </DockPanel>
        </Border>

        <Grid Grid.Row="1" Margin="16,0,16,10">
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="260" />
                <ColumnDefinition Width="*" />
                <ColumnDefinition Width="300" />
            </Grid.ColumnDefinitions>

            <Border Grid.Column="0"
                    Margin="0,0,12,0"
                    Padding="16"
                    Background="#FFFFFF"
                    CornerRadius="14"
                    BorderBrush="#D7DEE7"
                    BorderThickness="1">
                <StackPanel>
                    <TextBlock Text="页面栏" FontSize="18" FontWeight="SemiBold" Foreground="#0F172A" />
                    <TextBlock Margin="0,4,0,12" Text="后续用于缩略图、排序、旋转与拆分。" Foreground="#64748B" />
                    <ItemsControl ItemsSource="{Binding PageItems}">
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Border Margin="0,0,0,8"
                                        Padding="12"
                                        Background="#F8FAFC"
                                        BorderBrush="#CBD5E1"
                                        BorderThickness="1"
                                        CornerRadius="10">
                                    <StackPanel>
                                        <TextBlock Text="{Binding Title}" FontWeight="SemiBold" />
                                        <TextBlock Text="{Binding PageNumber, StringFormat=第 {0} 页}" FontSize="11" Foreground="#64748B" />
                                        <TextBlock Text="{Binding IsActive, StringFormat=当前激活: {0}}" FontSize="11" Foreground="#94A3B8" />
                                    </StackPanel>
                                </Border>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                </StackPanel>
            </Border>

            <Border Grid.Column="1"
                    Margin="0,0,12,0"
                    Padding="24"
                    Background="#FFFFFF"
                    CornerRadius="14"
                    BorderBrush="#D7DEE7"
                    BorderThickness="1">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="*" />
                    </Grid.RowDefinitions>

                    <TextBlock Text="文档工作区"
                               FontSize="20"
                               FontWeight="SemiBold"
                               Foreground="#0F172A" />

                    <Border Grid.Row="1"
                            Margin="0,18,0,0"
                            Background="#F8FAFC"
                            CornerRadius="18"
                            BorderBrush="#CBD5E1"
                            BorderThickness="1">
                        <StackPanel VerticalAlignment="Center" HorizontalAlignment="Center">
                            <TextBlock Text="{Binding ActivePageLabel}"
                                       HorizontalAlignment="Center"
                                       FontSize="28"
                                       FontWeight="SemiBold"
                                       Foreground="#0F172A" />
                            <TextBlock Margin="0,12,0,0"
                                       Text="这里将在后续阶段接入 PDF 预览、对象编辑和页面操作。"
                                       HorizontalAlignment="Center"
                                       Foreground="#64748B" />
                        </StackPanel>
                    </Border>
                </Grid>
            </Border>

            <Border Grid.Column="2"
                    Padding="16"
                    Background="#FFFFFF"
                    CornerRadius="14"
                    BorderBrush="#D7DEE7"
                    BorderThickness="1">
                <StackPanel>
                    <TextBlock Text="属性栏" FontSize="18" FontWeight="SemiBold" Foreground="#0F172A" />
                    <TextBlock Margin="0,4,0,12" Text="后续用于显示选中对象和文档信息。" Foreground="#64748B" />
                    <ItemsControl ItemsSource="{Binding InspectorFields}">
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Border Margin="0,0,0,8"
                                        Padding="12"
                                        Background="#F8FAFC"
                                        BorderBrush="#CBD5E1"
                                        BorderThickness="1"
                                        CornerRadius="10">
                                    <StackPanel>
                                        <TextBlock Text="{Binding Label}" FontWeight="SemiBold" Foreground="#1E293B" />
                                        <TextBlock Margin="0,4,0,0" Text="{Binding Value}" Foreground="#64748B" />
                                    </StackPanel>
                                </Border>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                </StackPanel>
            </Border>
        </Grid>

        <Border Grid.Row="2"
                Margin="16,0,16,16"
                Padding="12,6"
                Background="#0F172A"
                CornerRadius="10">
            <DockPanel>
                <TextBlock DockPanel.Dock="Left"
                           Text="{Binding StatusText}"
                           Foreground="White" />
                <TextBlock DockPanel.Dock="Right"
                           Text="V0 编辑器骨架"
                           Foreground="#CBD5E1" />
            </DockPanel>
        </Border>
    </Grid>
</Window>
```

- [ ] **Step 2: 在代码后置中绑定 ViewModel**

```csharp
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio;

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();
    }
}
```

- [ ] **Step 3: 运行构建确认界面骨架可编译**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
```

Expected:
- `Build succeeded.`

- [ ] **Step 4: Commit**

```bash
git add src/InkboardPdfStudio/MainWindow.xaml src/InkboardPdfStudio/MainWindow.xaml.cs
git commit -m "feat: add editor shell layout"
```

### Task 4: 完成 V0 骨架验证和收尾

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln`
- Test: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe`

- [ ] **Step 1: 将测试项目加入解决方案**

Run:

```powershell
dotnet sln 'C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln' add 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj'
```

Expected:
- 输出 `Project ... added to the solution`

- [ ] **Step 2: 运行完整测试**

Run:

```powershell
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:
- 测试全部通过

- [ ] **Step 3: 运行完整构建并验证 exe 路径**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
Test-Path 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

Expected:
- `Build succeeded.`
- `Test-Path` 输出 `True`

- [ ] **Step 4: Commit**

```bash
git add InkboardPdfStudio.sln tests src
git commit -m "feat: complete v0 editor shell skeleton"
```
