# Windows PDF 编辑器界面原型实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在当前 WPF 壳体上做出一套可演示、可继续扩展的 Windows PDF 编辑器界面原型，包括主页、普通编辑器、全屏专注模式、悬浮工具栏和工具设置浮层。

**Architecture:** 采用轻量 MVVM + UserControl 组合。`MainWindow` 只负责宿主和视图切换；`HomeView` 负责文件/文件夹管理页；`EditorLayout` 组合 Ribbon、缩略图栏、PDF 工作区和悬浮工具栏；工具设置和全屏 Ribbon 弹层都用 `Popup` 或 overlay，不占主布局空间。状态逻辑和悬浮栏边界拖动逻辑单独抽成可测试的核心类。

**Tech Stack:** .NET 10、WPF、xUnit、现有 PNG assets、`dotnet build`、`dotnet test`

---

## 文件结构与职责

- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`
  - 把 `assets/**/*.png` 明确作为 WPF `Resource` 引入。
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml`
  - 合并主题字典、颜色字典和基础样式。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
  - 最小属性通知基类。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`
  - 最小命令实现。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\EditorToolKind.cs`
  - 选择、钢笔、荧光笔、橡皮擦、形状、套索、批注、签名。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarOrientation.cs`
  - `Vertical` / `Horizontal`。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockEdge.cs`
  - `Left` / `Top` / `Right` / `Bottom`。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockState.cs`
  - 悬浮工具栏停靠位置与偏移量。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockMath.cs`
  - 只允许沿 PDF 展示区边界拖动和边界切换。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolSettingsState.cs`
  - 颜色、粗细、透明度、平滑线条。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\DocumentCardItem.cs`
  - 主页中的 PDF 卡片数据。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\FolderCardItem.cs`
  - 主页中的文件夹卡片数据。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\ThumbnailItem.cs`
  - 编辑器左侧缩略图数据。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
  - 持有当前主页/编辑器视图与切换命令。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\HomeViewModel.cs`
  - 主页示例数据和交互命令。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorViewModel.cs`
  - 工具选择、全屏、悬浮栏方向、工具设置与示例文档状态。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\HomeView.xaml`
  - 主页视觉布局。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\EditorLayout.xaml`
  - 编辑器壳布局。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\RibbonToolbar.xaml`
  - 普通模式 Ribbon。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FloatingToolbar.xaml`
  - 竖向/横向悬浮工具栏。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\ToolSettingsPopover.xaml`
  - 三个点弹出的设置面板。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FullscreenToolbarTrigger.xaml`
  - 全屏模式顶部小三角触发器。
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\PdfWorkspace.xaml`
  - 中央 PDF 工作区与悬浮层承载区。
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
  - 用 `ContentControl` + `DataTemplate` 切换主页与编辑器。
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`
  - 只负责设置 `DataContext`。
- Modify: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
  - 测试项目保持对主工程引用。
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`
  - 验证视图切换和默认状态。
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorViewModelTests.cs`
  - 验证工具顺序、设置按钮插入、全屏切换。
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Core\ToolbarDockMathTests.cs`
  - 验证悬浮栏只沿边界移动和边界切换。

---

### Task 1: 状态模型与可测试核心逻辑

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\EditorToolKind.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarOrientation.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockEdge.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockState.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolbarDockMath.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ToolSettingsState.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\DocumentCardItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\FolderCardItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Models\ThumbnailItem.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\HomeViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorViewModelTests.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Core\ToolbarDockMathTests.cs`

- [ ] **Step 1: 先写会失败的测试，锁定行为**

```csharp
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class EditorViewModelTests
{
    [Fact]
    public void ToolbarSequence_ShouldInsertSettingsButtonAfterSelectedTool()
    {
        var viewModel = new EditorViewModel();

        viewModel.SelectTool(EditorToolKind.Pen);

        var items = viewModel.ToolbarEntries.ToList();
        Assert.Collection(items,
            item => Assert.Equal(EditorToolKind.Select, item.Tool),
            item => Assert.Equal(EditorToolKind.Pen, item.Tool),
            item => Assert.True(item.IsSettingsButton),
            item => Assert.Equal(EditorToolKind.Highlighter, item.Tool));
    }

    [Fact]
    public void ToggleFullscreen_ShouldExposeTriggerState()
    {
        var viewModel = new EditorViewModel();

        viewModel.ToggleFullscreen();

        Assert.True(viewModel.IsFullscreenFocusMode);
        Assert.True(viewModel.ShowFullscreenTrigger);
    }
}
```

```csharp
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Tests.Editor.Core;

public sealed class ToolbarDockMathTests
{
    [Fact]
    public void Move_ShouldClampOffsetToCurrentEdge()
    {
        var state = new ToolbarDockState(ToolbarDockEdge.Right, 120);

        var next = ToolbarDockMath.Move(state, new Size(1400, 900), new Point(1890, 400), new Size(72, 280));

        Assert.Equal(ToolbarDockEdge.Right, next.Edge);
        Assert.True(next.Offset >= 0);
    }

    [Fact]
    public void Move_ShouldSwitchEdgeWhenDraggedAcrossCorner()
    {
        var state = new ToolbarDockState(ToolbarDockEdge.Right, 120);

        var next = ToolbarDockMath.Move(state, new Size(1400, 900), new Point(12, 30), new Size(72, 280));

        Assert.Equal(ToolbarDockEdge.Left, next.Edge);
    }
}
```

```csharp
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void Constructor_ShouldStartOnHomeView()
    {
        var viewModel = new MainWindowViewModel();

        Assert.Same(viewModel.Home, viewModel.CurrentViewModel);
    }

    [Fact]
    public void OpenEditor_ShouldSwitchToEditorView()
    {
        var viewModel = new MainWindowViewModel();

        viewModel.OpenEditor();

        Assert.Same(viewModel.Editor, viewModel.CurrentViewModel);
    }
}
```

- [ ] **Step 2: 用最小实现让测试通过**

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
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
```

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

```csharp
namespace InkboardPdfStudio.Editor.Core;

public enum EditorToolKind
{
    Select,
    Pen,
    Highlighter,
    Eraser,
    Shape,
    Lasso,
    Comment,
    Signature
}
```

```csharp
namespace InkboardPdfStudio.Editor.Core;

public enum ToolbarOrientation
{
    Vertical,
    Horizontal
}
```

```csharp
using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Core;

public sealed record ToolSettingsState(Color Color, double Thickness, double Opacity, bool SmoothLines);
```

```csharp
namespace InkboardPdfStudio.Editor.Core;

public enum ToolbarDockEdge
{
    Left,
    Top,
    Right,
    Bottom
}
```

```csharp
namespace InkboardPdfStudio.Editor.Core;

public sealed record ToolbarDockState(ToolbarDockEdge Edge, double Offset)
{
    public ToolbarOrientation Orientation => Edge is ToolbarDockEdge.Left or ToolbarDockEdge.Right
        ? ToolbarOrientation.Vertical
        : ToolbarOrientation.Horizontal;
}
```

```csharp
namespace InkboardPdfStudio.Editor.Core;

public static class ToolbarDockMath
{
    public static ToolbarDockState Move(ToolbarDockState current, Size workspaceSize, Point pointer, Size toolbarSize)
    {
        const double edgeThreshold = 24;

        var edge = current.Edge;
        if (pointer.X <= edgeThreshold)
        {
            edge = ToolbarDockEdge.Left;
        }
        else if (pointer.X >= workspaceSize.Width - edgeThreshold)
        {
            edge = ToolbarDockEdge.Right;
        }
        else if (pointer.Y <= edgeThreshold)
        {
            edge = ToolbarDockEdge.Top;
        }
        else if (pointer.Y >= workspaceSize.Height - edgeThreshold)
        {
            edge = ToolbarDockEdge.Bottom;
        }

        var offset = edge is ToolbarDockEdge.Left or ToolbarDockEdge.Right
            ? Math.Clamp(pointer.Y - (toolbarSize.Height / 2), 0, workspaceSize.Height - toolbarSize.Height)
            : Math.Clamp(pointer.X - (toolbarSize.Width / 2), 0, workspaceSize.Width - toolbarSize.Width);

        return current with { Edge = edge, Offset = offset };
    }
}
```

```csharp
using System.Collections.ObjectModel;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Models;

public sealed record DocumentCardItem(string Title, string SubTitle, string Badge, bool IsPinned);
public sealed record FolderCardItem(string Title, int ItemCount);
public sealed record ThumbnailItem(int PageNumber, string Title, bool IsActive);
```

```csharp
using System.Collections.ObjectModel;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.ViewModels;

public sealed class HomeViewModel : ObservableObject
{
    public HomeViewModel()
    {
        RecentDocuments = new ObservableCollection<DocumentCardItem>
        {
            new("会议纪要.pdf", "最近编辑", "PDF", true),
            new("合同草稿.pdf", "昨天", "PDF", false),
            new("扫描件整理.pdf", "本周", "PDF", false),
        };

        Folders = new ObservableCollection<FolderCardItem>
        {
            new("工作区", 12),
            new("归档", 48),
            new("待处理", 7),
        };
    }

    public ObservableCollection<DocumentCardItem> RecentDocuments { get; }
    public ObservableCollection<FolderCardItem> Folders { get; }
}
```

```csharp
using System.Collections.ObjectModel;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class EditorViewModel : ObservableObject
{
    private EditorToolKind _selectedTool = EditorToolKind.Select;
    private bool _isFullscreenFocusMode;
    private bool _isSettingsOpen;
    private ToolbarDockState _toolbarDockState = new(ToolbarDockEdge.Right, 96);

    public EditorViewModel()
    {
        ToolbarEntries = new ObservableCollection<EditorToolbarEntryViewModel>();
        RebuildToolbarEntries();
    }

    public EditorToolKind SelectedTool
    {
        get => _selectedTool;
        private set
        {
            if (SetProperty(ref _selectedTool, value))
            {
                RebuildToolbarEntries();
            }
        }
    }

    public ToolbarDockState ToolbarDockState
    {
        get => _toolbarDockState;
        private set
        {
            if (SetProperty(ref _toolbarDockState, value))
            {
                RaisePropertyChanged(nameof(ToolbarOrientation));
            }
        }
    }

    public ToolbarOrientation ToolbarOrientation => ToolbarDockState.Orientation;

    public bool IsFullscreenFocusMode
    {
        get => _isFullscreenFocusMode;
        private set => SetProperty(ref _isFullscreenFocusMode, value);
    }

    public bool ShowFullscreenTrigger => IsFullscreenFocusMode;

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        private set => SetProperty(ref _isSettingsOpen, value);
    }

    public ObservableCollection<EditorToolbarEntryViewModel> ToolbarEntries { get; }

    public void SelectTool(EditorToolKind tool) => SelectedTool = tool;
    public void ToggleFullscreen() => IsFullscreenFocusMode = !IsFullscreenFocusMode;
    public void OpenSettings() => IsSettingsOpen = true;
    public void CloseSettings() => IsSettingsOpen = false;
    public void MoveToolbar(Point pointer, Size workspaceSize, Size toolbarSize) => ToolbarDockState = ToolbarDockMath.Move(ToolbarDockState, workspaceSize, pointer, toolbarSize);

    public void ToggleToolbarOrientation()
    {
        ToolbarDockState = ToolbarDockState with
        {
            Edge = ToolbarDockState.Edge switch
            {
                ToolbarDockEdge.Left => ToolbarDockEdge.Top,
                ToolbarDockEdge.Top => ToolbarDockEdge.Right,
                ToolbarDockEdge.Right => ToolbarDockEdge.Bottom,
                _ => ToolbarDockEdge.Left,
            }
        };
    }

    private void RebuildToolbarEntries()
    {
        ToolbarEntries.Clear();

        foreach (var tool in Enum.GetValues<EditorToolKind>())
        {
            ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, false, tool == SelectedTool));
            if (tool == SelectedTool)
            {
                ToolbarEntries.Add(new EditorToolbarEntryViewModel(tool, true, false));
            }
        }
    }
}

public sealed record EditorToolbarEntryViewModel(EditorToolKind Tool, bool IsSettingsButton, bool IsSelected);
```

```csharp
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private object _currentViewModel;

    public MainWindowViewModel()
    {
        Home = new HomeViewModel();
        Editor = new EditorViewModel();
        _currentViewModel = Home;
    }

    public HomeViewModel Home { get; }
    public EditorViewModel Editor { get; }

    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public void OpenEditor() => CurrentViewModel = Editor;
    public void BackToHome() => CurrentViewModel = Home;
}
```

- [ ] **Step 3: 运行测试，修正实现直到通过**

Run:

```powershell
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:
- 新增测试先失败，再在最小实现后通过。
- 现有 `ViewportStateTests` 不应被破坏。

- [ ] **Step 4: 提交这一轮基础逻辑**

```bash
git add src/InkboardPdfStudio/Infrastructure src/InkboardPdfStudio/Editor/Core src/InkboardPdfStudio/Models src/InkboardPdfStudio/ViewModels tests/InkboardPdfStudio.Tests
git commit -m "feat: add editor shell state foundation"
```

---

### Task 2: 主题资源与图标资源接入

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Themes\ColorTokens.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Themes\ControlStyles.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Themes\EditorChrome.xaml`

- [ ] **Step 1: 先把全局资源入口写好**

```xml
<Application x:Class="InkboardPdfStudio.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <Application.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ResourceDictionary Source="/Themes/ColorTokens.xaml" />
                <ResourceDictionary Source="/Themes/ControlStyles.xaml" />
                <ResourceDictionary Source="/Themes/EditorChrome.xaml" />
            </ResourceDictionary.MergedDictionaries>
            <BooleanToVisibilityConverter x:Key="BooleanToVisibilityConverter" />
        </ResourceDictionary>
    </Application.Resources>
</Application>
```

```xml
<ItemGroup>
  <Resource Include="assets\**\*.png" />
</ItemGroup>
```

- [ ] **Step 2: 建立统一颜色和基础样式**

```xml
<Color x:Key="AppAccentRed">#E53935</Color>
<Color x:Key="AppInk">#17181B</Color>
<Color x:Key="AppSurface">#FFFFFF</Color>
<Color x:Key="AppSoftSurface">#F5F7FA</Color>
<Color x:Key="AppBorder">#D9E0E8</Color>
<Color x:Key="AppText">#18212F</Color>
<Color x:Key="AppMutedText">#667085</Color>
```

```xml
<Style x:Key="ToolbarIconButton" TargetType="ToggleButton">
    <Setter Property="Width" Value="42" />
    <Setter Property="Height" Value="42" />
    <Setter Property="Background" Value="Transparent" />
    <Setter Property="BorderBrush" Value="Transparent" />
    <Setter Property="Template">
        <Setter.Value>
            <ControlTemplate TargetType="ToggleButton">
                <Border CornerRadius="12"
                        Background="{TemplateBinding Background}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                </Border>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>
```

```xml
<Style x:Key="GlassCard" TargetType="Border">
    <Setter Property="Background" Value="{DynamicResource AppSurface}" />
    <Setter Property="CornerRadius" Value="18" />
    <Setter Property="BorderBrush" Value="{DynamicResource AppBorder}" />
    <Setter Property="BorderThickness" Value="1" />
</Style>
```

- [ ] **Step 3: 运行构建确认资源字典可加载**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
```

Expected:
- `Build succeeded.`

- [ ] **Step 4: 提交主题资源**

```bash
git add src/InkboardPdfStudio/InkboardPdfStudio.csproj src/InkboardPdfStudio/App.xaml src/InkboardPdfStudio/Themes
git commit -m "feat: add theme resources and asset wiring"
```

---

### Task 3: 主页与主窗口视图切换

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\HomeView.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\HomeView.xaml.cs`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`

- [ ] **Step 1: 先补主页视图测试**

```csharp
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class HomeViewModelTests
{
    [Fact]
    public void Constructor_ShouldExposeSampleCards()
    {
        var viewModel = new HomeViewModel();

        Assert.NotEmpty(viewModel.RecentDocuments);
        Assert.NotEmpty(viewModel.Folders);
    }
}
```

- [ ] **Step 2: 用数据模板切换主页与编辑器**

```xml
<Window x:Class="InkboardPdfStudio.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vm="clr-namespace:InkboardPdfStudio.ViewModels"
        xmlns:views="clr-namespace:InkboardPdfStudio.Views">
    <Window.Resources>
        <DataTemplate DataType="{x:Type vm:HomeViewModel}">
            <views:HomeView />
        </DataTemplate>
        <DataTemplate DataType="{x:Type vm:EditorViewModel}">
            <views:EditorLayout />
        </DataTemplate>
    </Window.Resources>

    <ContentControl Content="{Binding CurrentViewModel}" />
</Window>
```

```csharp
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();
    }
}
```

```xml
<Grid Background="{DynamicResource AppSoftSurface}">
    <Border Margin="24"
            Padding="28"
            Style="{DynamicResource GlassCard}">
        <!-- 主页卡片：最近 PDF、文件夹、快捷操作、搜索与筛选 -->
    </Border>
</Grid>
```

- [ ] **Step 3: 运行构建，确认主页与切换能编译**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
```

Expected:
- `Build succeeded.`

- [ ] **Step 4: 提交主页骨架**

```bash
git add src/InkboardPdfStudio/MainWindow.xaml src/InkboardPdfStudio/MainWindow.xaml.cs src/InkboardPdfStudio/Views/HomeView.xaml src/InkboardPdfStudio/Views/HomeView.xaml.cs
git commit -m "feat: add home view and shell switching"
```

---

### Task 4: 编辑器壳、悬浮工具栏与全屏专注模式

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\EditorLayout.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\EditorLayout.xaml.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\RibbonToolbar.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\RibbonToolbar.xaml.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FloatingToolbar.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FloatingToolbar.xaml.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\ToolSettingsPopover.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\ToolSettingsPopover.xaml.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FullscreenToolbarTrigger.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\FullscreenToolbarTrigger.xaml.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\PdfWorkspace.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\PdfWorkspace.xaml.cs`

- [ ] **Step 1: 先写编辑器布局与全屏模式测试**

```csharp
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class EditorLayoutTests
{
    [Fact]
    public void ToggleFullscreen_ShouldKeepToolbarStateInViewModel()
    {
        var viewModel = new EditorViewModel();

        viewModel.ToggleFullscreen();

        Assert.True(viewModel.IsFullscreenFocusMode);
        Assert.True(viewModel.ShowFullscreenTrigger);
    }
}
```

- [ ] **Step 2: 组合编辑器壳与悬浮层**

```xml
<UserControl x:Class="InkboardPdfStudio.Views.EditorLayout"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:InkboardPdfStudio.Views.Controls">
    <Grid Background="{DynamicResource AppSoftSurface}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>

        <controls:RibbonToolbar>
            <controls:RibbonToolbar.Style>
                <Style TargetType="controls:RibbonToolbar">
                    <Setter Property="Visibility" Value="Visible" />
                    <Style.Triggers>
                        <DataTrigger Binding="{Binding IsFullscreenFocusMode}" Value="True">
                            <Setter Property="Visibility" Value="Collapsed" />
                        </DataTrigger>
                    </Style.Triggers>
                </Style>
            </controls:RibbonToolbar.Style>
        </controls:RibbonToolbar>

        <controls:PdfWorkspace Grid.Row="1" />

        <controls:FullscreenToolbarTrigger HorizontalAlignment="Center"
                                           VerticalAlignment="Top"
                                           Visibility="{Binding ShowFullscreenTrigger, Converter={StaticResource BooleanToVisibilityConverter}}" />
    </Grid>
</UserControl>
```

```xml
<controls:FloatingToolbar Orientation="{Binding ToolbarOrientation}"
                           SelectedTool="{Binding SelectedTool}"
                           DockState="{Binding ToolbarDockState}"
                           IsSettingsOpen="{Binding IsSettingsOpen}" />
```

```xml
<Popup IsOpen="{Binding IsSettingsOpen}"
       StaysOpen="True"
       Placement="MousePoint">
    <controls:ToolSettingsPopover />
</Popup>
```

```xml
<Border Style="{DynamicResource GlassCard}"
        Margin="18"
        Padding="18">
    <!-- PDF 页面占据最大视觉面积，左侧缩略图栏采用固定窄宽度，右侧不再有固定属性栏 -->
</Border>
```

- [ ] **Step 3: 让悬浮工具栏支持三点按钮和边界拖动**

```csharp
public sealed record EditorToolbarEntryViewModel(EditorToolKind Tool, bool IsSettingsButton, bool IsSelected);
```

```csharp
public IReadOnlyList<EditorToolbarEntryViewModel> BuildToolbarEntries()
{
    var entries = new List<EditorToolbarEntryViewModel>();

    foreach (var tool in Enum.GetValues<EditorToolKind>())
    {
        entries.Add(new EditorToolbarEntryViewModel(tool, false, tool == SelectedTool));
        if (tool == SelectedTool)
        {
            entries.Add(new EditorToolbarEntryViewModel(tool, true, false));
        }
    }

    return entries;
}
```

```xml
<Border Background="{DynamicResource AppInk}"
        CornerRadius="12">
    <!-- 选中工具和三个点按钮都使用深炭黑底，图标白色 -->
</Border>
```

- [ ] **Step 4: 运行构建和测试**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:
- 构建成功。
- 测试全部通过。
- 启动后主页与编辑器视图都可切换，编辑器中 PDF 区域占据主体视觉面积。

- [ ] **Step 5: 提交编辑器壳与悬浮工具栏**

```bash
git add src/InkboardPdfStudio/Views src/InkboardPdfStudio/ViewModels src/InkboardPdfStudio/Editor/Core tests/InkboardPdfStudio.Tests
git commit -m "feat: add editor shell and floating toolbar"
```

---

### Task 5: 收尾验证

**Files:**
- Modify: `C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\App.xaml`
- Test: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe`

- [ ] **Step 1: 确认测试工程在解决方案中可直接跑**

Run:

```powershell
dotnet test 'C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln' -v minimal
```

Expected:
- 主工程和测试工程都正常编译、测试通过。

- [ ] **Step 2: 运行完整构建并确认 exe 输出位置**

Run:

```powershell
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
Test-Path 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

Expected:
- `Build succeeded.`
- `Test-Path` 返回 `True`。

- [ ] **Step 3: 启动程序做一次人工预览**

Run:

```powershell
Start-Process 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

Expected:
- 先看到主页。
- 进入编辑器后，顶部 Ribbon、左侧缩略图、中心 PDF 工作区、右侧边界悬浮工具栏都正常出现。
- 全屏专注模式下只保留 PDF 区域和顶部小三角触发器。

- [ ] **Step 4: 最终提交**

```bash
git add InkboardPdfStudio.sln src tests docs/superpowers/plans/2026-04-25-editor-shell-ui.md
git commit -m "feat: deliver editor shell ui prototype"
```
