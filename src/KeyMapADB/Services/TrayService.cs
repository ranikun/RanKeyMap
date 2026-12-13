using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using KeyMapADB.Core;

namespace KeyMapADB.Services;

/// <summary>Small tray integration so closing the window does not stop the global listener.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon? _ownedIcon;
    private bool _balloonShown;

    public TrayService(
        Action showWindow,
        Action showMenu)
    {
        _ownedIcon = LoadIcon();
        _icon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = "RanKeyMap · 键触映射",
            Visible = true
        };
        _icon.DoubleClick += (_, _) => showWindow();
        _icon.MouseUp += (_, args) =>
        {
            if (args.Button == MouseButtons.Right)
            {
                showMenu();
            }
        };
        UpdateState(RunnerState.Stopped);
    }

    public void UpdateState(RunnerState state)
    {
        _icon.Text = state switch
        {
            RunnerState.Running => "RanKeyMap · 正在监听",
            RunnerState.Paused => "RanKeyMap · 已暂停",
            _ => "RanKeyMap · 未启动"
        };
    }

    public void ShowBalloon(string title, string text)
    {
        if (_balloonShown && title.Contains("后台", StringComparison.Ordinal))
        {
            return;
        }

        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(3500);
        if (title.Contains("后台", StringComparison.Ordinal))
        {
            _balloonShown = true;
        }
    }

    private static Icon? LoadIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
            if (resource is null)
            {
                return null;
            }

            using var stream = resource.Stream;
            return new Icon(stream);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _ownedIcon?.Dispose();
    }
}
