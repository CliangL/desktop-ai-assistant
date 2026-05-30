using System.IO;
using System.Threading;
using System.Windows;
using DesktopAiAssistant.Services;

namespace DesktopAiAssistant;

public partial class App : Application
{
    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        AppPaths.EnsureCreated();
        Log("Starting DesktopAiAssistant.");

        _mutex = new Mutex(initiallyOwned: true, "DesktopAiAssistant.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            Log("Another instance is already running. Shutting down.");
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log("Dispatcher exception: " + args.Exception);
            MessageBox.Show(args.Exception.Message, "桌面AI助手启动错误", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log("Unhandled exception: " + args.ExceptionObject);
        };

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log("Exiting DesktopAiAssistant.");
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public static void Log(string message)
    {
        try
        {
            AppPaths.EnsureCreated();
            File.AppendAllText(
                Path.Combine(AppPaths.AppDataDirectory, "app.log"),
                $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never stop startup.
        }
    }
}
