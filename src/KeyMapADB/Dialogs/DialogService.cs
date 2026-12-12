using System.Windows;

namespace KeyMapADB.Dialogs;

public static class DialogService
{
    private static Window? Owner => Application.Current?.Windows
        .OfType<Window>()
        .FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public static Task<bool> ConfirmAsync(
        string title,
        string message,
        string primary = "确定",
        string cancel = "取消",
        bool danger = false)
    {
        var dialog = new MessageDialog { Owner = Owner };
        dialog.Configure(title, message, primary, cancel, danger, success: false);
        return Task.FromResult(dialog.ShowDialog() == true);
    }

    public static Task ShowAsync(string title, string message, string primary = "知道了", bool success = false, bool danger = false)
    {
        var dialog = new MessageDialog { Owner = Owner };
        dialog.Configure(title, message, primary, null, danger, success);
        dialog.ShowDialog();
        return Task.CompletedTask;
    }

    public static Task<string?> PromptAsync(string title, string label, string value)
    {
        var dialog = new PromptDialog { Owner = Owner };
        dialog.Configure(title, label, value);
        return Task.FromResult(dialog.ShowDialog() == true ? dialog.Value : null);
    }

    public static WirelessOptions? ShowWirelessDialog(WirelessOptions? initial = null)
    {
        var dialog = new WirelessDialog { Owner = Owner };
        if (initial is not null)
        {
            dialog.Configure(initial);
        }

        return dialog.ShowDialog() == true ? dialog.Result : null;
    }

    public static TcpipOptions? ShowTcpipDialog(string detectedHost)
    {
        var dialog = new TcpipDialog { Owner = Owner };
        dialog.Configure(detectedHost);
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
