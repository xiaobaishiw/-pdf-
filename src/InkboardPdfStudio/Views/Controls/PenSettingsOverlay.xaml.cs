using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>
/// 软件内“通用数位板驱动”设置面板：识别笔按键并允许在软件内重新指定其动作。
/// </summary>
public partial class PenSettingsOverlay : UserControl
{
    public static readonly DependencyProperty EditorViewModelProperty =
        DependencyProperty.Register(
            nameof(EditorViewModel),
            typeof(EditorViewModel),
            typeof(PenSettingsOverlay),
            new PropertyMetadata(null));

    private enum ShortcutCaptureTarget
    {
        None,
        DoubleTap,
        Squeeze,
    }

    private ShortcutCaptureTarget _shortcutCaptureTarget;

    public PenSettingsOverlay()
    {
        InitializeComponent();
        PreviewKeyDown += OnShortcutCapturePreviewKeyDown;
    }

    private void CaptureDoubleTapShortcutButton_Click(object sender, RoutedEventArgs e)
        => BeginShortcutCapture(ShortcutCaptureTarget.DoubleTap);

    private void CaptureSqueezeShortcutButton_Click(object sender, RoutedEventArgs e)
        => BeginShortcutCapture(ShortcutCaptureTarget.Squeeze);

    private void BeginShortcutCapture(ShortcutCaptureTarget target)
    {
        _shortcutCaptureTarget = target;
        if (ResolveEditorViewModel()?.PenSettings is { } settings)
        {
            settings.IsCapturingShortcut = true;
        }

        ResetShortcutButtonPrompts();
        if (target == ShortcutCaptureTarget.DoubleTap)
        {
            PenDoubleTapShortcutButton.Content = "请按下快捷键…";
        }
        else
        {
            PenSqueezeShortcutButton.Content = "请按下快捷键…";
        }

        Focusable = true;
        Focus();
        Keyboard.Focus(this);
    }

    private void OnShortcutCapturePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_shortcutCaptureTarget == ShortcutCaptureTarget.None)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndShortcutCapture();
            e.Handled = true;
            return;
        }

        if (!PenGestureShortcut.TryCreate(key, Keyboard.Modifiers, out _))
        {
            // 修饰键单独按下时继续等待主键。
            e.Handled = true;
            return;
        }

        var settings = ResolveEditorViewModel()?.PenSettings;
        if (_shortcutCaptureTarget == ShortcutCaptureTarget.DoubleTap)
        {
            settings?.SetDoubleTapShortcut(key, Keyboard.Modifiers);
        }
        else
        {
            settings?.SetSqueezeShortcut(key, Keyboard.Modifiers);
        }

        EndShortcutCapture();
        e.Handled = true;
    }

    private void EndShortcutCapture()
    {
        _shortcutCaptureTarget = ShortcutCaptureTarget.None;
        if (ResolveEditorViewModel()?.PenSettings is { } settings)
        {
            settings.IsCapturingShortcut = false;
        }

        ResetShortcutButtonPrompts();
    }

    private void ResetShortcutButtonPrompts()
    {
        if (PenDoubleTapShortcutButton is not null)
        {
            PenDoubleTapShortcutButton.Content = "按下捕获";
        }

        if (PenSqueezeShortcutButton is not null)
        {
            PenSqueezeShortcutButton.Content = "按下捕获";
        }
    }

    public EditorViewModel? EditorViewModel
    {
        get => (EditorViewModel?)GetValue(EditorViewModelProperty);
        set => SetValue(EditorViewModelProperty, value);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        EndShortcutCapture();
        ResolveEditorViewModel()?.ClosePenSettings();
    }

    private void DoneButton_Click(object sender, RoutedEventArgs e)
    {
        EndShortcutCapture();
        ResolveEditorViewModel()?.ClosePenSettings();
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
        => ResolveEditorViewModel()?.PenSettings.ResetToDefaults();

    private void ResetInputDiagnosticsButton_Click(object sender, RoutedEventArgs e)
        => ResolveEditorViewModel()?.PenSettings.ResetInputDiagnostics();

    /// <summary>
    /// 关闭按钮不能依赖任何命令绑定：只要宿主把编辑器视图模型传进来（或位于其视觉/逻辑树上），
    /// 面板就必须能被关掉，避免再次出现“窗口关不掉”。
    /// </summary>
    private EditorViewModel? ResolveEditorViewModel()
    {
        if (EditorViewModel is not null)
        {
            return EditorViewModel;
        }

        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is FrameworkElement { DataContext: EditorViewModel editor })
            {
                return editor;
            }

            var parent = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : null;
            current = parent ?? LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
