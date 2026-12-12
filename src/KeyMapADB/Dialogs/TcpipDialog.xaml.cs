using System.Windows;

namespace KeyMapADB.Dialogs;

public sealed record TcpipOptions(string Host, int Port);

public partial class TcpipDialog : Window
{
    public TcpipDialog()
    {
        InitializeComponent();
    }

    public void Configure(string detectedHost)
    {
        HostBox.Text = detectedHost;
        Loaded += (_, _) => HostBox.Focus();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            ShowError("请填写手机在局域网中的 IP 地址。");
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            ShowError("端口必须是 1–65535 的整数。");
            return;
        }

        Result = new TcpipOptions(host, port);
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    public TcpipOptions? Result { get; private set; }
}