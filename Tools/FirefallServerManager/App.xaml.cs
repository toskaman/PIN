using System;
using System.IO;
using System.Windows;

namespace FirefallServerManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var logPath = Path.Combine(AppContext.BaseDirectory, "server_manager_debug.log");
        try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] App.OnStartup starting...\n"); } catch {}

        DispatcherUnhandledException += (sender, args) =>
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] DISPATCHER ERROR: {args.Exception}\n"); } catch {}
            MessageBox.Show($"An error occurred:\n{args.Exception.Message}\n\nDetails in server_manager_debug.log", "Firefall Server Manager Error", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] CRITICAL ERROR: {args.ExceptionObject}\n"); } catch {}
        };

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (sender, args) =>
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] UNOBSERVED TASK ERROR: {args.Exception}\n"); } catch {}
            args.SetObserved();
        };

        try
        {
            var mainWindow = new Views.MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] MainWindow created and shown successfully.\n"); } catch {}
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] STARTUP ERROR: {ex}\n"); } catch {}
            MessageBox.Show(ex.ToString(), "Firefall Server Manager Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "server_manager_debug.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] App.OnExit called with exit code: {e.ApplicationExitCode}\n"); } catch {}
        base.OnExit(e);
    }
}
