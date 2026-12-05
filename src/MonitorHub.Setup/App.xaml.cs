using System.Windows;
using System.Windows.Threading;

namespace MonitorHub.Setup;

public partial class App : Application
{
    public App()
    {
        // Show unexpected failures instead of exiting silently. Nothing is written to disk.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"MonitorHub Setup hit an unexpected error and will close.\n\n{e.Exception.GetType().Name}: {e.Exception.Message}",
            "MonitorHub Setup", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        Current?.Shutdown(1);
    }
}
