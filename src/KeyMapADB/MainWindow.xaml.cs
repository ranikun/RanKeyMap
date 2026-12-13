using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using KeyMapADB.Core;
using KeyMapADB.Services;
using KeyMapADB.Tray;
using KeyMapADB.Web;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace KeyMapADB;

public partial class MainWindow : Window
{
    private TrayService? _tray;
    private TrayMenuWindow? _trayMenu;
    private WebUiBridge? _bridge;
    private GlobalHotkeyService? _hotkeys;
    private bool _darkTheme = true;
    private bool _exiting;
    private bool _hiddenBalloonShown;
    private bool _initialized;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;
        ViewModel.PropertyChanged += ViewModelOnPropertyChanged;
        Loaded += OnLoaded;
        Closing += OnClosing;
        SourceInitialized += OnSourceInitialized;
    }

    public MainViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        CreateTray();
        CreateHotkeys();
        await ViewModel.InitializeAsync(App.Autostart, App.StartMinimized);
        UpdateTrayState();
        await InitializeWebViewAsync();

        if (App.StartMinimized || ViewModel.Settings.StartMinimized)
        {
            if (!HideToTray(showBalloon: true))
            {
                WindowState = WindowState.Minimized;
            }
        }
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ADBKeyMap",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);
            var screenshotFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ADBKeyMap",
                "shots");
            Directory.CreateDirectory(screenshotFolder);

            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await WebView.EnsureCoreWebView2Async(environment);

            var core = WebView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += (_, args) =>
            {
                ShowStartupError($"WebView2 进程异常：{args.ProcessFailedKind}");
            };

            _bridge = new WebUiBridge(WebView, ViewModel, screenshotFolder);
            _bridge.ThemeChanged += ApplyWindowTheme;
            _bridge.HotkeysChanged += ApplyHotkeys;
            _bridge.HotkeysSuspended += suspended => _hotkeys?.SetSuspended(suspended);
            _bridge.Attach();

            core.SetVirtualHostNameToFolderMapping(
                "shot.local",
                screenshotFolder,
                CoreWebView2HostResourceAccessKind.Allow);

            var devUrl = Environment.GetEnvironmentVariable("RANKEYMAP_UI_URL");
            if (!string.IsNullOrWhiteSpace(devUrl) &&
                Uri.TryCreate(devUrl, UriKind.Absolute, out var uri) &&
                uri.Scheme is "http" or "https")
            {
                core.Navigate(uri.ToString());
                return;
            }

            var webRoot = Path.Combine(AppContext.BaseDirectory, "web");
            var index = Path.Combine(webRoot, "index.html");
            if (!File.Exists(index))
            {
                ShowStartupError("未找到前端资源：web/index.html。请先运行 web 构建，或使用发布包。");
                return;
            }

            core.SetVirtualHostNameToFolderMapping(
                "app.local",
                webRoot,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Navigate("https://app.local/index.html");
        }
        catch (Exception ex)
        {
            ShowStartupError("无法启动 WebView2 界面：" + ex.Message);
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            LoadingLayer.Visibility = Visibility.Collapsed;
        }
        else
        {
            ShowStartupError($"界面加载失败：{e.WebErrorStatus}");
        }
    }

    private void ApplyWindowTheme(bool dark)
    {
        _darkTheme = dark;
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                var value = dark ? 1 : 0;
                DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
            }

            WebView.DefaultBackgroundColor = dark
                ? System.Drawing.Color.FromArgb(11, 15, 20)
                : System.Drawing.Color.White;
            Background = dark
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 15, 20))
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.White);
        }
        catch
        {
            // Native chrome is best-effort.
        }
    }

    private void ShowStartupError(string message)
    {
        LoadingLayer.Visibility = Visibility.Visible;
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void CreateHotkeys()
    {
        if (_hotkeys is not null)
        {
            return;
        }

        try
        {
            _hotkeys = new GlobalHotkeyService(
                () => Dispatcher.BeginInvoke(new Action(() => _ = RunHotkeyToggleAsync())),
                () => Dispatcher.BeginInvoke(new Action(() => _ = RunHotkeyStopAsync())));
            ViewModel.SetHotkeyHandler(_hotkeys.HandleKey);
            ViewModel.KeyboardHookStateChanged += active =>
            {
                if (active)
                {
                    _hotkeys?.ReinstallOwnHook();
                }
            };
            ApplyHotkeys();
        }
        catch (Exception ex)
        {
            ViewModel.ShowToast($"全局快捷键初始化失败：{ex.Message}", ToastKind.Warning);
        }
    }

    private void ApplyHotkeys()
    {
        if (_hotkeys is null)
        {
            return;
        }

        var error = _hotkeys.Apply(ViewModel.Settings.HotkeyToggle, ViewModel.Settings.HotkeyStop);
        if (!string.IsNullOrWhiteSpace(error))
        {
            ViewModel.ShowToast(error, ToastKind.Warning);
        }
    }

    private Task RunHotkeyToggleAsync() =>
        RunWithGlobalToastAsync(() => ViewModel.ToggleListeningAsync());

    private Task RunHotkeyStopAsync() =>
        RunWithGlobalToastAsync(() => ViewModel.StopListeningAsync());

    private async Task RunWithGlobalToastAsync(Func<Task> action)
    {
        if (!ViewModel.Settings.UseNativeHotkeyToast)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                ViewModel.ShowToast("快捷键执行失败：" + ex.Message, ToastKind.Error);
            }

            return;
        }

        var previousSuppression = ViewModel.SuppressInAppToast;
        ViewModel.SuppressInAppToast = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            ViewModel.ShowToast("快捷键执行失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            ViewModel.SuppressInAppToast = previousSuppression;
        }

        var message = string.IsNullOrWhiteSpace(ViewModel.ToastMessage)
            ? "RanKeyMap 状态已更新"
            : ViewModel.ToastMessage;
        if (!WindowsToastService.Show(message, ViewModel.ToastKind))
        {
            // Fallback if Windows notifications are unavailable.
            ViewModel.ShowToast(message, ViewModel.ToastKind);
        }
    }

    private void CreateTray()
    {        if (_tray is not null)
        {
            return;
        }

        try
        {
            _tray = new TrayService(
                () => Dispatcher.BeginInvoke(new Action(ShowFromTray)),
                () => Dispatcher.BeginInvoke(new Action(ShowTrayMenu)));
            UpdateTrayState();
        }
        catch (Exception ex)
        {
            _tray = null;
            ViewModel.ShowToast("系统托盘不可用，关闭窗口将退出程序：" + ex.Message, ToastKind.Warning);
        }
    }

    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.RunState))
        {
            UpdateTrayState();
        }
    }

    private void UpdateTrayState()
    {
        _tray?.UpdateState(ViewModel.RunState);
    }

    private bool HideToTray(bool showBalloon)
    {
        if (_tray is null)
        {
            return false;
        }

        Hide();
        if (showBalloon && !_hiddenBalloonShown)
        {
            _hiddenBalloonShown = true;
            _tray.ShowBalloon("RanKeyMap 仍在后台运行",
                ViewModel.RunState == RunnerState.Running
                    ? "键盘监听继续生效。双击托盘图标可重新打开窗口。"
                    : "双击托盘图标打开窗口，或从托盘菜单开始监听。");
        }

        return true;
    }

    private void ShowFromTray()
    {
        if (_trayMenu is { IsVisible: true })
        {
            _trayMenu.Close();
        }

        if (!IsVisible)
        {
            Show();
        }

        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        WebView.Focus();
    }

    private void ShowTrayMenu()
    {
        if (_trayMenu is { IsVisible: true })
        {
            _trayMenu.Close();
            return;
        }

        var menu = new TrayMenuWindow(
            ViewModel.RunState,
            _darkTheme,
            ShowFromTray,
            () => _ = ViewModel.StartListeningAsync(),
            ViewModel.PauseListening,
            () => _ = ViewModel.StopListeningAsync(),
            () => _ = ExitApplicationAsync());
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_trayMenu, menu))
            {
                _trayMenu = null;
            }
        };
        _trayMenu = menu;
        menu.ShowAtCursor();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        ViewModel.SaveNow();

        if (!_exiting && ViewModel.Settings.MinimizeToTray && HideToTray(showBalloon: true))
        {
            e.Cancel = true;
            return;
        }

        if (!_exiting)
        {
            // Route every real exit through the async cleanup path so the
            // ADB server and other owned resources are released first.
            e.Cancel = true;
            _ = ExitApplicationAsync();
        }
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _trayMenu?.Close();
        _trayMenu = null;
        ViewModel.SetHotkeyHandler(null);
        _hotkeys?.Dispose();
        _hotkeys = null;
        _bridge?.Dispose();
        _bridge = null;
        _tray?.Dispose();
        _tray = null;
        ViewModel.SaveNow();
        await ViewModel.DisposeAsync();
        Application.Current.Shutdown();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            var dark = 1;
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            var corner = 2;
            DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        }
        catch
        {
            // Older Windows versions may not support these attributes.
        }
    }

    private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg == WM_GETMINMAXINFO)
        {
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
                mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
                mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
                mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
                mmi.ptMaxTrackSize.X = mmi.ptMaxSize.X;
                mmi.ptMaxTrackSize.Y = mmi.ptMaxSize.Y;
                Marshal.StructureToPtr(mmi, lParam, true);
                handled = true;
                return IntPtr.Zero;
            }
        }

        return IntPtr.Zero;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
