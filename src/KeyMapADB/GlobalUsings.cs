// The tray uses WinForms NotifyIcon, which brings System.Windows.Forms into scope.
// These aliases keep the WPF code unambiguous.
global using Application = System.Windows.Application;
global using UserControl = System.Windows.Controls.UserControl;
global using RadioButton = System.Windows.Controls.RadioButton;
global using Brush = System.Windows.Media.Brush;
global using Brushes = System.Windows.Media.Brushes;
global using Color = System.Windows.Media.Color;
global using FontFamily = System.Windows.Media.FontFamily;
global using MessageBox = System.Windows.MessageBox;
global using MessageBoxButton = System.Windows.MessageBoxButton;
global using MessageBoxImage = System.Windows.MessageBoxImage;
global using Binding = System.Windows.Data.Binding;
global using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
global using SaveFileDialog = Microsoft.Win32.SaveFileDialog;