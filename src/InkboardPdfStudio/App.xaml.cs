using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            DebugLog.WriteException("DispatcherUnhandledException", args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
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
}
