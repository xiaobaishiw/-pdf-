using System.Collections.Generic;
using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

/// <summary>
/// 移动功能冒烟测试。
/// 闪退根因（实测修正）：点击“移动到”时 GetMoveTargets 里新加的 CountItems
/// 遍历异常目录（IOException/UnauthorizedAccessException）穿透无兑底的点击处理，
/// 异常直接导致进程退出。修复：CountItems 异常安全 + 对话框全流程纳入
/// RunFolderOperation 兑底。早期怀疑 Margin="auto" 是根因，被
/// AssertThicknessConverterAcceptsAuto 实测否定——保留该断言以锁死结论。
/// </summary>
public static class MoveFolderDialogSmokeTests
{
    public static void Run()
    {
        ConstructingTheDialog_ShouldNotThrow();
        GetMoveTargets_ShouldCarryMetadataAndExcludeSource();
        ThicknessConverterBehavior_IsDocumented();
        ModelMetadata_ShouldCarryBreadcrumbIndentAndCounts();
    }

    private static void ConstructingTheDialog_ShouldNotThrow()
    {
        var targets = new List<FolderMoveTargetItem>
        {
            new("我的文件库", "C:\\library", "根目录", 3, 0, true),
            new("项目资料", "C:\\library\\项目资料", "项目资料", 5, 1, false),
            new("归档", "C:\\library\\项目资料\\归档", "项目资料/归档", 0, 2, false),
        };

        // InitializeComponent 在构造时解析 XAML；任何无效标记都会在这里抛出。
        var dialog = MoveFolderDialog.Create(null, "测试源文件夹", "测试源路径", targets);

        TestAssert.True(dialog.SelectedTarget is null, "新建对话框不应预选任何目标。");
        TestAssert.True(!dialog.NavigateToTarget, "“移动后跳转”选项默认关闭。");
        TestAssert.True(
            dialog.FindName("NavigateToTargetCheckBox") is not null,
            "导航选项控件必须存在（XAML namescope 已注册）。");

        // 树形结构：平铺目标按 Breadcrumb 挂载，本组数据只有一个根。
        var tree = dialog.FindName("TargetsTreeView") as System.Windows.Controls.TreeView;
        TestAssert.True(tree is not null, "目标树控件必须存在。");
        TestAssert.Equal(1, tree!.Items.Count, "应构建出唯一根节点（我的文件库）。");
        // 默认折叠由模板保证：ItemsHost 初始 Visibility=Collapsed，仅 IsExpanded=True 显示；
        // 节点初始 IsExpanded=false（MoveTargetNode 默认值）。
        TestAssert.True(dialog.SelectedTarget is null, "树构建后仍无选中项。");
    }

    private static void GetMoveTargets_ShouldCarryMetadataAndExcludeSource()
    {
        var root = Path.Combine(Path.GetTempPath(), $"move-targets-{Guid.NewGuid():N}");
        try
        {
            var keepA = Directory.CreateDirectory(Path.Combine(root, "保留A")).FullName;
            var keepB = Directory.CreateDirectory(Path.Combine(root, "保留B")).FullName;
            var source = Directory.CreateDirectory(Path.Combine(root, "源文件夹")).FullName;
            var sourceChild = Directory.CreateDirectory(Path.Combine(source, "源子孙")).FullName;
            File.WriteAllText(Path.Combine(keepA, "doc.pdf"), "x");

            var service = new DocumentLibraryService(root, Path.Combine(root, "meta.json"));
            var targets = service.GetMoveTargets(source);

            // 源及其子孙绝不能作为移动目标出现。
            TestAssert.True(
                targets.All(t => !t.FolderPath.Equals(source, StringComparison.OrdinalIgnoreCase) &&
                                 !t.FolderPath.Equals(sourceChild, StringComparison.OrdinalIgnoreCase)),
                "源文件夹及其子孙必须被排除。");

            var rootTarget = targets[0];
            TestAssert.True(rootTarget.IsRoot, "第一个目标应是根目录。");
            TestAssert.Equal(3, rootTarget.ItemCount, "根目录项目数应正确统计（2 子目录 + 1 文档）——CountItems 异常安全路径的正例。");

            var targetA = targets.First(t => t.Title == "保留A");
            TestAssert.Equal("保留A", targetA.Breadcrumb);
            TestAssert.Equal(1, targetA.ItemCount, "保留A 内有 1 个文档。");
            TestAssert.Equal(1, targetA.Depth, "根目录下一层深度为 1。");
            TestAssert.True(!targetA.IsRoot);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// 实测结论锁死：WPF ThicknessConverter 接受 "auto"，所以 Margin="auto"
    /// 并非闪退根因（此断言曾纠正过一次错误判断，防止将来重新误诊）。
    /// </summary>
    private static void ThicknessConverterBehavior_IsDocumented()
    {
        var converted = false;
        try
        {
            System.ComponentModel.TypeDescriptor
                .GetConverter(typeof(System.Windows.Thickness))
                .ConvertFromInvariantString("0,0,auto,0");
            converted = true;
        }
        catch (Exception)
        {
            converted = false;
        }

        TestAssert.True(converted, "ThicknessConverter 接受 auto——若失败说明 WPF 行为变化，闪退根因需重新排查。");
    }

    private static void ModelMetadata_ShouldCarryBreadcrumbIndentAndCounts()
    {
        var target = new FolderMoveTargetItem("子文件夹", "C:\\library\\子文件夹", "父/子文件夹", 4, 2, false);

        TestAssert.Equal("子文件夹", target.Title);
        TestAssert.Equal("父/子文件夹", target.Breadcrumb);
        TestAssert.Equal(4, target.ItemCount);
        TestAssert.Equal("40,0,0,0", target.IndentMargin, "二层缩进应为 40px。");
        TestAssert.True(!target.IsRoot, "非根目录标记。");

        var root = new FolderMoveTargetItem("我的文件库", "C:\\library", "根目录", 7, 0, true);
        TestAssert.Equal("0,0,0,0", root.IndentMargin, "根目录不缩进。");
        TestAssert.True(root.IsRoot, "根目录标记。");
    }
}
