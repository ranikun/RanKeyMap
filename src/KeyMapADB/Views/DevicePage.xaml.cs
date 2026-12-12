using System.Windows;
using System.Windows.Controls;
using KeyMapADB.Dialogs;

namespace KeyMapADB.Views;

public partial class DevicePage : UserControl
{
    public DevicePage()
    {
        InitializeComponent();
    }

    private void OnScanLanClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        var dialog = new LanDiscoveryDialog(vm)
        {
            Owner = Window.GetWindow(this)
        };
        dialog.ShowDialog();
    }
}