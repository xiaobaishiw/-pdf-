using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        UiMotion.Initialize();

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
