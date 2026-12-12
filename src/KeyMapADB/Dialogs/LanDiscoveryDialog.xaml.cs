using System.Windows;
using System.Windows.Controls;
using KeyMapADB.Core;

namespace KeyMapADB.Dialogs;

public partial class LanDiscoveryDialog : Window
{
    private readonly MainViewModel _vm;
    private bool _busy;

    public LanDiscoveryDialog(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _vm.ScanLanAsync();
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        await _vm.ScanLanAsync();
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not System.Windows.Controls.Button { DataContext: LanDeviceCandidate candidate })
        {
            return;
        }

        _busy = true;
        try
        {
            if (await _vm.ConnectLanCandidateAsync(candidate))
            {
                DialogResult = true;
                Close();
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async void OnPairClick(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not System.Windows.Controls.Button { DataContext: LanDeviceCandidate candidate })
        {
            return;
        }

        _busy = true;
        try
        {
            if (await _vm.PairLanCandidateAsync(candidate))
            {
                DialogResult = true;
                Close();
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
