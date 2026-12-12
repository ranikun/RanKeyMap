using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using KeyMapADB.Core;
using KeyMapADB.Services;

namespace KeyMapADB;

public partial class MainWindow : Window
{
    private TrayService? _tray;
    private bool _exiting;
    private bool _hiddenBalloonShown;
    private bool _initialized;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;
        ViewModel.NavigationRequested += (_, page) => ShowPage(page);
        ViewModel.PropertyChanged += ViewModelOnPropertyChanged;
        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnWindowStateChanged;
        SourceInitialized += OnSourceInitialized;
        ShowPage("device");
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
        await ViewModel.InitializeAsync(App.Autostart, App.StartMinimized);
        UpdateTrayState();

        if (App.StartMinimized || ViewModel.Settings.StartMinimized)
        {
            if (!HideToTray(showBalloon: true))
            {
                WindowState = WindowState.Minimized;
            }
        }
    }

    private void CreateTray()
    {
        if (_tray is not null)
        {
            return;
        }

        try
        {
            _tray = new TrayService(
                () => Dispatcher.BeginInvoke(new Action(ShowFromTray)),
                () => Dispatcher.BeginInvoke(new Action(() => _ = ViewModel.StartListeningAsync())),
                () => Dispatcher.BeginInvoke(new Action(ViewModel.PauseListening)),
                () => Dispatcher.BeginInvoke(new Action(() => _ = ViewModel.StopListeningAsync())),
                () => Dispatcher.BeginInvoke(new Action(() => _ = ExitApplicationAsync())));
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

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Uid: string page })
        {
            ViewModel.Navigate(page);
        }
    }

    private void ShowPage(string page)
    {
        if (DevicePageView is null)
        {
            return;
        }

        DevicePageView.Visibility = page == "device" ? Visibility.Visible : Visibility.Collapsed;
        MappingsPageView.Visibility = page == "mappings" ? Visibility.Visible : Visibility.Collapsed;
        EditorPageView.Visibility = page == "editor" ? Visibility.Visible : Visibility.Collapsed;
        RunPageView.Visibility = page == "run" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPageView.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;

        NavDevice.IsChecked = page == "device";
        NavMappings.IsChecked = page == "mappings";
        NavEditor.IsChecked = page == "editor";
        NavRun.IsChecked = page == "run";
        NavSettings.IsChecked = page == "settings";
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (MaximizeButton is null)
        {
            return;
        }

        MaximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Settings.MinimizeToTray && HideToTray(showBalloon: true))
        {
            return;
        }

        Close();
    }

    /// <summary>Returns false when no tray icon exists and the window cannot hide safely.</summary>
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
            _tray.ShowBalloon("ADB KeyMap 仍在后台运行",
                ViewModel.RunState == RunnerState.Running
                    ? "键盘监听继续生效。双击托盘图标可重新打开窗口。"
                    : "双击托盘图标打开窗口，或从托盘菜单开始监听。");
        }

        return true;
    }

    private void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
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
            _exiting = true;
            _tray?.Dispose();
            _tray = null;
        }
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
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
