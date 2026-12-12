using System.Windows;

namespace KeyMapADB.Dialogs;

public partial class PromptDialog : Window
{
    public PromptDialog()
    {
        InitializeComponent();
    }

    public void Configure(string title, string label, string value)
    {
        Title = title;
        TitleText.Text = title;
        LabelText.Text = label;
        ValueBox.Text = value;
        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    public string Value => ValueBox.Text;

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ValueBox.Text))
        {
            ErrorText.Text = "内容不能为空。";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}