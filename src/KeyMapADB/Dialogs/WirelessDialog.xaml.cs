using System.Windows;

namespace KeyMapADB.Dialogs;

public sealed record WirelessOptions(string Host, int Port, int? PairingPort, string? PairingCode);

public partial class WirelessDialog : Window
{
    public WirelessDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => HostBox.Focus();
    }

    public void Configure(WirelessOptions initial)
    {
        HostBox.Text = initial.Host;
        PortBox.Text = initial.Port.ToString();
        if (initial.PairingPort is > 0)
        {
            PairingCheck.IsChecked = true;
            PairingPortBox.Text = initial.PairingPort.Value.ToString();
            PairingPanel.Visibility = Visibility.Visible;
        }

        if (!string.IsNullOrWhiteSpace(initial.PairingCode))
        {
            PairingCodeBox.Text = initial.PairingCode;
        }
    }

    private void OnPairingCheckChanged(object sender, RoutedEventArgs e)
    {
        if (PairingPanel is null)
        {
            return;
        }

        PairingPanel.Visibility = PairingCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnConnectClick(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            ShowError("请填写手机 IP 地址或主机名。");
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            ShowError("调试端口必须是 1–65535 的整数。");
            return;
        }

        int? pairingPort = null;
        string? code = null;
        if (PairingCheck.IsChecked == true)
        {
            if (!int.TryParse(PairingPortBox.Text.Trim(), out var pp) || pp is < 1 or > 65535)
            {
                ShowError("配对端口必须是 1–65535 的整数。");
                return;
            }

            code = PairingCodeBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                ShowError("请填写手机显示的配对码。");
                return;
            }

            pairingPort = pp;
        }

        Result = new WirelessOptions(host, port, pairingPort, code);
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

    public WirelessOptions? Result { get; private set; }
}