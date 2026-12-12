using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.Views;

public partial class MoveFolderDialog : Window
{
    private readonly List<FolderMoveTargetItem> _allTargets = new();
    private readonly List<MoveTargetNode> _fullTree = new();
    private MoveTargetNode? _selectedNode;
    private string _searchText = string.Empty;
    private readonly Func<string?, string, string>? _createFolderCallback;

    private MoveFolderDialog(Func<string?, string, string>? createFolderCallback)
    {
        InitializeComponent();
        _createFolderCallback = createFolderCallback;
    }

    public FolderMoveTargetItem? SelectedTarget => _selectedNode?.Target;

    public bool NavigateToTarget => NavigateToTargetCheckBox.IsChecked == true;

    public static MoveFolderDialog Create(
        Window? owner,
        string sourceFolderName,
        string sourceFolderPath,
        IReadOnlyList<FolderMoveTargetItem> targets,
        Func<string?, string, string>? createFolderCallback = null)
    {
        var dialog = new MoveFolderDialog(createFolderCallback)
        {
            Owner = owner,
        };

        dialog.SourceFolderName.Text = sourceFolderName;
        dialog.SourceFolderPath.Text = sourceFolderPath;

        dialog._allTargets.AddRange(targets);
        dialog._fullTree.AddRange(BuildTree(targets));
        dialog.TargetsTreeView.ItemsSource = dialog._fullTree;

        if (createFolderCallback is null)
        {
            dialog.NewFolderButton.Visibility = Visibility.Collapsed;
        }

        // 新建窗口在主题应用之后创建，这里补一次 DWM 暗色标题栏适配。
        dialog.Loaded += (_, _) => ThemeManager.Shared.ApplyWindowTheme(dialog);
        return dialog;
    }

    // ===== 树构建：平铺目标列表按 Breadcrumb 分段挂载，源及其子孙必被上游排除，
    // 因此任何非根条目的中间层级都必然存在于列表中（缺失则防御性跳过）。 =====

    private static List<MoveTargetNode> BuildTree(IReadOnlyList<FolderMoveTargetItem> items)
    {
        var roots = new List<MoveTargetNode>();
        var byPath = new Dictionary<string, MoveTargetNode>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (item.IsRoot)
            {
                var rootNode = new MoveTargetNode(item);
                roots.Add(rootNode);
                byPath[string.Empty] = rootNode;
                continue;
            }

            if (roots.Count == 0)
            {
                continue;
            }

            var segments = item.Breadcrumb.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var parent = roots[0];
            var path = string.Empty;
            var missingMiddle = false;
            for (var index = 0; index < segments.Length - 1; index++)
            {
                path = path.Length == 0 ? segments[index] : $"{path}/{segments[index]}";
                if (!byPath.TryGetValue(path, out var next))
                {
                    missingMiddle = true;
                    break;
                }

                parent = next;
            }

            if (missingMiddle)
            {
                continue;
            }

            var node = new MoveTargetNode(item);
            parent.Children.Add(node);
            byPath[string.Join('/', segments)] = node;
        }

        return roots;
    }

    private void TargetsTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _selectedNode = e.NewValue as MoveTargetNode;
        ConfirmButton.IsEnabled = _selectedNode is not null;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox)
        {
            return;
        }

        _searchText = textBox.Text?.Trim() ?? string.Empty;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_searchText))
        {
            // 恢复原树：过滤期间未触碰原树节点，展开状态保持不变。
            TargetsTreeView.ItemsSource = _fullTree;
        }
        else
        {
            TargetsTreeView.ItemsSource = FilterTree(_fullTree, _searchText);
        }

        // 过滤重建 ItemsSource 后原选中节点不再属于当前树，重置选择。
        _selectedNode = null;
        ConfirmButton.IsEnabled = false;
    }

    /// <summary>过滤树：保留匹配节点（连同完整子树）及其祖先链（祖先自动展开）。</summary>
    private static List<MoveTargetNode> FilterTree(IReadOnlyList<MoveTargetNode> nodes, string query)
    {
        var result = new List<MoveTargetNode>();
        foreach (var node in nodes)
        {
            var kept = FilterNode(node, query);
            if (kept is not null)
            {
                result.Add(kept);
            }
        }

        return result;
    }

    private static MoveTargetNode? FilterNode(MoveTargetNode node, string query)
    {
        var selfMatch = node.Target.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        node.Target.Breadcrumb.Contains(query, StringComparison.OrdinalIgnoreCase);

        if (selfMatch)
        {
            // 自身匹配：连同完整子树保留并展开，便于查看匹配项下的结构。
            return CloneNode(node, expand: true);
        }

        var keptChildren = new List<MoveTargetNode>();
        foreach (var child in node.Children)
        {
            var kept = FilterNode(child, query);
            if (kept is not null)
            {
                keptChildren.Add(kept);
            }
        }

        if (keptChildren.Count == 0)
        {
            return null;
        }

        // 仅子级命中：祖先保留并自动展开，保证结果可见。
        var ancestor = new MoveTargetNode(node.Target) { IsExpanded = true };
        ancestor.Children.AddRange(keptChildren);
        return ancestor;
    }

    private static MoveTargetNode CloneNode(MoveTargetNode node, bool expand)
    {
        var clone = new MoveTargetNode(node.Target) { IsExpanded = expand };
        foreach (var child in node.Children)
        {
            clone.Children.Add(CloneNode(child, expand));
        }

        return clone;
    }

    private void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_createFolderCallback is null)
        {
            return;
        }

        var parentPath = _selectedNode?.Target.FolderPath;
        var parentTitle = _selectedNode?.Target.Title ?? "根目录";
        var description = parentPath is null
            ? "在根目录下创建新文件夹。"
            : $"在 {parentTitle} 下创建新文件夹。";

        var dialog = FolderDialog.CreateNameDialog(
            this,
            "新建文件夹",
            description);

        if (dialog.ShowDialog() == true)
        {
            try
            {
                _createFolderCallback(parentPath, dialog.FolderName);

                MessageBox.Show(
                    this,
                    $"文件夹 {dialog.FolderName} 创建成功。\n\n请重新选择目标位置。",
                    "创建成功",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    ex.Message,
                    "创建文件夹失败",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNode is null)
        {
            return;
        }

        DialogResult = true;
    }

    /// <summary>树节点：Target + 子级 + 展开状态（IsExpanded 双向绑定到容器）。</summary>
    private sealed class MoveTargetNode : INotifyPropertyChanged
    {
        private bool _isExpanded;

        public MoveTargetNode(FolderMoveTargetItem target)
        {
            Target = target;
        }

        public FolderMoveTargetItem Target { get; }

        public List<MoveTargetNode> Children { get; } = new();

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value)
                {
                    return;
                }

                _isExpanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
