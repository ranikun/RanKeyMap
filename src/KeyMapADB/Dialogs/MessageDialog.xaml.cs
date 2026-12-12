using System.Windows;
using System.Windows.Media;

namespace KeyMapADB.Dialogs;

public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
    }

    public void Configure(string title, string message, string primary, string? secondary, bool danger, bool success)
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryButton.Content = primary;
        SecondaryButton.Content = secondary ?? string.Empty;
        SecondaryButton.Visibility = secondary is null ? Visibility.Collapsed : Visibility.Visible;

        if (success)
        {
            IconGlyph.Text = "\uE73E";
            IconGlyph.Foreground = (Brush)FindResource("SuccessBrush");
            IconBox.Background = (Brush)FindResource("SuccessSoftBrush");
        }

        if (danger)
        {
            PrimaryButton.Style = (Style)FindResource("DangerPrimaryButton");
            IconGlyph.Text = "\uE7BA";
            IconGlyph.Foreground = (Brush)FindResource("WarningBrush");
            IconBox.Background = (Brush)FindResource("WarningSoftBrush");
        }

        Loaded += (_, _) => PrimaryButton.Focus();
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}