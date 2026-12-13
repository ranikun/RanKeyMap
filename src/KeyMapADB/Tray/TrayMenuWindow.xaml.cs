using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KeyMapADB.Core;

namespace KeyMapADB.Tray;

/// <summary>
/// Native-shell tray menu rendered by WPF but using Arco Design tokens.
/// A NotifyIcon cannot host DOM, so this is the shell-level Arco adaptation.
/// </summary>
public partial class TrayMenuWindow : Window
{
    private readonly Action _open;
    private readonly Action _start;
    private readonly Action _pause;
    private readonly Action _stop;
    private readonly Action _exit;
    private bool _closing;

    public TrayMenuWindow(
        RunnerState state,
        bool dark,
        Action open,
        Action start,
        Action pause,
        Action stop,
        Action exit)
    {
        _open = open;
        _start = start;
        _pause = pause;
        _stop = stop;
        _exit = exit;
        InitializeComponent();
        ApplyTheme(dark);
        ApplyState(state);
    }

    public void ShowAtCursor()
    {
        Show();
        UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(this);
        var cursor = System.Windows.Forms.Cursor.Position;
        var work = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        var width = ActualWidth * dpi.DpiScaleX;
        var height = ActualHeight * dpi.DpiScaleY;
        var x = cursor.X - width + 6;
        var y = cursor.Y - height - 8;

        if (y < work.Top)
        {
            y = cursor.Y + 8;
        }

        x = Math.Max(work.Left + 4, Math.Min(x, work.Right - width - 4));
        y = Math.Max(work.Top + 4, Math.Min(y, work.Bottom - height - 4));
        Left = x / dpi.DpiScaleX;
        Top = y / dpi.DpiScaleY;

        Activate();
        OpenButton.Focus();
    }

    private void ApplyTheme(bool dark)
    {
        var surface = Brush(dark ? "#1D2129" : "#FFFFFF");
        var border = Brush(dark ? "#3A4252" : "#E5E6EB");
        var text = Brush(dark ? "#E5E6EB" : "#1D2129");
        var muted = Brush(dark ? "#86909C" : "#6B7785");
        var hover = Brush(dark ? "#2A3242" : "#F2F3F5");
        var danger = Brush(dark ? "#F76965" : "#F53F3F");
        Resources["TraySurface"] = surface;
        Resources["TrayBorder"] = border;
        Resources["TrayText"] = text;
        Resources["TrayMuted"] = muted;
        Resources["TrayHover"] = hover;
        Resources["TrayAccent"] = Brush("#165DFF");
        Resources["TrayDanger"] = danger;

        RootBorder.Background = surface;
        RootBorder.BorderBrush = border;
        HeaderTitle.Foreground = text;
        StatusText.Foreground = muted;
        OpenButton.Foreground = text;
        StartButton.Foreground = text;
        PauseButton.Foreground = text;
        StopButton.Foreground = text;
        ExitButton.Foreground = danger;
        OpenLabel.Foreground = text;
        StartLabel.Foreground = text;
        PauseLabel.Foreground = text;
        StopLabel.Foreground = text;
        ExitLabel.Foreground = danger;
    }

    private void ApplyState(RunnerState state)
    {
        StartButton.IsEnabled = state != RunnerState.Running;
        PauseButton.IsEnabled = state == RunnerState.Running;
        StopButton.IsEnabled = state != RunnerState.Stopped;
        StatusText.Text = state switch
        {
            RunnerState.Running => "正在监听",
            RunnerState.Paused => "已暂停",
            _ => "未启动"
        };
        StatusDot.Fill = Brush(state switch
        {
            RunnerState.Running => "#00B42A",
            RunnerState.Paused => "#FF7D00",
            _ => "#86909C"
        });
        if (StartButton.Content is System.Windows.Controls.StackPanel panel &&
            panel.Children.Count > 1 &&
            panel.Children[1] is System.Windows.Controls.TextBlock label)
        {
            label.Text = state == RunnerState.Paused ? "继续监听" : "开始监听";
        }
    }

    private static SolidColorBrush Brush(string hex)
    {
        return new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        CloseMenu();
        _open();
    }

    private void OnStartClick(object sender, RoutedEventArgs e)
    {
        CloseMenu();
        _start();
    }

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        CloseMenu();
        _pause();
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        CloseMenu();
        _stop();
    }

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        CloseMenu();
        _exit();
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseMenu();
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        CloseMenu();
    }

    private void CloseMenu()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
            // WPF can deactivate the menu while it is already closing.
        }
    }
}
