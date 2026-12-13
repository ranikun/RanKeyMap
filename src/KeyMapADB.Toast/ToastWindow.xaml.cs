using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace KeyMapADB.Toast;

public sealed partial class ToastWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTopmost = new(-1);

    private DispatcherQueueTimer? _timer;

    public ToastWindow()
    {
        InitializeComponent();

        var args = ParseArgs();
        ApplyKind(args.Kind);
        MessageText.Text = args.Text;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ApplyWindowStyle(hwnd);
        ConfigurePresenter();

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var work = area.WorkArea;
        const int width = 380;
        const int height = 92;
        var x = work.X + work.Width - width - 20;
        var y = work.Y + work.Height - height - 20;
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        SetWindowPos(hwnd, HwndTopmost, x, y, width, height,
            SwpNoActivate | SwpShowWindow | SwpNoOwnerZOrder);

        // Show without activating. WS_EX_NOACTIVATE is set before showing so
        // the foreground window keeps focus.
        ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) =>
        {
            _timer?.Stop();
            Close();
            Application.Current.Exit();
        };
        _timer.Start();
    }

    private void ConfigurePresenter()
    {
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        var corner = 2;
        DwmSetWindowAttribute(
            WinRT.Interop.WindowNative.GetWindowHandle(this),
            33,
            ref corner,
            sizeof(int));
    }

    private static void ApplyWindowStyle(IntPtr hwnd)
    {
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        style |= WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
    }

    private void ApplyKind(string kind)
    {
        var normalized = kind.Trim().ToLowerInvariant();
        var (glyph, color) = normalized switch
        {
            "success" => ("\uE73E", "#00B42A"),
            "warning" => ("\uE7BA", "#FF7D00"),
            "error" => ("\uE7BA", "#F53F3F"),
            _ => ("\uE946", "#165DFF")
        };

        KindIcon.Glyph = glyph;
        IconBubble.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(
            Windows.UI.Color.FromArgb(0xFF,
                Convert.ToByte(color[1..3], 16),
                Convert.ToByte(color[3..5], 16),
                Convert.ToByte(color[5..7], 16)));
    }

    private static (string Text, string Kind) ParseArgs()
    {
        var args = Environment.GetCommandLineArgs();
        var text = "RanKeyMap";
        var kind = "info";

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--text", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    text = Encoding.UTF8.GetString(Convert.FromBase64String(args[i + 1]));
                }
                catch
                {
                    text = args[i + 1];
                }
            }
            else if (string.Equals(args[i], "--kind", StringComparison.OrdinalIgnoreCase))
            {
                kind = args[i + 1];
            }
        }

        return (string.IsNullOrWhiteSpace(text) ? "RanKeyMap" : text, kind);
    }

    private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, index)
            : new IntPtr(GetWindowLong32(hwnd, index));
    }

    private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hwnd, index, value)
            : new IntPtr(SetWindowLong32(hwnd, index, value.ToInt32()));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
