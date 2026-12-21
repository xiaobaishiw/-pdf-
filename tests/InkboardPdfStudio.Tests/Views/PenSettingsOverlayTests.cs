using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Services.Input;
using InkboardPdfStudio.Tests.ViewModels;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static class PenSettingsOverlayTests
{
    public static void Run()
    {
        // WPF 控件必须在 STA 线程上创建，这里把每个用例包一层，避免影响整个测试进程的线程模型。
        OnStaThread(HostWiring_ShouldResolveTheEditorViewModel);
        OnStaThread(CloseButton_ShouldCloseThePanel);
        OnStaThread(DoneButton_ShouldCloseThePanel);
        OnStaThread(ResetButton_ShouldClearCustomBindings);
        OnStaThread(InputDiagnostics_ShouldBeVisibleAndResettable);
        OnStaThread(RemotePenPreference_ShouldRoundTripWithoutChangingLiveRenderer);
    }

    private static void RemotePenPreference_ShouldRoundTripWithoutChangingLiveRenderer()
    {
        var (overlay, vm) = CreateOverlay();
        var choice = (CheckBox)overlay.FindName("RemotePenByDefault");
        if (RemotePenMode.Trial)
        {
            TestAssert.Equal(Visibility.Collapsed, choice.Visibility);
            return;
        }
        var live = RemotePenMode.Enabled;
        var before = RemotePenMode.ReadDefault();
        var path = (string)AppContext.GetData("Inkboard.RemotePenPreferencePath")!;
        try
        {
            foreach (var enabled in new[] { true, false, true })
            {
                choice.IsChecked = enabled;
                choice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                TestAssert.Equal(enabled, RemotePenMode.ReadDefault());
                TestAssert.Equal(live, RemotePenMode.Enabled);
                TestAssert.True(vm.PenSettings.LastRawInputDisplay.Contains("已保存"));
            }
            System.IO.File.WriteAllText(path, "damaged");
            TestAssert.True(!RemotePenMode.ReadDefault());
        }
        finally
        {
            if (before) RemotePenMode.SaveDefault(true);
            else if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
    }

    private static void OnStaThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("Pen settings overlay test failed on the STA thread.", failure);
        }
    }

    private static void HostWiring_ShouldResolveTheEditorViewModel()
    {
        var (overlay, viewModel) = CreateOverlay();

        TestAssert.Same(
            viewModel,
            overlay.EditorViewModel!,
            "The host must hand the editor view model to the overlay; otherwise every button in the panel is dead.");
    }

    private static void CloseButton_ShouldCloseThePanel()
    {
        var (overlay, viewModel) = CreateOverlay();
        viewModel.OpenPenSettings();
        TestAssert.True(viewModel.IsPenSettingsOpen, "The panel must be open before the close button is exercised.");

        Click(overlay, "PenSettingsCloseButton");

        TestAssert.True(
            !viewModel.IsPenSettingsOpen,
            "The ✕ button must close the pen settings panel instead of leaving it stuck on screen.");
    }

    private static void DoneButton_ShouldCloseThePanel()
    {
        var (overlay, viewModel) = CreateOverlay();
        viewModel.OpenPenSettings();

        Click(overlay, "PenSettingsDoneButton");

        TestAssert.True(!viewModel.IsPenSettingsOpen, "The footer 完成 button must close the pen settings panel.");
    }

    private static void ResetButton_ShouldClearCustomBindings()
    {
        var (overlay, viewModel) = CreateOverlay();
        viewModel.ObservePenButtonInput(PenButtonMapping.RightClickKey, null);
        viewModel.PenSettings.LastPressed!.Action = PenButtonAction.None;
        TestAssert.Equal(1, viewModel.PenSettings.Export().Count);

        Click(overlay, "PenSettingsResetButton");

        TestAssert.Equal(
            0,
            viewModel.PenSettings.Export().Count,
            "The 恢复默认 button must reach the editor view model and drop custom pen bindings.");
    }

    private static void InputDiagnostics_ShouldBeVisibleAndResettable()
    {
        var (overlay, viewModel) = CreateOverlay();
        PenInputDiagnostics.Shared.RecordStylus("Voidlink", new[] { 0.2f, 0.8f });
        overlay.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

        TestAssert.True(
            viewModel.PenSettings.InputDiagnosticsDisplayText.Contains("检测到压感变化", StringComparison.Ordinal),
            "The pen settings panel should expose the latest stylus pressure diagnostics.");

        Click(overlay, "PenInputDiagnosticsResetButton");

        TestAssert.Equal(
            "尚未收到笔输入。",
            viewModel.PenSettings.InputDiagnosticsDisplayText,
            "The diagnostics reset button should clear the displayed input snapshot.");
    }

    private static (PenSettingsOverlay Overlay, EditorViewModel ViewModel) CreateOverlay()
    {
        var viewModel = TestEditorViewModelFactory.Create();

        // Mirrors EditorLayout.xaml: the editor view model sits on the host data context, the
        // overlay resolves its own content data context and receives the editor through an
        // ancestor binding. Setting a local DataContext on the overlay instead silently nulls
        // the property and leaves every button in the panel dead.
        var host = new UserControl { DataContext = viewModel };
        var layer = new Grid { Background = Brushes.Transparent };
        var overlay = new PenSettingsOverlay();
        overlay.SetBinding(
            PenSettingsOverlay.EditorViewModelProperty,
            new Binding("DataContext")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(UserControl), 1),
            });
        layer.Children.Add(overlay);
        host.Content = layer;

        overlay.Dispatcher.Invoke(() => { }, DispatcherPriority.SystemIdle);
        return (overlay, viewModel);
    }

    private static void Click(FrameworkElement root, string buttonName)
    {
        var button = root.FindName(buttonName) as Button;
        TestAssert.True(button is not null, $"The pen settings panel must expose a '{buttonName}' button.");
        button!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
}
