using System.Windows;
using System.Windows.Threading;
using GSAICaddieBridge.Logging;

namespace GSAICaddieBridge;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            BridgeLogger.Instance.Error("UnhandledException", (args.ExceptionObject as Exception)?.ToString() ?? args.ExceptionObject?.ToString() ?? "unknown");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // v0.1 principle: an internal error must never take down the whole program.
        BridgeLogger.Instance.Error("DispatcherUnhandledException", e.Exception.ToString());
        e.Handled = true;
    }
}
