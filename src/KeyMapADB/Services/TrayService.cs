using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using KeyMapADB.Core;

namespace KeyMapADB.Services;

/// <summary>Small tray integration so closing the window does not stop the global listener.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _startItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly Icon? _ownedIcon;
    private bool _balloonShown;

    public TrayService(
        Action showWindow,
        Action startListening,
        Action pauseListening,
        Action stopListening,
        Action exitApplication)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("打开 ADB KeyMap", null, (_, _) => showWindow()));
        menu.Items.Add(new ToolStripSeparator());
        _startItem = new ToolStripMenuItem("开始监听", null, (_, _) => startListening());
        _pauseItem = new ToolStripMenuItem("暂停监听", null, (_, _) => pauseListening());
        _stopItem = new ToolStripMenuItem("停止监听", null, (_, _) => stopListening());
        menu.Items.Add(_startItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_stopItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => exitApplication()));

        _ownedIcon = LoadIcon();
        _icon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = "ADB KeyMap · 键触映射",
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += (_, _) => showWindow();
        UpdateState(RunnerState.Stopped);
    }

    public void UpdateState(RunnerState state)
    {
        _startItem.Enabled = state != RunnerState.Running;
        _pauseItem.Enabled = state == RunnerState.Running;
        _stopItem.Enabled = state != RunnerState.Stopped;
        _icon.Text = state switch
        {
            RunnerState.Running => "ADB KeyMap · 正在监听",
            RunnerState.Paused => "ADB KeyMap · 已暂停",
            _ => "ADB KeyMap · 未启动"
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