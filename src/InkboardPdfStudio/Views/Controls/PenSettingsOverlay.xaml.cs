using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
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
    private readonly DispatcherTimer _captureTimeout = new() { Interval = TimeSpan.FromSeconds(8) };
    private string? _buttonObservation;

    public PenSettingsOverlay()
    {
        InitializeComponent();
        if (RemotePenMode.Trial) RemotePenByDefault.Visibility = Visibility.Collapsed;
        PreviewKeyDown += OnShortcutCapturePreviewKeyDown;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) EndShortcutCapture();
            else
            {
                MeasurePenButton.Content = PenTrial.Recording || PenTrial.HasResult ? "查看测量" : "开始测量";
                if (!RemotePenMode.Trial) RemotePenByDefault.IsChecked = RemotePenMode.ReadDefault();
            }
        };
        _captureTimeout.Tick += (_, _) =>
        {
            var gesture = _shortcutCaptureTarget == ShortcutCaptureTarget.DoubleTap ? "双击" : "轻捏";
            var outcome = _buttonObservation is null
                ? "未收到快捷键或可识别的笔按钮，请检查 VoidLink 的手势映射。"
                : $"收到{_buttonObservation}，未收到快捷键。可在下方绑定笔按钮。";
            PenSessionTrace.Current?.Mapping(gesture, _buttonObservation is null
                ? "8 秒内未见快捷键或笔按钮" : "8 秒内有笔按钮，无快捷键");
            ResolveEditorViewModel()?.PenSettings.RecordRawInput($"{gesture} · 8 秒内{outcome}");
            EndShortcutCapture();
        };
    }

    private void RemotePenByDefault_Click(object sender, RoutedEventArgs e)
    {
        if (RemotePenMode.Trial) return;
        var settings = ResolveEditorViewModel()?.PenSettings;
        try
        {
            bool enabled = RemotePenByDefault.IsChecked == true;
            RemotePenMode.SaveDefault(enabled);
            settings?.RecordRawInput(enabled
                ? "已保存。下次正常启动时启用远程笔，默认使用 F9 和 F10。"
                : "已保存。下次正常启动时使用本地笔设置。");
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            RemotePenByDefault.IsChecked = RemotePenMode.ReadDefault();
            settings?.RecordRawInput("未能保存远程笔选项，请检查本机配置目录的写入权限。");
        }
    }

    private void CaptureDoubleTapShortcutButton_Click(object sender, RoutedEventArgs e)
        => BeginShortcutCapture(ShortcutCaptureTarget.DoubleTap);

    private void CaptureSqueezeShortcutButton_Click(object sender, RoutedEventArgs e)
        => BeginShortcutCapture(ShortcutCaptureTarget.Squeeze);

    private void BeginShortcutCapture(ShortcutCaptureTarget target)
    {
        _captureTimeout.Stop();
        _buttonObservation = null;
        _shortcutCaptureTarget = target;
        PenSessionTrace.Current?.Mapping(target == ShortcutCaptureTarget.DoubleTap ? "双击" : "轻捏", "等待按键或笔按钮");
        _captureTimeout.Start();
        if (ResolveEditorViewModel()?.PenSettings is { } settings)
        {
            settings.IsCapturingShortcut = true;
            settings.RecordRawInput(target == ShortcutCaptureTarget.DoubleTap
                ? "请在 8 秒内双击笔身，Esc 取消。" : "请在 8 秒内轻捏笔身，Esc 取消。");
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
        => CaptureKey(e);

    internal void ObserveButton(string description)
    {
        if (_shortcutCaptureTarget != ShortcutCaptureTarget.None)
            _buttonObservation = description;
    }

    internal void CaptureKey(KeyEventArgs e)
    {
        if (_shortcutCaptureTarget == ShortcutCaptureTarget.None)
        {
            return;
        }

        e.Handled = true;
        if (e.IsRepeat) return;
        var key = PenGestureShortcut.MainKey(e);
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndShortcutCapture();
            e.Handled = true;
            return;
        }

        if (!PenGestureShortcut.TryCreate(key, Keyboard.Modifiers, out var shortcut))
        {
            // 修饰键单独按下时继续等待主键。
            e.Handled = true;
            return;
        }

        PenSessionTrace.Current?.Mapping(_shortcutCaptureTarget == ShortcutCaptureTarget.DoubleTap ? "双击" : "轻捏",
            $"收到快捷键 {shortcut}");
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
        _captureTimeout.Stop();
        if (_shortcutCaptureTarget == ShortcutCaptureTarget.None) return;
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
    {
        EndShortcutCapture();
        ResolveEditorViewModel()?.PenSettings.ResetToDefaults();
    }

    private void ResetInputDiagnosticsButton_Click(object sender, RoutedEventArgs e)
    {
        EndShortcutCapture();
        ResolveEditorViewModel()?.PenSettings.ResetInputDiagnostics();
        PenTrial.Reset();
        MeasurePenButton.Content = "开始测量";
    }

    private void MeasurePenButton_Click(object sender, RoutedEventArgs e)
    {
        EndShortcutCapture();
        if (PenTrial.Recording || PenTrial.HasResult)
        {
            PenTrial.ShowReport(Window.GetWindow(this));
            return;
        }
        PenTrial.Start();
        ResolveEditorViewModel()?.ClosePenSettings();
    }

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
