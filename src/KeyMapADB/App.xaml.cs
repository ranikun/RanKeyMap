using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace KeyMapADB;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    public static bool Autostart { get; private set; }
    public static bool StartMinimized { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        ParseArguments(e.Args);

        var elevatedRestart = e.Args.Any(arg =>
            arg.Equals("--elevated-restart", StringComparison.OrdinalIgnoreCase));
        _singleInstanceMutex = new Mutex(false, "ADBKeyMap.SingleInstance.v1");
        _ownsMutex = _singleInstanceMutex.WaitOne(
            elevatedRestart ? TimeSpan.FromSeconds(8) : TimeSpan.Zero);
        if (!_ownsMutex)
        {
            MessageBox.Show("ADB KeyMap 已经在运行。请从系统托盘打开。", "ADB KeyMap",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            TryWriteCrashLog(args.ExceptionObject as Exception);
        };

        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static void ParseArguments(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.Equals("--autostart", StringComparison.OrdinalIgnoreCase))
            {
                Autostart = true;
            }
            else if (arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
            {
                StartMinimized = true;
            }
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        TryWriteCrashLog(e.Exception);
        e.Handled = true;
        MessageBox.Show("程序遇到未处理的异常：\n\n" + e.Exception.Message, "ADB KeyMap",
            MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static void TryWriteCrashLog(Exception? exception)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADBKeyMap", "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}\n\n");
        }
        catch
        {
            // Ignore logging failures.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (MainWindow is MainWindow main && main.ViewModel is not null)
        {
            try
            {
                main.ViewModel.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(4));
            }
            catch
            {
                // Do not prevent shutdown.
            }
        }

        if (_ownsMutex)
        {
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        }

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}