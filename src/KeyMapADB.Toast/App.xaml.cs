using Microsoft.UI.Xaml;

namespace KeyMapADB.Toast;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var window = new ToastWindow();
        window.Activate();
    }
}
