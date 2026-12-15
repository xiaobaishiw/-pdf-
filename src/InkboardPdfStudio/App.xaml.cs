using InkboardPdfStudio.Infrastructure;
using System.Windows;

namespace InkboardPdfStudio;

public partial class App : System.Windows.Application
{
    public ThemeManager ThemeManager { get; } = ThemeManager.Shared;

    private SingleInstanceActivation? _singleInstance;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        UiMotion.Initialize();
        ThemeManager.Initialize();

        DispatcherUnhandledException += (_, args) =>
        {
            TrySaveRecoverySnapshots();
            DebugLog.WriteException("DispatcherUnhandledException", args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                TrySaveRecoverySnapshots();
                DebugLog.WriteException("UnhandledException", exception);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            DebugLog.WriteException("UnobservedTaskException", args.Exception);
        };

        DebugLog.Write("Application starting.");
        base.OnStartup(e);

        // 文件关联/二次启动：命令行里带文档路径。已有实例在运行时把路径转发过去，
        // 由那个实例打开并前置窗口；否则本实例直接打开。
        var startupFiles = SingleInstanceActivation.GetSupportedDocumentPaths(e.Args);
        var activation = new SingleInstanceActivation();
        if (!activation.IsPrimaryInstance)
        {
            if (SingleInstanceActivation.TryForward(startupFiles))
            {
                DebugLog.Write("Activation files forwarded to the primary instance; shutting down.");
                activation.Dispose();
                Shutdown();
                return;
            }

            DebugLog.Write("Primary instance unreachable; continuing as a secondary window.");
        }

        _singleInstance = activation;
        activation.StartListener(paths => Dispatcher.BeginInvoke(new Action(() =>
        {
            (MainWindow as MainWindow)?.OpenExternalFiles(paths, activate: true);
        })));

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();

        if (startupFiles.Count > 0)
        {
            DebugLog.Write(FormattableString.Invariant($"Opening {startupFiles.Count} startup document(s)."));
            mainWindow.OpenExternalFiles(startupFiles, activate: false);
        }
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        if (!Services.Ocr.OcrResultCache.FinishPendingWrites(TimeSpan.FromSeconds(30)))
            DebugLog.Write("OCR cache shutdown timeout.");
        _singleInstance?.Dispose();
        _singleInstance = null;
        ThemeManager.Dispose();
        base.OnExit(e);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window)
        {
            ThemeManager.ApplyWindowTheme(window);
        }
    }

    private static void TrySaveRecoverySnapshots()
    {
        try
        {
            var application = Current;
            if (application?.MainWindow?.DataContext is not ViewModels.MainWindowViewModel viewModel)
            {
                return;
            }

            if (application.Dispatcher.CheckAccess())
            {
                viewModel.SaveRecoverySnapshots();
            }
            else
            {
                application.Dispatcher.Invoke(viewModel.SaveRecoverySnapshots);
            }
        }
        catch (Exception exception)
        {
            DebugLog.WriteException("Emergency recovery snapshot failed", exception);
        }
    }
}
