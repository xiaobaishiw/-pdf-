# 手写与视口核心第一阶段 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在当前最小 `WPF` 壳体中建立独立的编辑器核心边界，并交付一个不依赖真实 PDF 引擎的单页手写与视口演示闭环。

**Architecture:** 以 `Editor` 目录下的纯 C# 状态类型承载视口、示例文档和笔迹模型，再由 `EditorSurfaceViewModel` 组织这些状态，最后让 `WPF` 只负责外壳和显示适配。第一阶段先用“演示文档 + 画布 + 笔迹折线”验证边界，后续真实 `PDF Adapter` 将接到同一套接口上，而不是重新推翻壳体。

**Tech Stack:** .NET 10, WPF, xUnit

---

## 预备命令

以下命令在开始执行任务前先运行一次，后续所有 `dotnet` 命令都假设在同一个 PowerShell 会话中执行：

```powershell
git config --global --add safe.directory 'C:/Users/Administrator/Documents/New project'
New-Item -ItemType Directory -Force 'C:\Users\Administrator\Documents\New project\.dotnet-home' | Out-Null
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
```

## 文件结构

- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ViewportState.cs`
  - 纯状态对象，负责缩放与平移的不可变计算。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\EditorDocumentSnapshot.cs`
  - 演示文档元信息，不绑定真实 PDF 引擎。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkPoint.cs`
  - 统一笔迹采样点模型。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkBounds.cs`
  - 笔迹边界框模型。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStroke.cs`
  - 已完成笔迹对象。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStrokeBuilder.cs`
  - 交互过程中的采样点收集与笔迹生成器。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
  - 轻量属性通知基类。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`
  - 轻量命令实现。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorSurfaceViewModel.cs`
  - 第一阶段编辑器核心状态与命令入口。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
  - 桌面壳体 view model，只承载窗口文案和 `EditorSurfaceViewModel`。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml`
  - 第一阶段编辑器画布控件，负责展示按钮、页面与状态栏。
- `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml.cs`
  - 纯展示适配层，把鼠标/笔输入转成 view model 调用，并把状态渲染为 WPF 折线。
- `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
  - 单元测试项目。
- `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Core\ViewportStateTests.cs`
  - 验证视口缩放和平移规则。
- `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Ink\InkStrokeBuilderTests.cs`
  - 验证笔迹生成逻辑。
- `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorSurfaceViewModelTests.cs`
  - 验证编辑器核心状态和交互闭环。
- `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`
  - 验证桌面壳体对编辑器核心的装配。

### Task 1: 建立测试入口和视口基础模型

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Core\ViewportStateTests.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ViewportState.cs`
- Modify: `C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln`

- [ ] **Step 1: 写失败测试和测试项目**

```xml
<!-- C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.11.1" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageReference Include="coverlet.collector" Version="6.0.2" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\InkboardPdfStudio\InkboardPdfStudio.csproj" />
  </ItemGroup>
</Project>
```

```csharp
// C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Core\ViewportStateTests.cs
using InkboardPdfStudio.Editor.Core;
using Xunit;

namespace InkboardPdfStudio.Tests.Editor.Core;

public sealed class ViewportStateTests
{
    [Fact]
    public void Default_ShouldStartCenteredAtOneHundredPercent()
    {
        var viewport = ViewportState.Default;

        Assert.Equal(1.0, viewport.Zoom);
        Assert.Equal(0.0, viewport.OffsetX);
        Assert.Equal(0.0, viewport.OffsetY);
    }

    [Fact]
    public void ZoomBy_ShouldClampToSupportedRange()
    {
        var zoomedIn = ViewportState.Default.ZoomBy(10.0);
        var zoomedOut = ViewportState.Default.ZoomBy(0.01);

        Assert.Equal(4.0, zoomedIn.Zoom);
        Assert.Equal(0.25, zoomedOut.Zoom);
    }

    [Fact]
    public void PanBy_ShouldAccumulateOffsets()
    {
        var viewport = ViewportState.Default.PanBy(24.5, -12.0);

        Assert.Equal(24.5, viewport.OffsetX);
        Assert.Equal(-12.0, viewport.OffsetY);
    }
}
```

- [ ] **Step 2: 运行测试并确认失败**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:

- 失败并出现 `CS0246` 或等价错误，提示 `ViewportState` 尚未定义。

- [ ] **Step 3: 写最小实现**

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\ViewportState.cs
namespace InkboardPdfStudio.Editor.Core;

public sealed record ViewportState(double Zoom, double OffsetX, double OffsetY)
{
    public const double MinZoom = 0.25;
    public const double MaxZoom = 4.0;

    public static ViewportState Default { get; } = new(1.0, 0.0, 0.0);

    public ViewportState ZoomBy(double factor)
    {
        var nextZoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        return this with { Zoom = Math.Round(nextZoom, 2) };
    }

    public ViewportState PanBy(double deltaX, double deltaY)
    {
        return this with
        {
            OffsetX = Math.Round(OffsetX + deltaX, 2),
            OffsetY = Math.Round(OffsetY + deltaY, 2)
        };
    }

    public ViewportState Reset()
    {
        return Default;
    }
}
```

- [ ] **Step 4: 重新运行测试并确认通过**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:

- `Passed!`，并且 `ViewportStateTests` 的 3 个测试全部通过。

- [ ] **Step 5: 把测试项目加入解决方案并提交**

Run:

```powershell
dotnet sln 'C:\Users\Administrator\Documents\New project\InkboardPdfStudio.sln' add 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj'
git add 'InkboardPdfStudio.sln' 'tests/InkboardPdfStudio.Tests/InkboardPdfStudio.Tests.csproj' 'tests/InkboardPdfStudio.Tests/Editor/Core/ViewportStateTests.cs' 'src/InkboardPdfStudio/Editor/Core/ViewportState.cs'
git commit -m "test: add viewport state foundation"
```

Expected:

- 解决方案成功新增测试项目。
- Git 提交成功。

### Task 2: 建立笔迹采样与生成核心

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkPoint.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkBounds.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStroke.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStrokeBuilder.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Ink\InkStrokeBuilderTests.cs`

- [ ] **Step 1: 写失败测试**

```csharp
// C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\Editor\Ink\InkStrokeBuilderTests.cs
using InkboardPdfStudio.Editor.Ink;
using Xunit;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public sealed class InkStrokeBuilderTests
{
    [Fact]
    public void Build_ShouldReturnStrokeWithBounds()
    {
        var builder = new InkStrokeBuilder();
        builder.Append(new InkPoint(10, 20));
        builder.Append(new InkPoint(25, 35));
        builder.Append(new InkPoint(40, 30));

        var stroke = builder.Build();

        Assert.NotNull(stroke);
        Assert.Equal(3, stroke!.Points.Count);
        Assert.Equal(10, stroke.Bounds.MinX);
        Assert.Equal(20, stroke.Bounds.MinY);
        Assert.Equal(40, stroke.Bounds.MaxX);
        Assert.Equal(35, stroke.Bounds.MaxY);
    }

    [Fact]
    public void Build_ShouldReturnNullForSinglePointStroke()
    {
        var builder = new InkStrokeBuilder();
        builder.Append(new InkPoint(10, 20));

        var stroke = builder.Build();

        Assert.Null(stroke);
    }

    [Fact]
    public void Clear_ShouldResetCollectedPoints()
    {
        var builder = new InkStrokeBuilder();
        builder.Append(new InkPoint(10, 20));
        builder.Append(new InkPoint(25, 35));

        builder.Clear();

        Assert.Equal(0, builder.PointCount);
    }
}
```

- [ ] **Step 2: 运行测试并确认失败**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter InkStrokeBuilderTests -v minimal
```

Expected:

- 失败并提示 `InkStrokeBuilder`、`InkPoint` 或 `InkStroke` 未定义。

- [ ] **Step 3: 写最小实现**

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkPoint.cs
namespace InkboardPdfStudio.Editor.Ink;

public sealed record InkPoint(double X, double Y, float Pressure = 0.5f);
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkBounds.cs
namespace InkboardPdfStudio.Editor.Ink;

public sealed record InkBounds(double MinX, double MinY, double MaxX, double MaxY);
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStroke.cs
namespace InkboardPdfStudio.Editor.Ink;

public sealed class InkStroke
{
    public InkStroke(IReadOnlyList<InkPoint> points, InkBounds bounds)
    {
        Points = points;
        Bounds = bounds;
    }

    public IReadOnlyList<InkPoint> Points { get; }

    public InkBounds Bounds { get; }
}
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Ink\InkStrokeBuilder.cs
namespace InkboardPdfStudio.Editor.Ink;

public sealed class InkStrokeBuilder
{
    private readonly List<InkPoint> _points = [];

    public IReadOnlyList<InkPoint> Points => _points;

    public int PointCount => _points.Count;

    public void Append(InkPoint point)
    {
        if (_points.Count > 0)
        {
            var lastPoint = _points[^1];
            if (lastPoint.X == point.X && lastPoint.Y == point.Y)
            {
                return;
            }
        }

        _points.Add(point);
    }

    public InkStroke? Build()
    {
        if (_points.Count < 2)
        {
            return null;
        }

        var minX = _points.Min(point => point.X);
        var minY = _points.Min(point => point.Y);
        var maxX = _points.Max(point => point.X);
        var maxY = _points.Max(point => point.Y);

        return new InkStroke(_points.ToArray(), new InkBounds(minX, minY, maxX, maxY));
    }

    public void Clear()
    {
        _points.Clear();
    }
}
```

- [ ] **Step 4: 重新运行测试并确认通过**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter InkStrokeBuilderTests -v minimal
```

Expected:

- `Passed!`，并且 `InkStrokeBuilderTests` 的 3 个测试全部通过。

- [ ] **Step 5: 提交笔迹核心**

Run:

```powershell
git add 'tests/InkboardPdfStudio.Tests/Editor/Ink/InkStrokeBuilderTests.cs' 'src/InkboardPdfStudio/Editor/Ink/InkPoint.cs' 'src/InkboardPdfStudio/Editor/Ink/InkBounds.cs' 'src/InkboardPdfStudio/Editor/Ink/InkStroke.cs' 'src/InkboardPdfStudio/Editor/Ink/InkStrokeBuilder.cs'
git commit -m "feat: add ink stroke core models"
```

Expected:

- Git 提交成功。

### Task 3: 建立编辑器核心 view model

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\EditorDocumentSnapshot.cs`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorSurfaceViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorSurfaceViewModelTests.cs`

- [ ] **Step 1: 写失败测试**

```csharp
// C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\EditorSurfaceViewModelTests.cs
using InkboardPdfStudio.ViewModels;
using Xunit;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class EditorSurfaceViewModelTests
{
    [Fact]
    public void LoadDemoDocument_ShouldExposeSurfaceMetadata()
    {
        var viewModel = new EditorSurfaceViewModel();

        viewModel.LoadDemoDocument();

        Assert.True(viewModel.HasDocument);
        Assert.Equal("阶段一演示文档", viewModel.DocumentTitle);
        Assert.Equal(794, viewModel.SurfaceWidth);
        Assert.Equal(1123, viewModel.SurfaceHeight);
    }

    [Fact]
    public void ZoomCommands_ShouldUpdateViewportAndStatus()
    {
        var viewModel = new EditorSurfaceViewModel();
        viewModel.LoadDemoDocument();

        viewModel.ZoomIn();

        Assert.Equal(1.25, viewModel.Viewport.Zoom);
        Assert.Equal("125%", viewModel.ZoomDisplay);
        Assert.Contains("缩放", viewModel.StatusText);
    }

    [Fact]
    public void CompleteStroke_ShouldAddStrokeAndClearActivePoints()
    {
        var viewModel = new EditorSurfaceViewModel();
        viewModel.LoadDemoDocument();

        viewModel.BeginStroke(10, 20);
        viewModel.AppendStrokePoint(30, 40);
        viewModel.CompleteStroke();

        Assert.Single(viewModel.CompletedStrokes);
        Assert.Empty(viewModel.CurrentStrokePoints);
    }

    [Fact]
    public void PanGesture_ShouldUpdateViewportOffsets()
    {
        var viewModel = new EditorSurfaceViewModel();
        viewModel.LoadDemoDocument();

        viewModel.BeginPan(100, 100);
        viewModel.PanTo(130, 80);
        viewModel.EndPan();

        Assert.Equal(30, viewModel.Viewport.OffsetX);
        Assert.Equal(-20, viewModel.Viewport.OffsetY);
    }
}
```

- [ ] **Step 2: 运行测试并确认失败**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter EditorSurfaceViewModelTests -v minimal
```

Expected:

- 失败并提示 `EditorSurfaceViewModel` 未定义。

- [ ] **Step 3: 写最小实现**

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\ObservableObject.cs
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

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Infrastructure\RelayCommand.cs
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

    public bool CanExecute(object? parameter)
    {
        return _canExecute?.Invoke() ?? true;
    }

    public void Execute(object? parameter)
    {
        _execute();
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Editor\Core\EditorDocumentSnapshot.cs
namespace InkboardPdfStudio.Editor.Core;

public sealed record EditorDocumentSnapshot(
    string Title,
    double PageWidth,
    double PageHeight,
    string PlaceholderText);
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\EditorSurfaceViewModel.cs
using System.Collections.ObjectModel;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class EditorSurfaceViewModel : ObservableObject
{
    private readonly InkStrokeBuilder _strokeBuilder = new();
    private EditorDocumentSnapshot? _document;
    private ViewportState _viewport = ViewportState.Default;
    private string _statusText = "尚未加载演示页。";
    private bool _isPanning;
    private double _lastPanX;
    private double _lastPanY;

    public EditorSurfaceViewModel()
    {
        CompletedStrokes = new ObservableCollection<InkStroke>();
        LoadDemoDocumentCommand = new RelayCommand(LoadDemoDocument);
        ZoomInCommand = new RelayCommand(ZoomIn, () => HasDocument);
        ZoomOutCommand = new RelayCommand(ZoomOut, () => HasDocument);
        ResetViewportCommand = new RelayCommand(ResetViewport, () => HasDocument);
    }

    public ObservableCollection<InkStroke> CompletedStrokes { get; }

    public RelayCommand LoadDemoDocumentCommand { get; }

    public RelayCommand ZoomInCommand { get; }

    public RelayCommand ZoomOutCommand { get; }

    public RelayCommand ResetViewportCommand { get; }

    public bool HasDocument => _document is not null;

    public string DocumentTitle => _document?.Title ?? "未加载文档";

    public double SurfaceWidth => _document?.PageWidth ?? 794;

    public double SurfaceHeight => _document?.PageHeight ?? 1123;

    public string SurfacePlaceholderText => _document?.PlaceholderText ?? "点击“加载演示页”开始第一阶段闭环。";

    public ViewportState Viewport
    {
        get => _viewport;
        private set
        {
            if (SetProperty(ref _viewport, value))
            {
                RaisePropertyChanged(nameof(ZoomDisplay));
            }
        }
    }

    public string ZoomDisplay => $"{Viewport.Zoom * 100:0}%";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public IReadOnlyList<InkPoint> CurrentStrokePoints => _strokeBuilder.Points;

    public void LoadDemoDocument()
    {
        _document = new EditorDocumentSnapshot(
            "阶段一演示文档",
            794,
            1123,
            "这是第一阶段的示例页面。当前目标是先验证画布边界、基础缩放和平移，以及笔迹采样到渲染的闭环。");

        CompletedStrokes.Clear();
        _strokeBuilder.Clear();
        Viewport = ViewportState.Default;
        StatusText = "已加载演示页，可以开始缩放、平移和书写。";

        RaisePropertyChanged(nameof(HasDocument));
        RaisePropertyChanged(nameof(DocumentTitle));
        RaisePropertyChanged(nameof(SurfaceWidth));
        RaisePropertyChanged(nameof(SurfaceHeight));
        RaisePropertyChanged(nameof(SurfacePlaceholderText));
        RaisePropertyChanged(nameof(CurrentStrokePoints));
        RaisePropertyChanged(nameof(CompletedStrokes));

        UpdateCommandStates();
    }

    public void ZoomIn()
    {
        if (!HasDocument)
        {
            return;
        }

        Viewport = Viewport.ZoomBy(1.25);
        StatusText = $"当前缩放：{ZoomDisplay}";
    }

    public void ZoomOut()
    {
        if (!HasDocument)
        {
            return;
        }

        Viewport = Viewport.ZoomBy(0.8);
        StatusText = $"当前缩放：{ZoomDisplay}";
    }

    public void ResetViewport()
    {
        if (!HasDocument)
        {
            return;
        }

        Viewport = Viewport.Reset();
        StatusText = "视口已重置为 100%。";
    }

    public void HandleMouseWheel(int delta)
    {
        if (delta > 0)
        {
            ZoomIn();
        }
        else if (delta < 0)
        {
            ZoomOut();
        }
    }

    public void BeginStroke(double x, double y, float pressure = 0.5f)
    {
        if (!HasDocument || _isPanning)
        {
            return;
        }

        _strokeBuilder.Clear();
        _strokeBuilder.Append(new InkPoint(x, y, pressure));
        RaisePropertyChanged(nameof(CurrentStrokePoints));
        StatusText = "正在书写笔迹。";
    }

    public void AppendStrokePoint(double x, double y, float pressure = 0.5f)
    {
        if (!HasDocument || _isPanning)
        {
            return;
        }

        _strokeBuilder.Append(new InkPoint(x, y, pressure));
        RaisePropertyChanged(nameof(CurrentStrokePoints));
    }

    public void CompleteStroke()
    {
        if (!HasDocument)
        {
            return;
        }

        var stroke = _strokeBuilder.Build();
        if (stroke is not null)
        {
            CompletedStrokes.Add(stroke);
            RaisePropertyChanged(nameof(CompletedStrokes));
            StatusText = $"已完成 {CompletedStrokes.Count} 条笔迹。";
        }

        _strokeBuilder.Clear();
        RaisePropertyChanged(nameof(CurrentStrokePoints));
    }

    public void BeginPan(double x, double y)
    {
        if (!HasDocument)
        {
            return;
        }

        _isPanning = true;
        _lastPanX = x;
        _lastPanY = y;
        StatusText = "正在平移视口。";
    }

    public void PanTo(double x, double y)
    {
        if (!HasDocument || !_isPanning)
        {
            return;
        }

        Viewport = Viewport.PanBy(x - _lastPanX, y - _lastPanY);
        _lastPanX = x;
        _lastPanY = y;
    }

    public void EndPan()
    {
        if (!HasDocument)
        {
            return;
        }

        _isPanning = false;
        StatusText = $"视口偏移：({Viewport.OffsetX:0}, {Viewport.OffsetY:0})。";
    }

    private void UpdateCommandStates()
    {
        ZoomInCommand.RaiseCanExecuteChanged();
        ZoomOutCommand.RaiseCanExecuteChanged();
        ResetViewportCommand.RaiseCanExecuteChanged();
    }
}
```

- [ ] **Step 4: 重新运行测试并确认通过**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter EditorSurfaceViewModelTests -v minimal
```

Expected:

- `Passed!`，并且 `EditorSurfaceViewModelTests` 的 4 个测试全部通过。

- [ ] **Step 5: 提交编辑器核心 view model**

Run:

```powershell
git add 'tests/InkboardPdfStudio.Tests/ViewModels/EditorSurfaceViewModelTests.cs' 'src/InkboardPdfStudio/Infrastructure/ObservableObject.cs' 'src/InkboardPdfStudio/Infrastructure/RelayCommand.cs' 'src/InkboardPdfStudio/Editor/Core/EditorDocumentSnapshot.cs' 'src/InkboardPdfStudio/ViewModels/EditorSurfaceViewModel.cs'
git commit -m "feat: add editor surface view model"
```

Expected:

- Git 提交成功。

### Task 4: 建立桌面壳体装配层

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs`
- Create: `C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs`

- [ ] **Step 1: 写失败测试**

```csharp
// C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\ViewModels\MainWindowViewModelTests.cs
using InkboardPdfStudio.ViewModels;
using Xunit;

namespace InkboardPdfStudio.Tests.ViewModels;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void Constructor_ShouldExposeEditorSurfaceAndLoadDemoDocument()
    {
        var viewModel = new MainWindowViewModel();

        Assert.Equal("Inkboard PDF Studio", viewModel.WindowTitle);
        Assert.Equal("阶段一目标：先验证画布边界、视口和手写闭环。", viewModel.WorkspaceHint);
        Assert.NotNull(viewModel.Surface);
        Assert.True(viewModel.Surface.HasDocument);
    }
}
```

- [ ] **Step 2: 运行测试并确认失败**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter MainWindowViewModelTests -v minimal
```

Expected:

- 失败并提示 `MainWindowViewModel` 未定义。

- [ ] **Step 3: 写最小实现**

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\ViewModels\MainWindowViewModel.cs
namespace InkboardPdfStudio.ViewModels;

public sealed class MainWindowViewModel
{
    public MainWindowViewModel()
    {
        Surface = new EditorSurfaceViewModel();
        Surface.LoadDemoDocument();
    }

    public string WindowTitle => "Inkboard PDF Studio";

    public string WorkspaceHint => "阶段一目标：先验证画布边界、视口和手写闭环。";

    public EditorSurfaceViewModel Surface { get; }
}
```

- [ ] **Step 4: 重新运行测试并确认通过**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' --filter MainWindowViewModelTests -v minimal
```

Expected:

- `Passed!`，并且 `MainWindowViewModelTests` 通过。

- [ ] **Step 5: 提交桌面壳体装配层**

Run:

```powershell
git add 'tests/InkboardPdfStudio.Tests/ViewModels/MainWindowViewModelTests.cs' 'src/InkboardPdfStudio/ViewModels/MainWindowViewModel.cs'
git commit -m "feat: add shell view model composition"
```

Expected:

- Git 提交成功。

### Task 5: 接入 WPF 编辑器画布并完成第一阶段闭环

**Files:**
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml`
- Create: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml.cs`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml`
- Modify: `C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs`

- [ ] **Step 1: 写最小 UI 适配实现**

```xml
<!-- C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml -->
<UserControl x:Class="InkboardPdfStudio.Views.Controls.EditorSurface"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             MinWidth="720"
             MinHeight="520">
    <Grid Background="#E2E8F0">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <Border Margin="16,16,16,12"
                Padding="14"
                Background="White"
                CornerRadius="14"
                BorderBrush="#CBD5E1"
                BorderThickness="1">
            <DockPanel>
                <StackPanel Orientation="Horizontal" DockPanel.Dock="Left">
                    <Button Margin="0,0,8,0"
                            Padding="12,8"
                            Content="加载演示页"
                            Command="{Binding LoadDemoDocumentCommand}" />
                    <Button Margin="0,0,8,0"
                            Padding="12,8"
                            Content="缩小"
                            Command="{Binding ZoomOutCommand}" />
                    <Button Margin="0,0,8,0"
                            Padding="12,8"
                            Content="放大"
                            Command="{Binding ZoomInCommand}" />
                    <Button Padding="12,8"
                            Content="重置视口"
                            Command="{Binding ResetViewportCommand}" />
                </StackPanel>

                <TextBlock DockPanel.Dock="Right"
                           VerticalAlignment="Center"
                           FontSize="16"
                           FontWeight="SemiBold"
                           Foreground="#0F172A"
                           Text="{Binding ZoomDisplay}" />
            </DockPanel>
        </Border>

        <Border Grid.Row="1"
                Margin="16,0,16,12"
                Padding="24"
                Background="#CBD5E1"
                CornerRadius="18">
            <Grid>
                <Canvas x:Name="WorkspaceCanvas"
                        Width="{Binding SurfaceWidth}"
                        Height="{Binding SurfaceHeight}"
                        HorizontalAlignment="Center"
                        VerticalAlignment="Center"
                        Background="Transparent"
                        MouseWheel="WorkspaceCanvas_OnMouseWheel"
                        MouseLeftButtonDown="WorkspaceCanvas_OnMouseLeftButtonDown"
                        MouseLeftButtonUp="WorkspaceCanvas_OnMouseLeftButtonUp"
                        MouseMove="WorkspaceCanvas_OnMouseMove"
                        MouseRightButtonDown="WorkspaceCanvas_OnMouseRightButtonDown"
                        MouseRightButtonUp="WorkspaceCanvas_OnMouseRightButtonUp"
                        StylusDown="WorkspaceCanvas_OnStylusDown"
                        StylusMove="WorkspaceCanvas_OnStylusMove"
                        StylusUp="WorkspaceCanvas_OnStylusUp">
                    <Border x:Name="PageRoot"
                            Width="{Binding SurfaceWidth}"
                            Height="{Binding SurfaceHeight}"
                            Background="White"
                            BorderBrush="#94A3B8"
                            BorderThickness="1"
                            CornerRadius="8"
                            IsHitTestVisible="False">
                        <Grid>
                            <TextBlock Margin="32"
                                       FontSize="18"
                                       Foreground="#475569"
                                       TextWrapping="Wrap"
                                       Text="{Binding SurfacePlaceholderText}" />
                            <Canvas x:Name="InkCanvasLayer"
                                    IsHitTestVisible="False" />
                        </Grid>
                    </Border>
                </Canvas>
            </Grid>
        </Border>

        <Border Grid.Row="2"
                Margin="16,0,16,16"
                Padding="12,8"
                Background="#0F172A"
                CornerRadius="12">
            <DockPanel>
                <TextBlock DockPanel.Dock="Left"
                           Foreground="White"
                           Text="{Binding StatusText}" />
                <TextBlock DockPanel.Dock="Right"
                           Foreground="#CBD5E1"
                           Text="左键/笔书写，右键拖动画布，滚轮缩放" />
            </DockPanel>
        </Border>
    </Grid>
</UserControl>
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\Views\Controls\EditorSurface.xaml.cs
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class EditorSurface : UserControl
{
    public EditorSurface()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) =>
        {
            RefreshViewport();
            RefreshInk();
        };
    }

    private EditorSurfaceViewModel? ViewModel => DataContext as EditorSurfaceViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged oldViewModel)
        {
            oldViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is INotifyPropertyChanged newViewModel)
        {
            newViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        RefreshViewport();
        RefreshInk();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorSurfaceViewModel.Viewport))
        {
            RefreshViewport();
        }

        if (e.PropertyName is nameof(EditorSurfaceViewModel.CurrentStrokePoints)
            or nameof(EditorSurfaceViewModel.CompletedStrokes))
        {
            RefreshInk();
        }
    }

    private void WorkspaceCanvas_OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.HandleMouseWheel(e.Delta);
        RefreshViewport();
        e.Handled = true;
    }

    private void WorkspaceCanvas_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var point = MapToDocumentPoint(e.GetPosition(WorkspaceCanvas));
        ViewModel.BeginStroke(point.X, point.Y);
        WorkspaceCanvas.CaptureMouse();
        RefreshInk();
        e.Handled = true;
    }

    private void WorkspaceCanvas_OnMouseMove(object sender, MouseEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            var point = MapToDocumentPoint(e.GetPosition(WorkspaceCanvas));
            ViewModel.AppendStrokePoint(point.X, point.Y);
            RefreshInk();
        }
        else if (e.RightButton == MouseButtonState.Pressed)
        {
            var point = e.GetPosition(WorkspaceCanvas);
            ViewModel.PanTo(point.X, point.Y);
            RefreshViewport();
        }
    }

    private void WorkspaceCanvas_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.CompleteStroke();
        WorkspaceCanvas.ReleaseMouseCapture();
        RefreshInk();
        e.Handled = true;
    }

    private void WorkspaceCanvas_OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var point = e.GetPosition(WorkspaceCanvas);
        ViewModel.BeginPan(point.X, point.Y);
        WorkspaceCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void WorkspaceCanvas_OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.EndPan();
        WorkspaceCanvas.ReleaseMouseCapture();
        RefreshViewport();
        e.Handled = true;
    }

    private void WorkspaceCanvas_OnStylusDown(object sender, StylusDownEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        var point = MapToDocumentPoint(e.GetPosition(WorkspaceCanvas));
        ViewModel.BeginStroke(point.X, point.Y, 0.7f);
        RefreshInk();
    }

    private void WorkspaceCanvas_OnStylusMove(object sender, StylusEventArgs e)
    {
        if (ViewModel is null || e.InAir)
        {
            return;
        }

        var point = MapToDocumentPoint(e.GetPosition(WorkspaceCanvas));
        ViewModel.AppendStrokePoint(point.X, point.Y, 0.7f);
        RefreshInk();
    }

    private void WorkspaceCanvas_OnStylusUp(object sender, StylusEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        ViewModel.CompleteStroke();
        RefreshInk();
    }

    private Point MapToDocumentPoint(Point workspacePoint)
    {
        var viewModel = ViewModel ?? throw new InvalidOperationException("EditorSurface 需要 EditorSurfaceViewModel。");
        return new Point(
            (workspacePoint.X - viewModel.Viewport.OffsetX) / viewModel.Viewport.Zoom,
            (workspacePoint.Y - viewModel.Viewport.OffsetY) / viewModel.Viewport.Zoom);
    }

    private void RefreshViewport()
    {
        if (ViewModel is null)
        {
            return;
        }

        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(new ScaleTransform(ViewModel.Viewport.Zoom, ViewModel.Viewport.Zoom));
        transformGroup.Children.Add(new TranslateTransform(ViewModel.Viewport.OffsetX, ViewModel.Viewport.OffsetY));
        PageRoot.RenderTransform = transformGroup;
    }

    private void RefreshInk()
    {
        if (ViewModel is null)
        {
            return;
        }

        InkCanvasLayer.Children.Clear();

        foreach (var stroke in ViewModel.CompletedStrokes)
        {
            InkCanvasLayer.Children.Add(CreatePolyline(stroke.Points, Brushes.DodgerBlue, 2.8));
        }

        if (ViewModel.CurrentStrokePoints.Count > 1)
        {
            InkCanvasLayer.Children.Add(CreatePolyline(ViewModel.CurrentStrokePoints, Brushes.SteelBlue, 2.2));
        }
    }

    private static Polyline CreatePolyline(IReadOnlyList<InkPoint> points, Brush brush, double thickness)
    {
        var polyline = new Polyline
        {
            Stroke = brush,
            StrokeThickness = thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };

        foreach (var point in points)
        {
            polyline.Points.Add(new Point(point.X, point.Y));
        }

        return polyline;
    }
}
```

```xml
<!-- C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml -->
<Window x:Class="InkboardPdfStudio.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:controls="clr-namespace:InkboardPdfStudio.Views.Controls"
        Title="{Binding WindowTitle}"
        Height="860"
        Width="1440"
        MinHeight="760"
        MinWidth="1180"
        WindowStartupLocation="CenterScreen">
    <Grid Background="#F5F7FA">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>

        <Border Margin="16,16,16,12"
                Padding="18,16"
                Background="White"
                CornerRadius="14"
                BorderBrush="#D7DEE7"
                BorderThickness="1">
            <DockPanel>
                <StackPanel DockPanel.Dock="Left">
                    <TextBlock FontSize="26"
                               FontWeight="SemiBold"
                               Foreground="#0F172A"
                               Text="{Binding WindowTitle}" />
                    <TextBlock Margin="0,6,0,0"
                               Foreground="#475569"
                               Text="{Binding WorkspaceHint}" />
                </StackPanel>

                <Border DockPanel.Dock="Right"
                        Padding="14,10"
                        Background="#EEF4FF"
                        CornerRadius="12">
                    <TextBlock Foreground="#1D4ED8"
                               Text="阶段一闭环：单页演示 + 视口缩放 + 基础笔迹输入" />
                </Border>
            </DockPanel>
        </Border>

        <controls:EditorSurface Grid.Row="1"
                                Margin="16,0,16,16"
                                DataContext="{Binding Surface}" />
    </Grid>
</Window>
```

```csharp
// C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\MainWindow.xaml.cs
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

- [ ] **Step 2: 运行测试，确认核心状态仍然通过**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet test 'C:\Users\Administrator\Documents\New project\tests\InkboardPdfStudio.Tests\InkboardPdfStudio.Tests.csproj' -v minimal
```

Expected:

- 全部单元测试通过。

- [ ] **Step 3: 构建主工程并确认生成 exe**

Run:

```powershell
$env:DOTNET_CLI_HOME = 'C:\Users\Administrator\Documents\New project\.dotnet-home'
dotnet build 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\InkboardPdfStudio.csproj' -c Debug
Test-Path 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

Expected:

- `Build succeeded.`
- `Test-Path` 输出 `True`。

- [ ] **Step 4: 手动冒烟验证第一阶段闭环**

Run:

```powershell
Start-Process 'C:\Users\Administrator\Documents\New project\src\InkboardPdfStudio\bin\Debug\net10.0-windows10.0.19041.0\InkboardPdfStudio.exe'
```

Expected:

- 主窗口打开，顶部出现阶段一说明。
- 中央出现单页演示画布。
- 左键拖动或触控笔书写时，画布上出现蓝色折线笔迹。
- 鼠标滚轮能够放大缩小页面。
- 右键拖动画布时，页面产生平移偏移。

- [ ] **Step 5: 提交第一阶段闭环**

Run:

```powershell
git add 'src/InkboardPdfStudio/Views/Controls/EditorSurface.xaml' 'src/InkboardPdfStudio/Views/Controls/EditorSurface.xaml.cs' 'src/InkboardPdfStudio/MainWindow.xaml' 'src/InkboardPdfStudio/MainWindow.xaml.cs'
git commit -m "feat: add phase one editor surface shell"
```

Expected:

- Git 提交成功。
